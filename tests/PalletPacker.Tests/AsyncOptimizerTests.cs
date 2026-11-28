using PalletPacker.Core;

namespace PalletPacker.Tests;

/// <summary>Versione asincrona dell'ottimizzatore, usata dall'app web (WebAssembly, un solo thread).</summary>
[Collection("Ottimizzatore")] // test a tempo: in sequenza, senza contendersi la CPU
public class AsyncOptimizerTests
{
    private static readonly List<PalletSpec> Standard = PalletCatalog.Standard().Select(o => o.ToSpec(0.75)).ToList();

    private static readonly List<BoxType> Mixed =
    [
        new() { Code = "Medio", Length = 600, Width = 400, Height = 400, WeightKg = 12, Quantity = 10, Mandatory = true },
        new() { Code = "Piatto", Length = 500, Width = 500, Height = 250, WeightKg = 8, Quantity = 8, KeepUpright = false },
        new() { Code = "Piccolo", Length = 400, Width = 300, Height = 300, WeightKg = 6, Quantity = 20 },
        new() { Code = "Mini", Length = 300, Width = 200, Height = 200, WeightKg = 3, Quantity = 30, KeepUpright = false },
    ];

    [Fact]
    public async Task OptimizeAsync_PausesDuringCalculation_AndShipsEverything()
    {
        int pauses = 0;
        var options = new OptimizerOptions { TimeLimit = TimeSpan.FromMilliseconds(400) };

        var s = await ShipmentOptimizer.OptimizeAsync(Standard, Mixed, options, async () => { pauses++; await Task.Yield(); }, shipmentId: "WEB-1");

        Assert.True(pauses > 0, "il calcolo deve cedere il controllo almeno una volta");
        Assert.Equal("WEB-1", s.Id);
        Assert.Equal(Mixed.Sum(t => t.Quantity), s.PlacedCount);
        Assert.Empty(s.UnplacedTypeIndexes);
    }

    [Fact]
    public async Task OptimizeAsync_CancelDuringPause_StopsQuickly_AndStillCompletesShipment()
    {
        using var cts = new CancellationTokenSource();
        var options = new OptimizerOptions { TimeLimit = TimeSpan.FromSeconds(30) };
        var sw = System.Diagnostics.Stopwatch.StartNew();

        // Come «Interrompi» nel browser: l'annullamento arriva mentre il calcolo è in pausa.
        var s = await ShipmentOptimizer.OptimizeAsync(Standard, Mixed, options, () =>
        {
            if (sw.ElapsedMilliseconds > 200) cts.Cancel();
            return Task.CompletedTask;
        }, ct: cts.Token);

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"interruzione troppo lenta: {sw.Elapsed}");
        Assert.Equal(Mixed.Sum(t => t.Quantity), s.PlacedCount + s.UnplacedTypeIndexes.Count);
        Assert.NotEmpty(s.Pallets);
    }
}
