namespace PalletPacker.Core;

/// <summary>Caratteristiche del pallet. Tutte le misure sono in millimetri.</summary>
public sealed record PalletSpec
{
    /// <summary>Nome del tipo di pallet (es. "EPAL 1").</summary>
    public string Name { get; init; } = "EPAL 1";

    /// <summary>Lunghezza del piano (asse X).</summary>
    public int Length { get; init; } = 1200;

    /// <summary>Larghezza del piano (asse Y).</summary>
    public int Width { get; init; } = 800;

    /// <summary>Altezza massima del carico sopra il piano della pedana (asse Z).</summary>
    public int MaxLoadHeight { get; init; } = 1650;

    /// <summary>Peso massimo del carico in kg.</summary>
    public double MaxWeightKg { get; init; } = 1000;

    /// <summary>Quota minima (0..1) della base di un pacco che deve poggiare su altri pacchi.</summary>
    public double MinSupportRatio { get; init; } = 0.75;

    /// <summary>Spessore della pedana: usato solo per la visualizzazione.</summary>
    public int DeckHeight { get; init; } = 144;

    /// <summary>
    /// Numero massimo di pallet di questo tipo in una spedizione: 0 = nessun limite.
    /// Raggiunto il limite si passa agli altri tipi.
    /// </summary>
    public int MaxCount { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public long Area => (long)Length * Width;

    /// <summary>Descrizione breve, es. "EPAL 1 (120 × 80 cm)".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => $"{Name} ({Length / 10.0:0.#} × {Width / 10.0:0.#} cm)";
}

/// <summary>
/// Un tipo di pallet utilizzabile nella spedizione, così come viene salvato nel file di progetto.
/// Misure in millimetri. L'appoggio minimo è comune a tutti i pallet ed è salvato nel progetto.
/// </summary>
public sealed record PalletOption
{
    public bool Enabled { get; init; } = true;
    public string Name { get; init; } = "";
    public int Length { get; init; }
    public int Width { get; init; }
    public int MaxLoadHeight { get; init; } = 1650;
    public double MaxWeightKg { get; init; } = 1000;

    /// <summary>Numero massimo di pallet di questo tipo: 0 = nessun limite.</summary>
    public int MaxCount { get; init; }

    public PalletSpec ToSpec(double minSupportRatio) => new()
    {
        Name = Name, Length = Length, Width = Width,
        MaxLoadHeight = MaxLoadHeight, MaxWeightKg = MaxWeightKg, MaxCount = MaxCount,
        MinSupportRatio = minSupportRatio,
    };
}

/// <summary>Pallet standard europei.</summary>
public static class PalletCatalog
{
    /// <summary>
    /// EPAL 1 (1200 × 800), EPAL 2 / EPAL 3 (1200 × 1000), EPAL 6 mezzo pallet (800 × 600).
    /// Altezza e peso massimi si possono modificare per ciascun tipo.
    /// </summary>
    public static List<PalletOption> Standard(int maxLoadHeight = 1650, double maxWeightKg = 1000)
    {
        PalletOption Make(string name, int l, int w) => new()
        {
            Name = name, Length = l, Width = w, MaxLoadHeight = maxLoadHeight, MaxWeightKg = maxWeightKg,
        };
        return
        [
            Make("EPAL 1", 1200, 800),
            Make("EPAL 2 / EPAL 3", 1200, 1000),
            Make("EPAL 6", 800, 600),
        ];
    }
}

/// <summary>Un pallet della spedizione, con il suo piano di carico.</summary>
public sealed record ShipmentPallet(int Number, PackResult Result)
{
    public PalletSpec Pallet => Result.Pallet;
}

/// <summary>
/// Spedizione multi-pallet: tutti i pallet sono identificati da un unico codice spedizione (GUID).
/// </summary>
public sealed record Shipment
{
    /// <summary>Codice spedizione: testo libero (di default un GUID).</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString();
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public required IReadOnlyList<ShipmentPallet> Pallets { get; init; }

    /// <summary>Pezzi che non entrano in nessun tipo di pallet (indici dei tipi, uno per pezzo).</summary>
    public required IReadOnlyList<int> UnplacedTypeIndexes { get; init; }

    public required IReadOnlyList<BoxType> Types { get; init; }

    /// <summary>True se restano pacchi da spedire perché tutti i tipi di pallet hanno raggiunto il numero massimo.</summary>
    public bool PalletLimitReached { get; init; }

    public int PlacedCount => Pallets.Sum(p => p.Result.PlacedCount);
    public int RequestedCount => PlacedCount + UnplacedTypeIndexes.Count;
    public double TotalWeightKg => Pallets.Sum(p => p.Result.TotalWeightKg);
    public long PlacedVolume => Pallets.Sum(p => p.Result.PlacedVolume);
    public int MandatoryUnplacedCount => UnplacedTypeIndexes.Count(i => i < Types.Count && Types[i].Mandatory);
}

/// <summary>Un tipo di pacco da caricare. Misure in millimetri.</summary>
public sealed record BoxType
{
    public string Code { get; init; } = "";
    public int Length { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public double WeightKg { get; init; }
    public int Quantity { get; init; } = 1;

    /// <summary>Se true il pacco può ruotare solo attorno all'asse verticale ("questo lato in alto").</summary>
    public bool KeepUpright { get; init; } = true;

    /// <summary>
    /// Strato obbligato: 0 = libero, 1 = appoggiato sul pallet, 2 = sopra pacchi del 1° strato, e così via.
    /// </summary>
    public int Layer { get; init; }

    /// <summary>Se true tutti i pezzi di questo tipo devono essere caricati: hanno la precedenza su ogni altro obiettivo.</summary>
    public bool Mandatory { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public long Volume => (long)Length * Width * Height;
}

public enum Objective
{
    /// <summary>Massimizza il numero di pacchi caricati.</summary>
    MaxCount,

    /// <summary>Massimizza il volume caricato.</summary>
    MaxVolume,
}

/// <summary>
/// Un pacco posizionato sul pallet. (X,Y,Z) è l'angolo minimo, (Dx,Dy,Dz) le dimensioni orientate,
/// Layer lo strato (1 = sul pallet).
/// </summary>
public sealed record Placement(int TypeIndex, BoxType Type, int Sequence, int X, int Y, int Z, int Dx, int Dy, int Dz, int Layer)
{
    public int Right => X + Dx;
    public int Back => Y + Dy;
    public int Top => Z + Dz;
}

public sealed record PackResult
{
    public required IReadOnlyList<Placement> Placements { get; init; }

    /// <summary>Indici dei tipi di pacco non caricati (uno per ogni pezzo).</summary>
    public required IReadOnlyList<int> UnplacedTypeIndexes { get; init; }

    public required PalletSpec Pallet { get; init; }

    /// <summary>Tipi di pacco a cui fanno riferimento gli indici (TypeIndex, UnplacedTypeIndexes).</summary>
    public IReadOnlyList<BoxType> Types { get; init; } = [];

    /// <summary>Numero di pezzi obbligatori rimasti fuori dal pallet.</summary>
    public int MandatoryUnplacedCount => UnplacedTypeIndexes.Count(i => i < Types.Count && Types[i].Mandatory);

    public int PlacedCount => Placements.Count;
    public int RequestedCount => Placements.Count + UnplacedTypeIndexes.Count;
    public long PlacedVolume => Placements.Sum(p => (long)p.Dx * p.Dy * p.Dz);
    public double TotalWeightKg => Placements.Sum(p => p.Type.WeightKg);
    public int LoadHeight => Placements.Count == 0 ? 0 : Placements.Max(p => p.Top);

    /// <summary>Volume occupato rispetto al volume massimo del pallet (L × W × altezza max).</summary>
    public double FillRatioMax => (double)PlacedVolume / ((long)Pallet.Length * Pallet.Width * Pallet.MaxLoadHeight);

    /// <summary>Volume occupato rispetto al volume fino all'altezza effettiva del carico.</summary>
    public double FillRatioUsed => LoadHeight == 0 ? 0 : (double)PlacedVolume / ((long)Pallet.Length * Pallet.Width * LoadHeight);

    /// <summary>Baricentro (x, y, z) in mm, pesato sul peso dei pacchi. Null se il carico è vuoto o senza peso.</summary>
    public (double X, double Y, double Z)? CenterOfGravity
    {
        get
        {
            double w = TotalWeightKg;
            if (w <= 0) return null;
            double x = 0, y = 0, z = 0;
            foreach (var p in Placements)
            {
                x += (p.X + p.Dx / 2.0) * p.Type.WeightKg;
                y += (p.Y + p.Dy / 2.0) * p.Type.WeightKg;
                z += (p.Z + p.Dz / 2.0) * p.Type.WeightKg;
            }
            return (x / w, y / w, z / w);
        }
    }
}
