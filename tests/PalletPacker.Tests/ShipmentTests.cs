using PalletPacker.Core;

namespace PalletPacker.Tests;

[Collection("Ottimizzatore")] // test a tempo: in sequenza, senza contendersi la CPU
public class ShipmentTests
{
    private static readonly List<PalletSpec> Standard = PalletCatalog.Standard().Select(o => o.ToSpec(0.75)).ToList();
    private static readonly OptimizerOptions Fast = new() { TimeLimit = TimeSpan.FromMilliseconds(300) };

    private static void AssertConsistent(Shipment s, IReadOnlyList<BoxType> types)
    {
        // Ogni pezzo è in un solo pallet oppure tra i non spediti: le quantità tornano.
        for (int i = 0; i < types.Count; i++)
        {
            int shipped = s.Pallets.Sum(p => p.Result.Placements.Count(x => x.TypeIndex == i));
            int missing = s.UnplacedTypeIndexes.Count(x => x == i);
            Assert.Equal(types[i].Quantity, shipped + missing);
        }
        foreach (var p in s.Pallets)
        {
            var r = p.Result;
            Assert.True(r.TotalWeightKg <= r.Pallet.MaxWeightKg + 1e-9);
            Assert.Empty(r.UnplacedTypeIndexes);
            foreach (var b in r.Placements)
            {
                Assert.InRange(b.X, 0, r.Pallet.Length - b.Dx);
                Assert.InRange(b.Y, 0, r.Pallet.Width - b.Dy);
                Assert.InRange(b.Z, 0, r.Pallet.MaxLoadHeight - b.Dz);
            }
        }
        Assert.Equal(Enumerable.Range(1, s.Pallets.Count), s.Pallets.Select(p => p.Number));
    }

    [Fact]
    public void Catalog_HasTheThreeEuroPallets()
    {
        Assert.Equal([(1200, 1000), (1200, 800), (800, 600)], Standard.Select(p => (p.Length, p.Width)).OrderByDescending(d => d.Length * d.Width));
    }

    [Fact]
    public void ManyBoxes_AreSplitOnSeveralLargePallets_UnderOneCode()
    {
        // 400x500 x 500: 6 per strato su 120x100, 3 strati => 18 per pallet. 40 pezzi => 3 pallet.
        var types = new List<BoxType> { new() { Code = "A", Length = 400, Width = 500, Height = 500, WeightKg = 1, Quantity = 40 } };
        var s = ShipmentOptimizer.Optimize(Standard, types, Fast);
        AssertConsistent(s, types);
        Assert.True(Guid.TryParse(s.Id, out _)); // codice generato: un GUID
        Assert.Equal(40, s.PlacedCount);
        Assert.Equal(3, s.Pallets.Count);
        Assert.Equal(18, s.Pallets[0].Result.PlacedCount);
        Assert.Equal("EPAL 2 / EPAL 3", s.Pallets[0].Pallet.Name);
        Assert.Equal("EPAL 2 / EPAL 3", s.Pallets[1].Pallet.Name);
    }

    [Fact]
    public void LastFewBoxes_GoOnASmallerPallet()
    {
        // 18 + 18 su due EPAL 2; i 4 rimasti stanno su un mezzo pallet EPAL 6: 2 per strato (80 x 50), 2 strati.
        var types = new List<BoxType> { new() { Code = "A", Length = 400, Width = 500, Height = 500, WeightKg = 1, Quantity = 40 } };
        var s = ShipmentOptimizer.Optimize(Standard, types, Fast);
        Assert.Equal("EPAL 6", s.Pallets[^1].Pallet.Name);
        Assert.Equal(4, s.Pallets[^1].Result.PlacedCount);
    }

    private static List<PalletSpec> WithLimits(int epal2, int epal1, int epal6) =>
        Standard.Select(p => p with { MaxCount = p.Name switch { "EPAL 1" => epal1, "EPAL 6" => epal6, _ => epal2 } }).ToList();

    [Fact]
    public void PalletLimit_SwitchesToTheNextType()
    {
        // Senza limite servirebbero 2 EPAL 2 + 1 EPAL 6. Con un solo EPAL 2 (18 pezzi) il resto va sugli altri tipi.
        var types = new List<BoxType> { new() { Code = "A", Length = 400, Width = 500, Height = 500, WeightKg = 1, Quantity = 40 } };
        var s = ShipmentOptimizer.Optimize(WithLimits(1, 0, 0), types, Fast);
        AssertConsistent(s, types);
        Assert.Empty(s.UnplacedTypeIndexes);
        Assert.False(s.PalletLimitReached);
        Assert.Equal(1, s.Pallets.Count(p => p.Pallet.Name == "EPAL 2 / EPAL 3"));
        Assert.Equal("EPAL 2 / EPAL 3", s.Pallets[0].Pallet.Name);
        Assert.Equal(18, s.Pallets[0].Result.PlacedCount);
        Assert.Equal("EPAL 1", s.Pallets[1].Pallet.Name); // il più grande tra quelli ancora disponibili
    }

    [Fact]
    public void AllTypesExhausted_LeftoverBoxesAreReportedAsLimitReached()
    {
        // Un pallet per tipo non basta per 40 pezzi (EPAL 2 ne tiene 18, EPAL 6 al massimo 6).
        var types = new List<BoxType> { new() { Code = "A", Length = 400, Width = 500, Height = 500, WeightKg = 1, Quantity = 40 } };
        var s = ShipmentOptimizer.Optimize(WithLimits(1, 1, 1), types, Fast);
        AssertConsistent(s, types);
        Assert.Equal(["EPAL 2 / EPAL 3", "EPAL 1", "EPAL 6"], s.Pallets.Select(p => p.Pallet.Name));
        Assert.NotEmpty(s.UnplacedTypeIndexes);
        Assert.True(s.PalletLimitReached);

        // Senza limiti tutto parte e il limite non viene segnalato.
        var free = ShipmentOptimizer.Optimize(WithLimits(0, 0, 0), types, Fast);
        Assert.Empty(free.UnplacedTypeIndexes);
        Assert.False(free.PalletLimitReached);
    }

    [Fact]
    public void PalletLimit_DefaultsToZero() => Assert.All(Standard, p => Assert.Equal(0, p.MaxCount));

    [Fact]
    public void FewBoxes_UseOnlyTheSmallestPalletThatHoldsThemAll()
    {
        var types = new List<BoxType> { new() { Code = "A", Length = 300, Width = 300, Height = 300, WeightKg = 2, Quantity = 4 } };
        var s = ShipmentOptimizer.Optimize(Standard, types, Fast);
        AssertConsistent(s, types);
        var p = Assert.Single(s.Pallets);
        Assert.Equal("EPAL 6", p.Pallet.Name);
    }

    [Fact]
    public void BoxTooBigForHalfPallet_StaysOnAFullPallet()
    {
        var types = new List<BoxType> { new() { Code = "Lungo", Length = 1100, Width = 700, Height = 300, WeightKg = 10, Quantity = 1 } };
        var s = ShipmentOptimizer.Optimize(Standard, types, Fast);
        AssertConsistent(s, types);
        // Entra in EPAL 1 (120x80): è il più piccolo che lo contiene.
        Assert.Equal("EPAL 1", Assert.Single(s.Pallets).Pallet.Name);
    }

    [Fact]
    public void WeightLimit_OpensMorePallets()
    {
        var pallets = Standard.Select(p => p with { MaxWeightKg = 300 }).ToList();
        var types = new List<BoxType> { new() { Code = "Pesante", Length = 300, Width = 300, Height = 300, WeightKg = 100, Quantity = 7 } };
        var s = ShipmentOptimizer.Optimize(pallets, types, Fast);
        AssertConsistent(s, types);
        Assert.Equal(7, s.PlacedCount);
        Assert.Equal(3, s.Pallets.Count); // 3 + 3 + 1
    }

    [Fact]
    public void BoxThatFitsNoPallet_IsReported_AndTheRestIsShipped()
    {
        var types = new List<BoxType>
        {
            new() { Code = "Enorme", Length = 1500, Width = 1100, Height = 100, WeightKg = 1, Quantity = 2, Mandatory = true },
            new() { Code = "A", Length = 400, Width = 400, Height = 400, WeightKg = 1, Quantity = 5 },
        };
        var s = ShipmentOptimizer.Optimize(Standard, types, Fast);
        AssertConsistent(s, types);
        Assert.Equal(5, s.PlacedCount);
        Assert.Equal([0, 0], s.UnplacedTypeIndexes);
        Assert.Equal(2, s.MandatoryUnplacedCount);
    }

    [Fact]
    public void MixedLoad_AllBoxesAreShipped()
    {
        var types = new List<BoxType>
        {
            new() { Code = "G", Length = 800, Width = 600, Height = 500, WeightKg = 22, Quantity = 4, Layer = 1 },
            new() { Code = "M", Length = 600, Width = 400, Height = 400, WeightKg = 12, Quantity = 10, Mandatory = true },
            new() { Code = "F", Length = 500, Width = 500, Height = 250, WeightKg = 8, Quantity = 8, KeepUpright = false },
            new() { Code = "S", Length = 400, Width = 300, Height = 300, WeightKg = 6, Quantity = 20 },
            new() { Code = "X", Length = 300, Width = 200, Height = 200, WeightKg = 3, Quantity = 30, KeepUpright = false },
        };
        var s = ShipmentOptimizer.Optimize(Standard, types, Fast);
        AssertConsistent(s, types);
        Assert.Empty(s.UnplacedTypeIndexes);
        Assert.True(s.Pallets.Count >= 2);
        // I pacchi a strato 1 obbligato restano a terra su qualsiasi pallet.
        Assert.All(s.Pallets.SelectMany(p => p.Result.Placements).Where(p => p.TypeIndex == 0), p => Assert.Equal(1, p.Layer));
    }

    [Fact]
    public void Csv_HasShipmentCodeOnEveryRow()
    {
        var csv = Path.GetTempFileName();
        try
        {
            List<BoxType> boxes = [new() { Code = "A", Length = 300, Width = 300, Height = 300, WeightKg = 1, Quantity = 3 }];
            var s = ShipmentOptimizer.Optimize(Standard, boxes, Fast);
            ProjectFile.ExportCsv(csv, s);
            var lines = File.ReadAllLines(csv);
            Assert.Equal(1 + 3, lines.Length);
            Assert.All(lines.Skip(1), l => Assert.StartsWith(s.Id + ";1;1;EPAL 6;", l));
        }
        finally { File.Delete(csv); }
    }
}
