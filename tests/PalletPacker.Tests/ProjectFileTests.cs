using System.Text.Json.Nodes;
using PalletPacker.Core;

namespace PalletPacker.Tests;

[Collection("Ottimizzatore")] // contiene un calcolo a tempo: in sequenza con gli altri
public class ProjectFileTests
{
    private const string Id = "SPED-2026/001";

    private static ProjectData Sample()
    {
        var pallets = PalletCatalog.Standard();
        pallets[1] = pallets[1] with { MaxCount = 3, MaxWeightKg = 1250 };
        pallets[2] = pallets[2] with { Enabled = false, MaxLoadHeight = 1200 };
        return new ProjectData
        {
            ShipmentId = Id,
            Objective = Objective.MaxVolume,
            TimeLimitSeconds = 7,
            MinSupportPercent = 60,
            PalletTypes = pallets,
            Boxes =
            [
                new() { Code = "Cassa è grande", Length = 800, Width = 600, Height = 500, WeightKg = 22.5, Quantity = 4, Layer = 1 },
                new() { Code = "M", Length = 600, Width = 400, Height = 400, WeightKg = 12, Quantity = 10, Mandatory = true, KeepUpright = false },
            ],
        };
    }

    [Fact]
    public void SaveThenOpen_GivesBackTheSameData()
    {
        var data = Sample();
        var back = ProjectFile.Deserialize(ProjectFile.Serialize(data));
        Assert.Equal(Id, back.ShipmentId);
        Assert.Equal(data.Objective, back.Objective);
        Assert.Equal(data.TimeLimitSeconds, back.TimeLimitSeconds);
        Assert.Equal(data.MinSupportPercent, back.MinSupportPercent);
        Assert.Equal(data.PalletTypes, back.PalletTypes);
        Assert.Equal(data.Boxes, back.Boxes);
    }

    [Fact]
    public void SaveOpenSave_ProducesTheIdenticalFile()
    {
        var first = ProjectFile.Serialize(Sample());
        var second = ProjectFile.Serialize(ProjectFile.Deserialize(first));
        Assert.Equal(first, second);
    }

    [Fact]
    public void File_ContainsOnlyTheProjectData()
    {
        var root = JsonNode.Parse(ProjectFile.Serialize(Sample()))!.AsObject();
        Assert.Equal(["ShipmentId", "Objective", "TimeLimitSeconds", "MinSupportPercent", "PalletTypes", "Boxes"], root.Select(p => p.Key));
        Assert.Equal("SPED-2026/001", root["ShipmentId"]!.GetValue<string>());
        Assert.Equal(60, root["MinSupportPercent"]!.GetValue<double>());

        var pallet = root["PalletTypes"]![0]!.AsObject();
        Assert.Equal(["Enabled", "Name", "Length", "Width", "MaxLoadHeight", "MaxWeightKg", "MaxCount"], pallet.Select(p => p.Key));

        var box = root["Boxes"]![0]!.AsObject();
        Assert.DoesNotContain("Volume", box.Select(p => p.Key));
        Assert.Equal("Cassa è grande", box["Code"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("3f2b8c1e-4d5a-4b6c-9e7f-0a1b2c3d4e5f")]
    [InlineData("{3F2B8C1E-4D5A-4B6C-9E7F-0A1B2C3D4E5F}")]
    [InlineData("SPED-2026-001")]
    [InlineData("Ordine 4711; cliente Rossi")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("  con spazi  ")]
    public void ShipmentId_IsAnyText_KeptExactlyAsWritten(string text)
    {
        var p = ProjectFile.Deserialize(ProjectFile.Serialize(new ProjectData { ShipmentId = text }));
        Assert.Equal(text, p.ShipmentId);
        Assert.Equal(ProjectFile.Serialize(new ProjectData { ShipmentId = text }), ProjectFile.Serialize(p));
    }

    [Fact]
    public void ShipmentId_WrittenAsNumber_IsReadAsText() =>
        Assert.Equal("12345", ProjectFile.Deserialize("""{ "ShipmentId": 12345 }""").ShipmentId);

    [Theory]
    [InlineData("""{ "ShipmentId": null }""")]
    [InlineData("""{ "ShipmentId": "" }""")]
    [InlineData("""{ "ShipmentId": "   " }""")]
    [InlineData("""{ }""")]
    public void MissingShipmentId_IsNull(string json) => Assert.Null(ProjectFile.Deserialize(json).ShipmentId);

    [Fact]
    public void Csv_QuotesAShipmentCodeContainingTheSeparator()
    {
        var csv = Path.GetTempFileName();
        try
        {
            List<BoxType> boxes = [new() { Code = "A", Length = 300, Width = 300, Height = 300, WeightKg = 1, Quantity = 1 }];
            var s = ShipmentOptimizer.Optimize(Sample().EnabledPallets(), boxes,
                new OptimizerOptions { TimeLimit = TimeSpan.Zero }, shipmentId: "Ordine 4711; cliente Rossi");
            ProjectFile.ExportCsv(csv, s);
            Assert.StartsWith("\"Ordine 4711; cliente Rossi\";1;1;", File.ReadAllLines(csv)[1]);
        }
        finally { File.Delete(csv); }
    }

    [Fact]
    public void ShipmentOptimizer_UsesTheGivenShipmentId()
    {
        var data = Sample();
        var s = ShipmentOptimizer.Optimize(data.EnabledPallets(), data.Boxes,
            new OptimizerOptions { TimeLimit = TimeSpan.FromMilliseconds(100) }, shipmentId: data.ShipmentId);
        Assert.Equal(Id, s.Id);
        // Senza codice (o con codice vuoto) se ne genera uno: un GUID.
        foreach (var missing in new[] { null, "", "   " })
        {
            var generated = ShipmentOptimizer.Optimize(data.EnabledPallets(), data.Boxes,
                new OptimizerOptions { TimeLimit = TimeSpan.Zero }, shipmentId: missing).Id;
            Assert.True(Guid.TryParse(generated, out _), generated);
        }
    }

    [Fact]
    public void EnabledPallets_ApplyTheSharedMinimumSupport()
    {
        var specs = Sample().EnabledPallets();
        Assert.Equal(["EPAL 1", "EPAL 2 / EPAL 3"], specs.Select(p => p.Name));
        Assert.All(specs, p => Assert.Equal(0.60, p.MinSupportRatio, 9));
        Assert.Equal(3, specs[1].MaxCount);
    }

    [Fact]
    public void SingleLoadPalletFile_IsConverted()
    {
        // Formato della versione a pallet singolo.
        var p = ProjectFile.Deserialize("""
            { "Pallet": { "Length": 1200, "Width": 800, "MaxLoadHeight": 1500, "MaxWeightKg": 800, "MinSupportRatio": 0.6 },
              "Boxes": [ { "Code": "A", "Length": 100, "Width": 100, "Height": 100, "Quantity": 2 } ] }
            """);
        Assert.Equal(60, p.MinSupportPercent, 9);
        Assert.Equal(3, p.PalletTypes.Count);
        Assert.All(p.PalletTypes, t => { Assert.Equal(1500, t.MaxLoadHeight); Assert.Equal(800, t.MaxWeightKg); });
        Assert.Single(p.Boxes);
        Assert.DoesNotContain("\"Pallet\"", ProjectFile.Serialize(p));
    }

    [Fact]
    public void FirstMultiPalletFile_WithNestedSpec_IsConverted()
    {
        // Formato dei primi file multi-pallet: "Pallet" obsoleto e dati annidati in "Spec".
        var p = ProjectFile.Deserialize("""
            { "Pallet": { "Length": 1200, "Width": 800 },
              "PalletTypes": [
                { "Spec": { "Name": "EPAL 1", "Length": 1200, "Width": 800, "MaxLoadHeight": 1650, "MaxWeightKg": 1000,
                            "MinSupportRatio": 0.8, "DeckHeight": 144, "MaxCount": 2, "Area": 960000 }, "Enabled": false } ],
              "Boxes": [] }
            """);
        var t = Assert.Single(p.PalletTypes);
        Assert.Equal(new PalletOption { Enabled = false, Name = "EPAL 1", Length = 1200, Width = 800, MaxLoadHeight = 1650, MaxWeightKg = 1000, MaxCount = 2 }, t);
        Assert.Equal(80, p.MinSupportPercent, 9);
    }

    [Fact]
    public void SaveToDisk_AndLoad_RoundTrip()
    {
        var path = Path.GetTempFileName();
        try
        {
            ProjectFile.Save(path, Sample());
            Assert.Equal(ProjectFile.Serialize(Sample()), File.ReadAllText(path));
            Assert.Equal(Sample().PalletTypes, ProjectFile.Load(path).PalletTypes);
        }
        finally { File.Delete(path); }
    }
}
