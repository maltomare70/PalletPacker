using System.Diagnostics;

namespace PalletPacker.Core;

public sealed record OptimizerOptions
{
    public Objective Objective { get; init; } = Objective.MaxCount;
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(3);
    public int Seed { get; init; } = 12345;
}

public sealed record OptimizerProgress(PackResult Best, int Iterations, TimeSpan Elapsed, double Fraction);

/// <summary>
/// Migliora la soluzione dell'euristica Extreme Points con un Simulated Annealing
/// sull'ordine di inserimento dei pacchi.
/// </summary>
public static class PackingOptimizer
{
    public static PackResult Optimize(
        PalletSpec pallet,
        IReadOnlyList<BoxType> types,
        OptimizerOptions options,
        IProgress<OptimizerProgress>? progress = null,
        CancellationToken ct = default) =>
        // Senza pause il metodo asincrono termina in modo sincrono: nessun rischio di blocco.
        OptimizeCore(pallet, types, options, progress, ct, null).GetAwaiter().GetResult();

    /// <summary>
    /// Come <see cref="Optimize"/>, ma ogni <see cref="PauseIntervalMs"/> ms cede il controllo con
    /// <paramref name="pause"/>. Serve dove non ci sono thread separati (browser, WebAssembly):
    /// l'interfaccia resta reattiva e «Interrompi» funziona.
    /// </summary>
    public static Task<PackResult> OptimizeAsync(
        PalletSpec pallet,
        IReadOnlyList<BoxType> types,
        OptimizerOptions options,
        Func<Task> pause,
        IProgress<OptimizerProgress>? progress = null,
        CancellationToken ct = default) =>
        OptimizeCore(pallet, types, options, progress, ct, pause);

    /// <summary>Intervallo minimo tra due pause di <see cref="OptimizeAsync"/>.</summary>
    public const int PauseIntervalMs = 50;

    private static async Task<PackResult> OptimizeCore(
        PalletSpec pallet,
        IReadOnlyList<BoxType> types,
        OptimizerOptions options,
        IProgress<OptimizerProgress>? progress,
        CancellationToken ct,
        Func<Task>? pause)
    {
        var pauseClock = Stopwatch.StartNew();
        async Task MaybePause()
        {
            if (pause is null || pauseClock.ElapsedMilliseconds < PauseIntervalMs) return;
            await pause();
            pauseClock.Restart();
        }

        var packer = new ExtremePointPacker(pallet, types);
        var items = ExtremePointPacker.ExpandItems(types);
        long totalVolume = Math.Max(1, items.Sum(i => types[i].Volume));

        double Score(PackResult r)
        {
            double heightPenalty = 0.01 * r.LoadHeight / Math.Max(1, pallet.MaxLoadHeight);
            double volumeFraction = (double)r.PlacedVolume / totalVolume;
            // Ogni pezzo obbligatorio lasciato fuori pesa più di qualunque guadagno sull'obiettivo.
            double mandatoryPenalty = 1e6 * r.MandatoryUnplacedCount;
            return options.Objective == Objective.MaxCount
                ? r.PlacedCount + 0.5 * volumeFraction - heightPenalty - mandatoryPenalty
                : 1000 * volumeFraction + 0.001 * r.PlacedCount - heightPenalty - mandatoryPenalty;
        }

        // 1) Ordinamenti iniziali classici: si tiene il migliore.
        var seeds = new List<List<int>>
        {
            items.OrderByDescending(i => types[i].Volume).ThenBy(i => i).ToList(),
            items.OrderByDescending(i => MaxFaceArea(types[i])).ThenByDescending(i => types[i].Volume).ToList(),
            items.OrderByDescending(i => types[i].Height).ThenByDescending(i => types[i].Volume).ToList(),
            items.OrderByDescending(i => types[i].WeightKg).ThenByDescending(i => types[i].Volume).ToList(),
            items.OrderByDescending(i => (long)types[i].Length * types[i].Width).ThenByDescending(i => types[i].Height).ToList(),
        };

        // Con strati obbligati: varianti che posano prima i pacchi vincolati, strato per strato,
        // e lasciano ai pacchi liberi il riempimento degli spazi rimasti.
        if (types.Any(t => t.Layer > 0 && t.Quantity > 0))
            seeds.AddRange(seeds.ToList().Select(s => s.OrderBy(i => types[i].Layer > 0 ? types[i].Layer : int.MaxValue).ToList()));

        // Con pacchi obbligatori: varianti che li posano per primi (gli altri riempiono lo spazio rimasto).
        if (types.Any(t => t.Mandatory && t.Quantity > 0))
            seeds.AddRange(seeds.ToList().Select(s => s.OrderBy(i => types[i].Mandatory ? 0 : 1).ToList()));

        List<int> current = seeds[0];
        PackResult currentResult = packer.Pack(current);
        double currentScore = Score(currentResult);
        foreach (var s in seeds.Skip(1))
        {
            await MaybePause();
            var r = packer.Pack(s);
            double sc = Score(r);
            if (sc > currentScore) { current = s; currentResult = r; currentScore = sc; }
        }

        var best = current.ToList();
        var bestResult = currentResult;
        double bestScore = currentScore;

        // Con un solo tipo di pacco l'ordine non cambia nulla: inutile ottimizzare.
        if (items.Distinct().Count() < 2)
        {
            progress?.Report(new OptimizerProgress(bestResult, 0, TimeSpan.Zero, 1));
            return bestResult;
        }

        // 2) Simulated Annealing sull'ordine.
        var rng = new Random(options.Seed);
        var sw = Stopwatch.StartNew();
        double limitMs = Math.Max(1, options.TimeLimit.TotalMilliseconds);
        double t0 = options.Objective == Objective.MaxCount ? 1.0 : 1000.0 / items.Count;
        double tEnd = t0 * 0.01;
        int iterations = 0;
        long lastReport = 0;

        while (!ct.IsCancellationRequested)
        {
            await MaybePause();
            if (ct.IsCancellationRequested) break;
            double elapsed = sw.Elapsed.TotalMilliseconds;
            if (elapsed >= limitMs) break;
            double frac = elapsed / limitMs;
            double temperature = t0 * Math.Pow(tEnd / t0, frac);

            var candidate = Neighbor(current, rng);
            if (candidate is null) continue;
            var r = packer.Pack(candidate);
            double sc = Score(r);
            iterations++;

            double delta = sc - currentScore;
            if (delta >= 0 || rng.NextDouble() < Math.Exp(delta / temperature))
            {
                current = candidate; currentResult = r; currentScore = sc;
                if (sc > bestScore + 1e-12) { best = candidate; bestResult = r; bestScore = sc; }
            }

            if (progress is not null && sw.ElapsedMilliseconds - lastReport > 150)
            {
                lastReport = sw.ElapsedMilliseconds;
                progress.Report(new OptimizerProgress(bestResult, iterations, sw.Elapsed, frac));
            }
        }

        progress?.Report(new OptimizerProgress(bestResult, iterations, sw.Elapsed, 1));
        return bestResult;
    }

    private static long MaxFaceArea(BoxType t) =>
        Math.Max((long)t.Length * t.Width, Math.Max((long)t.Length * t.Height, (long)t.Width * t.Height));

    private static List<int>? Neighbor(List<int> seq, Random rng)
    {
        int n = seq.Count;
        var c = new List<int>(seq);
        int a = rng.Next(n), b = rng.Next(n);
        if (a == b) return null;
        double move = rng.NextDouble();
        if (move < 0.6)
        {
            if (c[a] == c[b]) return null; // scambiare due pezzi uguali non cambia nulla
            (c[a], c[b]) = (c[b], c[a]);
        }
        else if (move < 0.9)
        {
            int v = c[a];
            c.RemoveAt(a);
            c.Insert(b, v);
        }
        else
        {
            if (a > b) (a, b) = (b, a);
            c.Reverse(a, b - a + 1);
        }
        return c;
    }
}
