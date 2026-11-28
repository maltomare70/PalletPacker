using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using PalletPacker.Core;

namespace PalletPacker.App;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Riga modificabile della tabella pacchi (misure in cm, come le usa l'operatore).</summary>
public sealed class BoxRow : ObservableObject
{
    private string _code = "";
    private double _lengthCm = 40, _widthCm = 30, _heightCm = 30, _weightKg = 5;
    private int _quantity = 1;
    private bool _keepUpright = true;
    private int _layer;
    private bool _mandatory;
    private Color _color = Colors.SteelBlue;

    public string Code { get => _code; set => Set(ref _code, value); }
    public double LengthCm { get => _lengthCm; set => Set(ref _lengthCm, value); }
    public double WidthCm { get => _widthCm; set => Set(ref _widthCm, value); }
    public double HeightCm { get => _heightCm; set => Set(ref _heightCm, value); }
    public double WeightKg { get => _weightKg; set => Set(ref _weightKg, value); }
    public int Quantity { get => _quantity; set => Set(ref _quantity, value); }
    public bool KeepUpright { get => _keepUpright; set => Set(ref _keepUpright, value); }

    /// <summary>Strato obbligato: 0 = libero.</summary>
    public int Layer { get => _layer; set => Set(ref _layer, value); }

    /// <summary>Tutti i pezzi devono essere caricati.</summary>
    public bool Mandatory { get => _mandatory; set => Set(ref _mandatory, value); }

    public Color Color
    {
        get => _color;
        set { if (Set(ref _color, value)) OnPropertyChanged(nameof(Brush)); }
    }

    public SolidColorBrush Brush => new(Color);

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
public sealed class PalletRow : ObservableObject
{
    private bool _enabled = true;
    private string _name = "";
    private double _lengthCm, _widthCm, _maxHeightCm = 165, _maxWeightKg = 1000;
    private int _maxCount;

    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public string Name { get => _name; set => Set(ref _name, value); }
    public double LengthCm { get => _lengthCm; set => Set(ref _lengthCm, value); }
    public double WidthCm { get => _widthCm; set => Set(ref _widthCm, value); }
    public double MaxHeightCm { get => _maxHeightCm; set => Set(ref _maxHeightCm, value); }
    public double MaxWeightKg { get => _maxWeightKg; set => Set(ref _maxWeightKg, value); }

    /// <summary>Numero massimo di pallet di questo tipo: 0 = nessun limite.</summary>
    public int MaxCount { get => _maxCount; set => Set(ref _maxCount, value); }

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

/// <summary>Voce dell'elenco dei pallet della spedizione.</summary>
public sealed record PalletItem(ShipmentPallet Pallet, int Total)
{
    public string Label
    {
        get
        {
            var r = Pallet.Result;
            return $"Pallet {Pallet.Number} di {Total}  ·  {Pallet.Pallet.DisplayName}  ·  {r.PlacedCount} pacchi  ·  " +
                   $"{r.TotalWeightKg:N1} kg  ·  h {r.LoadHeight / 10.0:N1} cm  ·  riemp. {r.FillRatioUsed:P0}";
        }
    }
}

public sealed class MainViewModel : ObservableObject
{
    public static readonly Color[] Palette =
    [
        Color.FromRgb(0x4E, 0x79, 0xA7), Color.FromRgb(0xF2, 0x8E, 0x2B), Color.FromRgb(0x59, 0xA1, 0x4F),
        Color.FromRgb(0xE1, 0x57, 0x59), Color.FromRgb(0x76, 0xB7, 0xB2), Color.FromRgb(0xED, 0xC9, 0x48),
        Color.FromRgb(0xB0, 0x7A, 0xA1), Color.FromRgb(0xFF, 0x9D, 0xA7), Color.FromRgb(0x9C, 0x75, 0x5F),
        Color.FromRgb(0xBA, 0xB0, 0xAC), Color.FromRgb(0x2F, 0x4B, 0x7C), Color.FromRgb(0x8C, 0xD1, 0x7D),
    ];

    private double _minSupportPercent = 75;
    private Objective _objective = Objective.MaxCount;
    private int _timeLimitSeconds = 3;
    private bool _isBusy;
    private double _progress;
    private string _status = "Pronto.";
    private PackResult? _result;
    private Shipment? _shipment;
    private PalletItem? _selectedPallet;
    private string _shipmentCode = "";
    private int _visibleCount;
    private Placement? _selectedPlacement;
    private int? _highlightTypeIndex;

    public ObservableCollection<BoxRow> Boxes { get; } = [];

    /// <summary>Tipi di pallet utilizzabili nella spedizione.</summary>
    public ObservableCollection<PalletRow> PalletTypes { get; } = [];

    public MainViewModel()
    {
        foreach (var o in PalletCatalog.Standard()) PalletTypes.Add(PalletRow.FromModel(o));
        Boxes.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null) foreach (BoxRow r in e.NewItems) r.PropertyChanged += Row_PropertyChanged;
            if (e.OldItems is not null) foreach (BoxRow r in e.OldItems) r.PropertyChanged -= Row_PropertyChanged;
            RaiseTotals();
        };
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BoxRow.Quantity)) RaiseTotals();
    }

    private void RaiseTotals()
    {
        OnPropertyChanged(nameof(TotalQuantity));
        OnPropertyChanged(nameof(DemoBanner));
        OnPropertyChanged(nameof(IsDemoOverLimit));
    }

    /// <summary>Numero totale di pacchi inseriti (somma delle quantità).</summary>
    public int TotalQuantity => Boxes.Sum(b => Math.Max(0, b.Quantity));

    // ---- Versione demo (temporanea, vedi Demo.cs) ----
    public bool IsDemo => Demo.IsActive;
    public bool IsDemoOverLimit => Demo.IsActive && TotalQuantity > Demo.MaxBoxes;
    public string DemoBanner =>
        $"VERSIONE DEMO: massimo {Demo.MaxBoxes} pacchi in totale · inseriti: {TotalQuantity}" +
        (IsDemoOverLimit ? $"  →  riduci le quantità di {TotalQuantity - Demo.MaxBoxes}" : "");

    public double MinSupportPercent { get => _minSupportPercent; set => Set(ref _minSupportPercent, value); }
    public Objective Objective { get => _objective; set => Set(ref _objective, value); }
    public int TimeLimitSeconds { get => _timeLimitSeconds; set => Set(ref _timeLimitSeconds, value); }

    public IReadOnlyList<KeyValuePair<Objective, string>> Objectives { get; } =
    [
        new(Objective.MaxCount, "Massimo numero di pacchi"),
        new(Objective.MaxVolume, "Massimo volume caricato"),
    ];

    public bool IsBusy
    {
        get => _isBusy;
        set { if (Set(ref _isBusy, value)) OnPropertyChanged(nameof(IsIdle)); }
    }

    public bool IsIdle => !IsBusy;
    public double Progress { get => _progress; set => Set(ref _progress, value); }
    public string Status { get => _status; set => Set(ref _status, value); }

    /// <summary>Spedizione calcolata: tutti i pallet sotto un unico codice.</summary>
    public Shipment? Shipment
    {
        get => _shipment;
        set
        {
            if (!Set(ref _shipment, value)) return;
            PalletItems = value is null ? [] : value.Pallets.Select(p => new PalletItem(p, value.Pallets.Count)).ToList();
            OnPropertyChanged(nameof(PalletItems));
            OnPropertyChanged(nameof(HasShipment));
            OnPropertyChanged(nameof(ShipmentSummary));
            SelectedPallet = PalletItems.FirstOrDefault();
            if (SelectedPallet is null) Result = null;
        }
    }

    public IReadOnlyList<PalletItem> PalletItems { get; private set; } = [];

    /// <summary>Pallet della spedizione mostrato nel 3D e nel piano di carico.</summary>
    public PalletItem? SelectedPallet
    {
        get => _selectedPallet;
        set
        {
            if (!Set(ref _selectedPallet, value)) return;
            Result = value?.Pallet.Result;
            OnPropertyChanged(nameof(PalletCaption));
        }
    }

    public bool HasShipment => Shipment is not null;

    /// <summary>
    /// Codice spedizione come scritto dall'operatore o letto dal file: testo libero, senza controlli.
    /// Vuoto = al calcolo viene generato un GUID.
    /// Se si cambia dopo il calcolo, la spedizione calcolata prende il nuovo codice (vale anche per l'export).
    /// </summary>
    public string ShipmentCode
    {
        get => _shipmentCode;
        set
        {
            if (!Set(ref _shipmentCode, value ?? "")) return;
            if (AssignedShipmentCode is { } code && _shipment is { } s && s.Id != code)
            {
                _shipment = s with { Id = code };
                OnPropertyChanged(nameof(ShipmentSummary));
            }
        }
    }

    /// <summary>Codice assegnato, oppure null se il campo è vuoto.</summary>
    public string? AssignedShipmentCode => string.IsNullOrWhiteSpace(ShipmentCode) ? null : ShipmentCode;

    public string? PalletCaption => SelectedPallet is { } p
        ? $"Pallet {p.Pallet.Number} di {p.Total} · {p.Pallet.Pallet.DisplayName}"
        : null;

    public string ShipmentSummary
    {
        get
        {
            var s = Shipment;
            if (s is null) return "Nessun calcolo eseguito.";
            var lines = new List<string>
            {
                $"Codice: {s.Id}",
                $"Pallet: {s.Pallets.Count}" + (s.Pallets.Count == 0 ? "" : "  (" + string.Join(", ",
                    s.Pallets.GroupBy(p => p.Pallet.Name).Select(g =>
                        $"{g.Count()} × {g.Key}" + (g.First().Pallet.MaxCount > 0 ? $" su max {g.First().Pallet.MaxCount}" : ""))) + ")"),
                $"Pacchi spediti: {s.PlacedCount} / {s.RequestedCount}",
                $"Peso totale: {s.TotalWeightKg:N1} kg",
                $"Volume pacchi: {s.PlacedVolume / 1e9:N3} m³",
            };
            if (s.MandatoryUnplacedCount > 0)
                lines.Add($"⚠ ATTENZIONE: {s.MandatoryUnplacedCount} pacchi OBBLIGATORI non spediti!");
            if (s.UnplacedTypeIndexes.Count > 0)
            {
                lines.Add(s.PalletLimitReached
                    ? "Non spediti (raggiunto il numero massimo di pallet):"
                    : "Non entrano in nessun pallet:");
                foreach (var g in s.UnplacedTypeIndexes.GroupBy(i => i).OrderBy(g => g.Key))
                {
                    var t = s.Types.ElementAtOrDefault(g.Key);
                    lines.Add($"   • {t?.Code ?? "#" + g.Key}: {g.Count()}{(t?.Mandatory == true ? "  (obbligatorio)" : "")}");
                }
            }
            return string.Join(Environment.NewLine, lines);
        }
    }

    public PackResult? Result
    {
        get => _result;
        set
        {
            if (!Set(ref _result, value)) return;
            SelectedPlacement = null;
            HighlightTypeIndex = null;
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(MaxVisible));
            VisibleCount = value?.PlacedCount ?? 0;
        }
    }

    public int MaxVisible => Result?.PlacedCount ?? 0;

    /// <summary>Pacco selezionato (clic nella vista 3D o nel piano di carico).</summary>
    public Placement? SelectedPlacement
    {
        get => _selectedPlacement;
        set { if (Set(ref _selectedPlacement, value)) RaiseSelectionInfo(); }
    }

    /// <summary>Tipo di pacco di cui evidenziare tutti i pezzi (selezione nella tabella pacchi).</summary>
    public int? HighlightTypeIndex
    {
        get => _highlightTypeIndex;
        set { if (Set(ref _highlightTypeIndex, value)) RaiseSelectionInfo(); }
    }

    public bool IsSelectionActive => SelectedPlacement is not null || HighlightTypeIndex is not null;

    public string? SelectionInfo
    {
        get
        {
            if (SelectedPlacement is { } p)
                return $"Pacco n° {p.Sequence} della sequenza  ·  {p.Type.Code}{(p.Type.Mandatory ? "  (obbligatorio)" : "")}\n" +
                       $"Strato: {p.Layer}\n" +
                       $"Posizione: X {p.X / 10.0:0.#} · Y {p.Y / 10.0:0.#} · Z {p.Z / 10.0:0.#} cm\n" +
                       $"Ingombro: {p.Dx / 10.0:0.#} × {p.Dy / 10.0:0.#} × {p.Dz / 10.0:0.#} cm" +
                       $"{(p.Dz != p.Type.Height ? "  (coricato)" : "")}\n" +
                       $"Peso: {p.Type.WeightKg:0.##} kg";
            if (HighlightTypeIndex is { } t && Result is { } r && t < r.Types.Count)
            {
                int placed = r.Placements.Count(x => x.TypeIndex == t);
                var s = Shipment;
                int inShipment = s?.Pallets.Sum(p => p.Result.Placements.Count(x => x.TypeIndex == t)) ?? placed;
                int missing = s?.UnplacedTypeIndexes.Count(x => x == t) ?? r.UnplacedTypeIndexes.Count(x => x == t);
                return $"Tipo «{r.Types[t].Code}»: {placed} pacchi su questo pallet (evidenziati)" +
                       (s is { Pallets.Count: > 1 } ? $", {inShipment} in tutta la spedizione" : "") +
                       (missing > 0 ? $", {missing} non spediti" : "");
            }
            return null;
        }
    }

    private void RaiseSelectionInfo()
    {
        OnPropertyChanged(nameof(SelectionInfo));
        OnPropertyChanged(nameof(IsSelectionActive));
    }

    public int VisibleCount
    {
        get => _visibleCount;
        set { if (Set(ref _visibleCount, value)) OnPropertyChanged(nameof(VisibleLabel)); }
    }

    public string VisibleLabel => $"Sequenza di carico: {VisibleCount} / {MaxVisible}";

    public string Summary
    {
        get
        {
            var r = Result;
            if (r is null) return "Nessun pallet selezionato.";
            var lines = new List<string>
            {
                $"Tipo: {r.Pallet.DisplayName}",
                $"Pacchi caricati: {r.PlacedCount}",
                $"Peso: {r.TotalWeightKg:N1} kg (max {r.Pallet.MaxWeightKg:N0})",
                $"Altezza carico: {r.LoadHeight / 10.0:N1} cm (+ pedana {r.Pallet.DeckHeight / 10.0:N1} cm)",
                $"Strati: {(r.Placements.Count == 0 ? 0 : r.Placements.Max(p => p.Layer))}",
                $"Riempimento (fino all'altezza del carico): {r.FillRatioUsed:P1}",
                $"Riempimento (rispetto all'altezza max): {r.FillRatioMax:P1}",
            };
            if (r.CenterOfGravity is { } cg)
            {
                double ox = (cg.X - r.Pallet.Length / 2.0) / 10, oy = (cg.Y - r.Pallet.Width / 2.0) / 10;
                lines.Add($"Baricentro: scostamento {ox:+0.0;-0.0;0} / {oy:+0.0;-0.0;0} cm dal centro, a {cg.Z / 10:N1} cm di altezza");
            }
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>Tipi di pallet attivi, da usare nel calcolo (gli stessi dati che finiscono nel file).</summary>
    public List<PalletSpec> BuildPalletTypes() => ToProject().EnabledPallets();

    /// <summary>Pallet da mostrare nel 3D prima del calcolo: il più grande tra quelli attivi.</summary>
    public PalletSpec PreviewPallet =>
        BuildPalletTypes().Where(p => p.Length > 0 && p.Width > 0).OrderByDescending(p => p.Area).FirstOrDefault() ?? new PalletSpec();

    public ProjectData ToProject() => new()
    {
        ShipmentId = AssignedShipmentCode,
        Objective = Objective,
        TimeLimitSeconds = TimeLimitSeconds,
        MinSupportPercent = MinSupportPercent,
        PalletTypes = PalletTypes.Select(p => p.ToModel()).ToList(),
        Boxes = Boxes.Select(b => b.ToModel()).ToList(),
    };

    public void LoadProject(ProjectData p)
    {
        PalletTypes.Clear();
        foreach (var o in p.PalletTypes) PalletTypes.Add(PalletRow.FromModel(o));
        MinSupportPercent = p.MinSupportPercent;
        ShipmentCode = p.ShipmentId ?? "";
        Objective = p.Objective;
        TimeLimitSeconds = p.TimeLimitSeconds;
        Boxes.Clear();
        foreach (var b in p.Boxes) AddBox(BoxRow.FromModel(b));
        Shipment = null;
    }

    public void AddBox(BoxRow row)
    {
        row.Color = Palette[Boxes.Count % Palette.Length];
        if (string.IsNullOrWhiteSpace(row.Code)) row.Code = $"P{Boxes.Count + 1}";
        Boxes.Add(row);
    }

    public void RecolorBoxes()
    {
        for (int i = 0; i < Boxes.Count; i++) Boxes[i].Color = Palette[i % Palette.Length];
    }

    public void LoadSample()
    {
        if (Demo.IsActive)
        {
            // Esempio ridotto che rientra nel limite della demo.
            LoadProject(new ProjectData
            {
                Boxes =
                [
                    new() { Code = "Grande", Length = 800, Width = 600, Height = 500, WeightKg = 22, Quantity = 1, Layer = 1 },
                    new() { Code = "Medio", Length = 600, Width = 400, Height = 400, WeightKg = 12, Quantity = 3, Mandatory = true },
                    new() { Code = "Piatto", Length = 500, Width = 500, Height = 250, WeightKg = 8, Quantity = 2, KeepUpright = false },
                    new() { Code = "Piccolo", Length = 400, Width = 300, Height = 300, WeightKg = 6, Quantity = 2 },
                    new() { Code = "Mini", Length = 300, Width = 200, Height = 200, WeightKg = 3, Quantity = 2, KeepUpright = false },
                ],
            });
            return;
        }
        LoadProject(new ProjectData
        {
            Boxes =
            [
                new() { Code = "Grande", Length = 800, Width = 600, Height = 500, WeightKg = 22, Quantity = 4, Layer = 1 },
                new() { Code = "Medio", Length = 600, Width = 400, Height = 400, WeightKg = 12, Quantity = 10, Mandatory = true },
                new() { Code = "Piatto", Length = 500, Width = 500, Height = 250, WeightKg = 8, Quantity = 8, KeepUpright = false },
                new() { Code = "Piccolo", Length = 400, Width = 300, Height = 300, WeightKg = 6, Quantity = 20 },
                new() { Code = "Mini", Length = 300, Width = 200, Height = 200, WeightKg = 3, Quantity = 30, KeepUpright = false },
            ],
        });
    }
}

/// <summary>Converte millimetri (int) in centimetri per la visualizzazione.</summary>
public sealed class MmToCmConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        value is int mm ? (mm / 10.0).ToString("0.#", culture) : value;

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}
