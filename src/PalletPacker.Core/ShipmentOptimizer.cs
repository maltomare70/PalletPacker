namespace PalletPacker.Core;

/// <summary>Avanzamento del calcolo di una spedizione.</summary>
/// <param name="PalletNumber">Numero del pallet in calcolo (1, 2, …).</param>
/// <param name="Pallet">Tipo di pallet che si sta provando.</param>
/// <param name="Step">Avanzamento dell'ottimizzazione di quel pallet.</param>
/// <param name="ShippedCount">Pezzi già assegnati ai pallet precedenti.</param>
/// <param name="TotalCount">Pezzi totali della spedizione.</param>
public sealed record ShipmentProgress(int PalletNumber, PalletSpec Pallet, OptimizerProgress Step, int ShippedCount, int TotalCount);

/// <summary>
/// Distribuisce i pacchi su più pallet, sotto un unico codice spedizione.
/// <para>
/// Si riempie un pallet alla volta partendo dal tipo più grande. Quando i pacchi rimasti entrano tutti
/// in un solo pallet, si prova a usare il tipo più piccolo che li contiene tutti (es. un mezzo pallet
/// per gli ultimi pezzi invece di un pallet intero).
/// </para>
/// <para>
/// Un tipo con <see cref="PalletSpec.MaxCount"/> &gt; 0 si usa al massimo quel numero di volte:
/// raggiunto il limite si prosegue con gli altri tipi, sempre dal più grande.
/// </para>
/// </summary>
public static class ShipmentOptimizer
{
    /// <summary>Limite di sicurezza al numero di pallet di una spedizione.</summary>
    public const int MaxPallets = 500;

    /// <param name="palletTypes">Tipi di pallet utilizzabili (in qualsiasi ordine).</param>
    /// <param name="options">Obiettivo e tempo di ottimizzazione, applicato a ciascun pallet.</param>
    /// <param name="ct">L'annullamento interrompe l'ottimizzazione: i pallet rimanenti vengono comunque
    /// composti, con la sola euristica di base (veloce).</param>
    /// <param name="shipmentId">Codice spedizione da usare (es. ricevuto dal sistema esterno), testo libero; null o vuoto = genera un GUID.</param>
    public static Shipment Optimize(
        IReadOnlyList<PalletSpec> palletTypes,
        IReadOnlyList<BoxType> types,
        OptimizerOptions options,
        IProgress<ShipmentProgress>? progress = null,
        CancellationToken ct = default,
        string? shipmentId = null) =>
        // Senza pause il metodo asincrono termina in modo sincrono: nessun rischio di blocco.
        OptimizeCore(palletTypes, types, options, progress, ct, shipmentId, null).GetAwaiter().GetResult();

    /// <summary>
    /// Come <see cref="Optimize"/>, ma durante il calcolo cede il controllo con <paramref name="pause"/>
    /// (vedi <see cref="PackingOptimizer.OptimizeAsync"/>). Per il browser (WebAssembly), dove non ci sono thread separati.
    /// </summary>
    public static Task<Shipment> OptimizeAsync(
        IReadOnlyList<PalletSpec> palletTypes,
        IReadOnlyList<BoxType> types,
        OptimizerOptions options,
        Func<Task> pause,
        IProgress<ShipmentProgress>? progress = null,
        CancellationToken ct = default,
        string? shipmentId = null) =>
        OptimizeCore(palletTypes, types, options, progress, ct, shipmentId, pause);

    private static async Task<Shipment> OptimizeCore(
        IReadOnlyList<PalletSpec> palletTypes,
        IReadOnlyList<BoxType> types,
        OptimizerOptions options,
        IProgress<ShipmentProgress>? progress,
        CancellationToken ct,
        string? shipmentId,
        Func<Task>? pause)
    {
        if (palletTypes.Count == 0) throw new ArgumentException("Nessun tipo di pallet disponibile.", nameof(palletTypes));

        // Dal più grande al più piccolo (a parità di piano, il più capiente).
        var order = palletTypes
            .OrderByDescending(p => p.Area)
            .ThenByDescending(p => p.Area * p.MaxLoadHeight)
            .ThenByDescending(p => p.MaxWeightKg)
            .ToList();

        var remaining = types.Select(t => Math.Max(0, t.Quantity)).ToArray();
        int total = remaining.Sum();
        var pallets = new List<ShipmentPallet>();

        // Pallet già usati per tipo: un tipo con MaxCount > 0 esaurito non viene più proposto.
        var used = new int[order.Count];
        bool Available(int k) => order[k].MaxCount <= 0 || used[k] < order[k].MaxCount;

        while (remaining.Sum() > 0 && pallets.Count < MaxPallets && Enumerable.Range(0, order.Count).Any(Available))
        {
            int number = pallets.Count + 1;
            int shipped = total - remaining.Sum();
            var batch = types.Select((t, i) => t with { Quantity = remaining[i] }).ToList();

            Task<PackResult> Run(PalletSpec spec)
            {
                IProgress<OptimizerProgress>? inner = progress is null ? null
                    : new InlineProgress<OptimizerProgress>(s => progress.Report(new ShipmentProgress(number, spec, s, shipped, total)));
                var opt = options with { Seed = options.Seed + number };
                return pause is null
                    ? Task.FromResult(PackingOptimizer.Optimize(spec, batch, opt, inner, ct))
                    : PackingOptimizer.OptimizeAsync(spec, batch, opt, pause, inner, ct);
            }

            // 1) Il pallet più grande che riesce a caricare almeno un pacco.
            PackResult? chosen = null;
            int chosenIndex = -1;
            for (int k = 0; k < order.Count && chosen is null; k++)
            {
                if (!Available(k)) continue;
                var r = await Run(order[k]);
                if (r.PlacedCount > 0) { chosen = r; chosenIndex = k; }
            }
            if (chosen is null) break; // i pezzi rimasti non entrano in nessun pallet

            // 2) Se il resto è entrato tutto, il tipo più piccolo che lo contiene ancora tutto.
            if (chosen.UnplacedTypeIndexes.Count == 0)
            {
                for (int k = order.Count - 1; k > chosenIndex; k--)
                {
                    if (!Available(k) || !MightFitAll(order[k], batch)) continue;
                    var r = await Run(order[k]);
                    if (r.UnplacedTypeIndexes.Count == 0) { chosen = r; chosenIndex = k; break; }
                }
            }

            used[chosenIndex]++;
            foreach (var p in chosen.Placements) remaining[p.TypeIndex]--;

            // I pezzi rimasti fuori da questo pallet passano ai successivi: nel risultato del singolo
            // pallet restano solo quelli caricati, con i tipi originali (quantità complete).
            pallets.Add(new ShipmentPallet(number, chosen with { UnplacedTypeIndexes = [], Types = types }));
        }

        var unplaced = new List<int>();
        for (int i = 0; i < remaining.Length; i++)
            for (int q = 0; q < remaining[i]; q++) unplaced.Add(i);

        // Pacchi rimasti e almeno un tipo esaurito: con più pallet disponibili sarebbero (forse) partiti.
        bool limitReached = unplaced.Count > 0 && Enumerable.Range(0, order.Count).Any(k => !Available(k));

        return new Shipment { Id = string.IsNullOrWhiteSpace(shipmentId) ? Guid.NewGuid().ToString() : shipmentId, Pallets = pallets, UnplacedTypeIndexes = unplaced, Types = types, PalletLimitReached = limitReached };
    }

    /// <summary>Controllo rapido (necessario, non sufficiente): peso e volume totali entrano nel pallet?</summary>
    private static bool MightFitAll(PalletSpec spec, IReadOnlyList<BoxType> batch)
    {
        double weight = batch.Sum(t => t.WeightKg * t.Quantity);
        long volume = batch.Sum(t => t.Volume * t.Quantity);
        return weight <= spec.MaxWeightKg + 1e-9 && volume <= spec.Area * spec.MaxLoadHeight;
    }

    /// <summary>IProgress che inoltra subito, senza passare dal contesto di sincronizzazione.</summary>
    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
