using PalletPacker.Core;

namespace PalletPacker.Tests;

[Collection("Ottimizzatore")] // test a tempo: in sequenza, senza contendersi la CPU
public class PackerTests
{
    private static readonly PalletSpec Pallet = new();

    private static List<BoxType> Mixed() =>
    [
        new() { Code = "G", Length = 800, Width = 600, Height = 500, WeightKg = 22, Quantity = 4 },
        new() { Code = "M", Length = 600, Width = 400, Height = 400, WeightKg = 12, Quantity = 10 },
        new() { Code = "F", Length = 500, Width = 500, Height = 250, WeightKg = 8, Quantity = 8, KeepUpright = false },
        new() { Code = "S", Length = 400, Width = 300, Height = 300, WeightKg = 6, Quantity = 20 },
        new() { Code = "X", Length = 300, Width = 200, Height = 200, WeightKg = 3, Quantity = 30, KeepUpright = false },
    ];

    private static void AssertValid(PackResult r, IReadOnlyList<BoxType> types)
    {
        var ps = r.Placements;
        foreach (var p in ps)
        {
            Assert.InRange(p.X, 0, r.Pallet.Length - p.Dx);
            Assert.InRange(p.Y, 0, r.Pallet.Width - p.Dy);
            Assert.InRange(p.Z, 0, r.Pallet.MaxLoadHeight - p.Dz);

            var dims = new[] { p.Dx, p.Dy, p.Dz }.Order().ToArray();
            var orig = new[] { p.Type.Length, p.Type.Width, p.Type.Height }.Order().ToArray();
            Assert.Equal(orig, dims);
            if (p.Type.KeepUpright) Assert.Equal(p.Type.Height, p.Dz);
        }

        for (int i = 0; i < ps.Count; i++)
            for (int j = i + 1; j < ps.Count; j++)
            {
                var a = ps[i]; var b = ps[j];
                bool overlap = a.X < b.Right && b.X < a.Right && a.Y < b.Back && b.Y < a.Back && a.Z < b.Top && b.Z < a.Top;
                Assert.False(overlap, $"Sovrapposizione tra #{a.Sequence} e #{b.Sequence}");
            }

        // Ogni pacco sollevato poggia almeno per MinSupportRatio su pacchi posati PRIMA di lui.
        for (int i = 0; i < ps.Count; i++)
        {
            var p = ps[i];
            if (p.Z == 0) continue;
            long area = 0;
            for (int j = 0; j < i; j++)
            {
                var b = ps[j];
                if (b.Top != p.Z) continue;
                long ox = Math.Max(0, Math.Min(p.Right, b.Right) - Math.Max(p.X, b.X));
                long oy = Math.Max(0, Math.Min(p.Back, b.Back) - Math.Max(p.Y, b.Y));
                area += ox * oy;
            }
            Assert.True(area >= r.Pallet.MinSupportRatio * p.Dx * p.Dy - 1e-6, $"Pacco #{p.Sequence} non sufficientemente appoggiato");
        }

        // Strati coerenti, strati obbligati rispettati, e nessun pacco infilato sotto uno posato prima.
        for (int i = 0; i < ps.Count; i++)
        {
            var p = ps[i];
            Assert.Equal(ExtremePointPacker.LayerOf(p.X, p.Y, p.Z, p.Dx, p.Dy, ps.Take(i)), p.Layer);
            if (p.Type.Layer > 0) Assert.Equal(p.Type.Layer, p.Layer);
            for (int j = i + 1; j < ps.Count; j++)
            {
                var q = ps[j];
                bool xy = p.X < q.Right && q.X < p.Right && p.Y < q.Back && q.Y < p.Back;
                Assert.False(xy && q.Top <= p.Z, $"Pacco #{q.Sequence} sotto il pacco #{p.Sequence} posato prima");
            }
        }

        Assert.True(r.TotalWeightKg <= r.Pallet.MaxWeightKg + 1e-9);
        Assert.Equal(ExtremePointPacker.ExpandItems(types).Count, r.RequestedCount);
    }

    [Fact]
    public void IdenticalBoxes_FillLayersExactly()
    {
        // 400x400 su 1200x800 => 6 per strato; altezza 1650/400 => 4 strati => 24 pacchi
        var types = new List<BoxType> { new() { Code = "A", Length = 400, Width = 400, Height = 400, WeightKg = 1, Quantity = 30 } };
        var r = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions());
        AssertValid(r, types);
        Assert.Equal(24, r.PlacedCount);
    }

    [Fact]
    public void RotationAllowsBetterFit()
    {
        // 800x400: solo ruotandolo a 400x800 se ne mettono 3 per strato (oltre a 1200/800=1 nell'altra direzione)
        var types = new List<BoxType> { new() { Code = "A", Length = 800, Width = 400, Height = 500, WeightKg = 1, Quantity = 3 } };
        var r = new ExtremePointPacker(Pallet with { MaxLoadHeight = 500 }, types).Pack(ExtremePointPacker.ExpandItems(types));
        AssertValid(r, types);
        Assert.Equal(3, r.PlacedCount);
    }

    [Fact]
    public void WeightLimitIsRespected()
    {
        var types = new List<BoxType> { new() { Code = "A", Length = 300, Width = 200, Height = 200, WeightKg = 30, Quantity = 100 } };
        var r = PackingOptimizer.Optimize(Pallet with { MaxWeightKg = 500 }, types, new OptimizerOptions());
        AssertValid(r, types);
        Assert.Equal(16, r.PlacedCount);
    }

    [Fact]
    public void OversizedBoxIsNotPlaced()
    {
        var types = new List<BoxType> { new() { Code = "Big", Length = 1300, Width = 900, Height = 100, WeightKg = 1, Quantity = 1 } };
        var r = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions());
        Assert.Equal(0, r.PlacedCount);
        Assert.Single(r.UnplacedTypeIndexes);
    }

    [Theory]
    [InlineData(Objective.MaxCount)]
    [InlineData(Objective.MaxVolume)]
    public void MixedBoxes_ProduceValidLayout(Objective objective)
    {
        var types = Mixed();
        var r = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions { Objective = objective, TimeLimit = TimeSpan.FromSeconds(1) });
        AssertValid(r, types);
        Assert.True(r.FillRatioUsed > 0.85, $"Riempimento solo {r.FillRatioUsed:P1} ({r.PlacedCount} pacchi)");
    }

    [Fact]
    public void OptimizerIsNotWorseThanGreedy()
    {
        var types = Mixed();
        var greedy = new ExtremePointPacker(Pallet, types)
            .Pack(ExtremePointPacker.ExpandItems(types).OrderByDescending(i => types[i].Volume).ToList());
        var opt = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions { TimeLimit = TimeSpan.FromSeconds(1) });
        Assert.True(opt.PlacedCount >= greedy.PlacedCount);
    }

    [Fact]
    public void ForcedLayers_AreRespected()
    {
        var types = Mixed();
        types[0] = types[0] with { Layer = 1 };
        types[3] = types[3] with { Layer = 2 };
        var r = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions { TimeLimit = TimeSpan.FromSeconds(1) });
        AssertValid(r, types);
        // Sul piano 120x80 entra un solo pacco 80x60: deve esserci, e tutti i "Grande" devono stare a terra.
        Assert.Contains(r.Placements, p => p.TypeIndex == 0);
        Assert.Contains(r.Placements, p => p.TypeIndex == 3);
    }

    [Fact]
    public void Layer2Box_WaitsForTheLayerBelow()
    {
        // Il coperchio è richiesto al 2° strato ma arriva per primo nella sequenza: va posato sopra i 4 pacchi.
        var types = new List<BoxType>
        {
            new() { Code = "Coperchio", Length = 1200, Width = 800, Height = 100, WeightKg = 5, Quantity = 1, Layer = 2 },
            new() { Code = "A", Length = 600, Width = 400, Height = 400, WeightKg = 5, Quantity = 4 },
        };
        var r = new ExtremePointPacker(Pallet, types).Pack([0, 1, 1, 1, 1]);
        AssertValid(r, types);
        Assert.Equal(5, r.PlacedCount);
        var lid = Assert.Single(r.Placements, p => p.TypeIndex == 0);
        Assert.Equal(400, lid.Z);
        Assert.Equal(2, lid.Layer);
    }

    [Fact]
    public void UnreachableLayer_LeavesBoxUnplaced()
    {
        var types = new List<BoxType>
        {
            new() { Code = "A", Length = 400, Width = 400, Height = 400, WeightKg = 1, Quantity = 2 },
            new() { Code = "Alto", Length = 400, Width = 400, Height = 400, WeightKg = 1, Quantity = 1, Layer = 5 },
        };
        var r = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions { TimeLimit = TimeSpan.FromMilliseconds(300) });
        AssertValid(r, types);
        Assert.Equal(2, r.PlacedCount);
        Assert.Equal([1], r.UnplacedTypeIndexes);
    }

    [Fact]
    public void MandatoryBoxes_AreAllLoaded_EvenAgainstTheObjective()
    {
        // Con "massimo numero" l'ottimizzatore preferirebbe i pacchi piccoli: i 10 "M" obbligatori devono esserci comunque.
        var types = Mixed();
        types[1] = types[1] with { Mandatory = true };
        var r = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions { TimeLimit = TimeSpan.FromSeconds(1) });
        AssertValid(r, types);
        Assert.Equal(10, r.Placements.Count(p => p.TypeIndex == 1));
        Assert.Equal(0, r.MandatoryUnplacedCount);
    }

    [Fact]
    public void ImpossibleMandatoryBoxes_AreReported()
    {
        // Sul piano 120x80 entra un solo 80x60 e lo strato 1 è obbligato: 3 restano fuori.
        var types = Mixed();
        types[0] = types[0] with { Mandatory = true, Layer = 1 };
        var r = PackingOptimizer.Optimize(Pallet, types, new OptimizerOptions { TimeLimit = TimeSpan.FromMilliseconds(500) });
        AssertValid(r, types);
        Assert.Equal(1, r.Placements.Count(p => p.TypeIndex == 0));
        Assert.Equal(3, r.MandatoryUnplacedCount);
    }
}
