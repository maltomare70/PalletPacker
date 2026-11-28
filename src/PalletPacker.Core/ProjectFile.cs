using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PalletPacker.Core;

/// <summary>
/// Progetto salvabile su disco (JSON). È lo stesso formato per Salva e Apri: contiene esattamente
/// i dati dell'interfaccia (misure in millimetri, appoggio minimo in percentuale).
/// </summary>
public sealed record ProjectData
{
    /// <summary>
    /// Codice della spedizione, di solito assegnato dal sistema esterno: un testo qualsiasi, senza controlli.
    /// Null = non ancora assegnato: al calcolo viene generato un GUID.
    /// </summary>
    public string? ShipmentId { get; init; }

    public Objective Objective { get; init; } = Objective.MaxCount;

    /// <summary>Tempo di ottimizzazione per pallet, in secondi.</summary>
    public int TimeLimitSeconds { get; init; } = 3;

    /// <summary>Appoggio minimo (0..100 %) della base di un pacco sui pacchi sottostanti, comune a tutti i pallet.</summary>
    public double MinSupportPercent { get; init; } = 75;

    /// <summary>Tipi di pallet utilizzabili nella spedizione.</summary>
    public List<PalletOption> PalletTypes { get; init; } = PalletCatalog.Standard();

    public List<BoxType> Boxes { get; init; } = [];

    /// <summary>Tipi di pallet attivi, pronti per il calcolo.</summary>
    public List<PalletSpec> EnabledPallets() =>
        PalletTypes.Where(p => p.Enabled).Select(p => p.ToSpec(Math.Clamp(MinSupportPercent / 100.0, 0, 1))).ToList();
}

public static class ProjectFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // lettere accentate leggibili
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(ProjectData data) => JsonSerializer.Serialize(data, Options);

    public static ProjectData Deserialize(string json)
    {
        var node = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("File di progetto non valido.");
        MigrateOldFormats(node);
        NormalizeShipmentId(node);
        return node.Deserialize<ProjectData>(Options) ?? throw new InvalidDataException("File di progetto non valido.");
    }

    public static void Save(string path, ProjectData data) =>
        File.WriteAllText(path, Serialize(data), new UTF8Encoding(false));

    public static ProjectData Load(string path) => Deserialize(File.ReadAllText(path));

    /// <summary>
    /// Il codice spedizione è un testo libero, usato così com'è (nessun controllo di formato).
    /// Vuoto o solo spazi = codice non assegnato. Un numero scritto senza virgolette viene letto come testo.
    /// </summary>
    private static void NormalizeShipmentId(JsonObject root)
    {
        if (root["ShipmentId"] is not JsonValue value) return;
        var text = value.TryGetValue<string>(out var s) ? s : value.ToJsonString();
        root["ShipmentId"] = string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>
    /// Converte i file delle versioni precedenti nel formato attuale (vengono solo letti, mai scritti così):
    /// <list type="bullet">
    /// <item>pallet singolo: sezione "Pallet" con l'appoggio minimo come "MinSupportRatio" (0..1);</item>
    /// <item>primi file multi-pallet: "PalletTypes" con i dati annidati in "Spec".</item>
    /// </list>
    /// </summary>
    private static void MigrateOldFormats(JsonObject root)
    {
        double? ratio = null;

        if (root["PalletTypes"] is JsonArray types)
            for (int i = 0; i < types.Count; i++)
            {
                if (types[i] is not JsonObject item || item["Spec"] is not JsonObject spec) continue;
                ratio ??= spec["MinSupportRatio"]?.GetValue<double>();
                var flat = new JsonObject { ["Enabled"] = item["Enabled"]?.DeepClone() ?? true };
                foreach (var key in new[] { "Name", "Length", "Width", "MaxLoadHeight", "MaxWeightKg", "MaxCount" })
                    if (spec[key] is { } v) flat[key] = v.DeepClone();
                types[i] = flat;
            }

        if (root["Pallet"] is JsonObject legacy)
        {
            ratio ??= legacy["MinSupportRatio"]?.GetValue<double>();
            if (root["PalletTypes"] is null)
                root["PalletTypes"] = JsonSerializer.SerializeToNode(PalletCatalog.Standard(
                    legacy["MaxLoadHeight"]?.GetValue<int>() ?? 1650,
                    legacy["MaxWeightKg"]?.GetValue<double>() ?? 1000), Options);
            root.Remove("Pallet");
        }

        if (root["MinSupportPercent"] is null && ratio is { } r) root["MinSupportPercent"] = r * 100;
    }

    /// <summary>
    /// Esporta il piano di carico di tutta la spedizione in CSV (separatore ';', compatibile con Excel in italiano).
    /// Ogni riga riporta il codice spedizione e il pallet su cui va caricato il pacco.
    /// </summary>
    public static void ExportCsv(string path, Shipment shipment) =>
        File.WriteAllText(path, BuildCsv(shipment), new UTF8Encoding(true));

    /// <summary>Testo CSV del piano di carico (vedi <see cref="ExportCsv"/>), senza scrivere su disco.</summary>
    public static string BuildCsv(Shipment shipment)
    {
        var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        var sb = new StringBuilder();
        sb.AppendLine("CodiceSpedizione;Pallet;PalletTotali;TipoPallet;PalletLung_mm;PalletLarg_mm;Sequenza;Strato;Codice;X_mm;Y_mm;Z_mm;Lung_mm;Larg_mm;Alt_mm;Peso_kg");
        foreach (var sp in shipment.Pallets)
            foreach (var p in sp.Result.Placements)
                sb.AppendLine(string.Join(';', Csv(shipment.Id), sp.Number, shipment.Pallets.Count, Csv(sp.Pallet.Name),
                    sp.Pallet.Length, sp.Pallet.Width, p.Sequence, p.Layer, Csv(p.Type.Code),
                    p.X, p.Y, p.Z, p.Dx, p.Dy, p.Dz, p.Type.WeightKg.ToString(it)));
        foreach (int i in shipment.UnplacedTypeIndexes)
            sb.AppendLine(string.Join(';', Csv(shipment.Id), "NON CARICATO", "", "", "", "", "", "", Csv(shipment.Types[i].Code),
                "", "", "", "", "", "", shipment.Types[i].WeightKg.ToString(it)));
        return sb.ToString();
    }

    private static string Csv(string v) =>
        v.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? '"' + v.Replace("\"", "\"\"") + '"' : v;
}
