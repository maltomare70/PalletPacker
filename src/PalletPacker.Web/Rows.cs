using PalletPacker.Core;

namespace PalletPacker.Web;

/// <summary>
/// Limitazioni della versione demo (temporanea).
/// Disattivata di default; si attiva compilando con  -p:DemoMode=true  (vedi PalletPacker.Web.csproj).
/// </summary>
public static class Demo
{
#if DEMO
    public static bool IsActive => true;
#else
    public static bool IsActive => false;
#endif

    /// <summary>Numero massimo di pacchi (somma delle quantità) consentito nella demo.</summary>
    public const int MaxBoxes = 10;

    public static string Title => IsActive ? $"Pallet Packer — VERSIONE DEMO (max {MaxBoxes} pacchi)" : "Pallet Packer";
}

/// <summary>Colori dei tipi di pacco (stessa tavolozza dell'app desktop).</summary>
public static class Palette
{
    public static readonly string[] Colors =
    [
        "#4E79A7", "#F28E2B", "#59A14F", "#E15759", "#76B7B2", "#EDC948",
        "#B07AA1", "#FF9DA7", "#9C755F", "#BAB0AC", "#2F4B7C", "#8CD17D",
    ];

    public static string For(int typeIndex) => Colors[typeIndex % Colors.Length];
}

/// <summary>Riga modificabile della tabella pacchi (misure in cm, come le usa l'operatore).</summary>
public sealed class BoxRow
{
    public string Code { get; set; } = "";
    public double LengthCm { get; set; } = 40;
    public double WidthCm { get; set; } = 30;
    public double HeightCm { get; set; } = 30;
    public double WeightKg { get; set; } = 5;
    public int Quantity { get; set; } = 1;
    public bool KeepUpright { get; set; } = true;

    /// <summary>Strato obbligato: 0 = libero.</summary>
    public int Layer { get; set; }

    /// <summary>Tutti i pezzi devono essere caricati.</summary>
    public bool Mandatory { get; set; }

    /// <summary>Riga spuntata nella tabella (per rimuoverla o evidenziare il tipo nel 3D).</summary>
    public bool Selected { get; set; }

    public BoxType ToModel() => new()
    {
        Code = string.IsNullOrWhiteSpace(Code) ? "?" : Code.Trim(),
        Length = Mm(LengthCm),
        Width = Mm(WidthCm),
        Height = Mm(HeightCm),
        WeightKg = Math.Max(0, WeightKg),
        Quantity = Math.Max(0, Quantity),
        KeepUpright = KeepUpright,
        Layer = Layer,
        Mandatory = Mandatory,
    };

    public static BoxRow FromModel(BoxType b) => new()
    {
        Code = b.Code,
        LengthCm = b.Length / 10.0,
        WidthCm = b.Width / 10.0,
        HeightCm = b.Height / 10.0,
        WeightKg = b.WeightKg,
        Quantity = b.Quantity,
        KeepUpright = b.KeepUpright,
        Layer = b.Layer,
        Mandatory = b.Mandatory,
    };

    public static int Mm(double cm) => (int)Math.Round(cm * 10);
}

/// <summary>Riga modificabile della tabella dei tipi di pallet (misure in cm).</summary>
public sealed class PalletRow
{
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = "";
    public double LengthCm { get; set; }
    public double WidthCm { get; set; }
    public double MaxHeightCm { get; set; } = 165;
    public double MaxWeightKg { get; set; } = 1000;

    /// <summary>Numero massimo di pallet di questo tipo: 0 = nessun limite.</summary>
    public int MaxCount { get; set; }

    public PalletOption ToModel() => new()
    {
        Enabled = Enabled,
        Name = string.IsNullOrWhiteSpace(Name) ? "Pallet" : Name.Trim(),
        Length = BoxRow.Mm(LengthCm),
        Width = BoxRow.Mm(WidthCm),
        MaxLoadHeight = BoxRow.Mm(MaxHeightCm),
        MaxWeightKg = MaxWeightKg,
        MaxCount = MaxCount,
    };

    public static PalletRow FromModel(PalletOption o) => new()
    {
        Enabled = o.Enabled,
        Name = o.Name,
        LengthCm = o.Length / 10.0,
        WidthCm = o.Width / 10.0,
        MaxHeightCm = o.MaxLoadHeight / 10.0,
        MaxWeightKg = o.MaxWeightKg,
        MaxCount = o.MaxCount,
    };
}

/// <summary>IProgress che esegue subito il callback (nel browser c'è un solo thread).</summary>
public sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
