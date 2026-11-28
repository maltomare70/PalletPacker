using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using Microsoft.Win32;
using PalletPacker.Core;

namespace PalletPacker.App;

public partial class MainWindow : Window
{
    private const double Scale = 0.1; // la scena 3D è in centimetri, il modello in millimetri
    private readonly MainViewModel _vm = new();
    private CancellationTokenSource? _cts;
    private readonly Dictionary<Visual3D, Placement> _boxVisuals = new();
    private Point _mouseDown;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        Title = Demo.Title;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.SelectedPlacement) or nameof(MainViewModel.HighlightTypeIndex))
                OnSelectionChanged();
            else if (e.PropertyName == nameof(MainViewModel.SelectedPallet) && IsLoaded)
            {
                BuildScene();
                Viewport.ZoomExtents(200);
            }
        };
        _vm.LoadProject(new ProjectData()); // all'avvio: progetto nuovo (come «Nuovo»)
        BuildScene();
    }

    // ---------- Calcolo ----------

    private async void Calculate_Click(object sender, RoutedEventArgs e)
    {
        BoxesGrid.CommitEdit(DataGridEditingUnit.Row, true);

        if (_vm.IsDemoOverLimit)
        {
            MessageBox.Show(this,
                $"Questa è una versione demo: puoi caricare al massimo {Demo.MaxBoxes} pacchi in totale.\n\n" +
                $"Pacchi inseriti: {_vm.TotalQuantity}. Riduci le quantità e riprova.",
                "Versione demo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Codice non assegnato: si genera un GUID, che resta nel campo (e quindi nel file salvato).
        if (_vm.AssignedShipmentCode is null) _vm.ShipmentCode = Guid.NewGuid().ToString();
        var shipmentId = _vm.AssignedShipmentCode!;

        var pallets = _vm.BuildPalletTypes();
        var types = _vm.Boxes.Select(b => b.ToModel()).ToList();
        var error = Validate(pallets, types);
        if (error is not null)
        {
            MessageBox.Show(this, error, "Dati non validi", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _cts = new CancellationTokenSource();
        _vm.IsBusy = true;
        _vm.Progress = 0;
        _vm.Status = "Calcolo in corso…";
        var options = new OptimizerOptions
        {
            Objective = _vm.Objective,
            TimeLimit = TimeSpan.FromSeconds(Math.Clamp(_vm.TimeLimitSeconds, 0, 600)),
        };
        var progress = new Progress<ShipmentProgress>(p =>
        {
            _vm.Progress = p.TotalCount == 0 ? 0 : (p.ShippedCount + p.Step.Fraction * p.Step.Best.PlacedCount) / p.TotalCount;
            _vm.Status = $"Pallet {p.PalletNumber} ({p.Pallet.Name}): {p.Step.Iterations:N0} tentativi · " +
                         $"migliore finora {p.Step.Best.PlacedCount} pacchi · già assegnati {p.ShippedCount}/{p.TotalCount}";
        });

        try
        {
            var token = _cts.Token;
            var shipment = await Task.Run(() => ShipmentOptimizer.Optimize(pallets, types, options, progress, token, shipmentId));
            _vm.Shipment = shipment;
            _vm.Progress = 1;
            _vm.Status = $"Spedizione {shipment.Id}: {shipment.Pallets.Count} pallet, " +
                         $"{shipment.PlacedCount}/{shipment.RequestedCount} pacchi spediti.";
            BuildScene();
            Viewport.ZoomExtents(300);
            if (shipment.UnplacedTypeIndexes.Count > 0)
            {
                var missing = shipment.UnplacedTypeIndexes.GroupBy(i => i)
                    .Select(g => $"• {shipment.Types[g.Key].Code}: {g.Count()}{(shipment.Types[g.Key].Mandatory ? " (obbligatorio)" : "")}");
                if (shipment.MandatoryUnplacedCount > 0)
                    _vm.Status = $"Attenzione: {shipment.MandatoryUnplacedCount} pacchi obbligatori non spediti.";
                MessageBox.Show(this,
                    (shipment.PalletLimitReached
                        ? "Questi pacchi non sono stati spediti: è stato raggiunto il numero massimo di pallet dei tipi disponibili:\n\n"
                        : "Questi pacchi non entrano in nessuno dei pallet disponibili:\n\n") + string.Join("\n", missing) +
                    (shipment.PalletLimitReached
                        ? "\n\nAumenta «Max n°» (0 = nessun limite) o attiva altri tipi di pallet."
                        : "\n\nControlla dimensioni, peso massimo, altezza massima e strato richiesto."),
                    "Pacchi non spediti", MessageBoxButton.OK,
                    shipment.MandatoryUnplacedCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            _vm.Status = "Errore durante il calcolo.";
            MessageBox.Show(this, ex.Message, "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _vm.IsBusy = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    private static string? Validate(List<PalletSpec> pallets, List<BoxType> types)
    {
        if (pallets.Count == 0) return "Seleziona almeno un tipo di pallet («Usa»).";
        foreach (var p in pallets)
        {
            if (p.Length <= 0 || p.Width <= 0 || p.MaxLoadHeight <= 0) return $"Le dimensioni del pallet «{p.Name}» devono essere maggiori di zero.";
            if (p.MaxWeightKg <= 0) return $"Il peso massimo del pallet «{p.Name}» deve essere maggiore di zero.";
            if (p.MaxCount < 0) return $"Il numero massimo di pallet «{p.Name}» non è valido (usa 0 per «nessun limite»).";
        }
        if (types.Count == 0 || types.Sum(t => t.Quantity) == 0) return "Inserisci almeno un pacco con quantità maggiore di zero.";
        var bad = types.FirstOrDefault(t => t.Quantity > 0 && (t.Length <= 0 || t.Width <= 0 || t.Height <= 0));
        if (bad is not null) return $"Il pacco «{bad.Code}» ha dimensioni non valide.";
        var neg = types.FirstOrDefault(t => t.Layer < 0);
        if (neg is not null) return $"Il pacco «{neg.Code}» ha uno strato non valido (usa 0 per «libero»).";
        if (types.Sum(t => t.Quantity) > 5000) return "Troppi pacchi (massimo 5000).";
        return null;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    // ---------- Tabella pacchi ----------

    private void AddBox_Click(object sender, RoutedEventArgs e)
    {
        var row = new BoxRow();
        _vm.AddBox(row);
        BoxesGrid.SelectedItem = row;
        BoxesGrid.ScrollIntoView(row);
    }

    private void RemoveBox_Click(object sender, RoutedEventArgs e)
    {
        BoxesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var row in BoxesGrid.SelectedItems.OfType<BoxRow>().ToList()) _vm.Boxes.Remove(row);
        _vm.RecolorBoxes();
        _vm.Shipment = null;
        BuildScene();
    }

    // ---------- File ----------

    private const string ProjectFilter = "Progetto pallet (*.pallet.json)|*.pallet.json|JSON (*.json)|*.json";

    private void New_Click(object sender, RoutedEventArgs e)
    {
        _vm.LoadProject(new ProjectData());
        BuildScene();
    }

    private void Sample_Click(object sender, RoutedEventArgs e)
    {
        _vm.LoadSample();
        BuildScene();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = ProjectFilter };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            _vm.LoadProject(ProjectFile.Load(dlg.FileName));
            _vm.Status = $"Aperto {dlg.FileName}";
            BuildScene();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Impossibile aprire il file", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        BoxesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var dlg = new SaveFileDialog { Filter = ProjectFilter, FileName = "carico.pallet.json" };
        if (dlg.ShowDialog(this) != true) return;
        ProjectFile.Save(dlg.FileName, _vm.ToProject());
        _vm.Status = $"Salvato {dlg.FileName}";
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Shipment is not { } shipment)
        {
            MessageBox.Show(this, "Esegui prima il calcolo.", "Esporta", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"spedizione-{SafeFileName(shipment.Id)}.csv" };
        if (dlg.ShowDialog(this) != true) return;
        ProjectFile.ExportCsv(dlg.FileName, shipment);
        _vm.Status = $"Piano esportato in {dlg.FileName}";
    }

    // ---------- Scena 3D ----------

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsLoaded) BuildScene((int)Math.Round(e.NewValue));
    }

    private void ZoomExtents_Click(object sender, RoutedEventArgs e) => Viewport.ZoomExtents(300);

    /// <summary>Il codice spedizione è libero: i caratteri non ammessi nei nomi file diventano "_".</summary>
    private static string SafeFileName(string text) =>
        string.Concat(text.Trim().Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private void NewShipmentCode_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_vm.ShipmentCode) &&
            MessageBox.Show(this, $"Sostituire il codice spedizione attuale?\n\n{_vm.ShipmentCode}", "Nuovo codice",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _vm.ShipmentCode = Guid.NewGuid().ToString();
    }

    private void CopyShipmentCode_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_vm.ShipmentCode)) return;
        Clipboard.SetText(_vm.ShipmentCode);
        _vm.Status = $"Codice spedizione copiato: {_vm.ShipmentCode}";
    }

    private void BuildScene(int? visible = null)
    {
        SceneRoot.Children.Clear();
        var pallet = _vm.Result?.Pallet ?? _vm.PreviewPallet;
        double L = pallet.Length * Scale, W = pallet.Width * Scale, H = pallet.MaxLoadHeight * Scale, deck = pallet.DeckHeight * Scale;

        // Pedana
        SceneRoot.Children.Add(new BoxVisual3D
        {
            Center = new Point3D(L / 2, W / 2, -deck / 2),
            Length = L, Width = W, Height = deck,
            Fill = new SolidColorBrush(Color.FromRgb(0xC8, 0x9B, 0x62)),
        });
        var palletEdges = new Point3DCollection();
        AddBoxEdges(palletEdges, 0, 0, -deck, L, W, 0);
        SceneRoot.Children.Add(Lines(palletEdges, Color.FromRgb(0x6B, 0x4A, 0x2B), 1));

        // Ingombro massimo consentito
        var limit = new Point3DCollection();
        AddBoxEdges(limit, 0, 0, 0, L, W, H);
        SceneRoot.Children.Add(Lines(limit, Color.FromArgb(0x90, 0x80, 0x80, 0x80), 1));

        _boxVisuals.Clear();
        var result = _vm.Result;
        if (result is null) return;

        int count = Math.Clamp(visible ?? _vm.VisibleCount, 0, result.PlacedCount);
        bool selection = _vm.IsSelectionActive;
        var edges = new Point3DCollection();
        var fadedEdges = new Point3DCollection();
        var selectedEdges = new Point3DCollection();
        var brushes = new Dictionary<(int, bool), Brush>();

        // Con una selezione attiva i pacchi evidenziati restano pieni e gli altri diventano trasparenti,
        // così si vede anche un pacco nascosto dentro la pila. In WPF i trasparenti vanno disegnati per ultimi.
        var visibleBoxes = result.Placements.Take(count).ToList();
        foreach (var p in visibleBoxes.Where(IsHighlighted).Concat(visibleBoxes.Where(p => !IsHighlighted(p))))
        {
            bool faded = selection && !IsHighlighted(p);
            if (!brushes.TryGetValue((p.TypeIndex, faded), out var brush))
            {
                var color = MainViewModel.Palette[p.TypeIndex % MainViewModel.Palette.Length];
                if (faded) color = Color.FromArgb(40, color.R, color.G, color.B);
                brushes[(p.TypeIndex, faded)] = brush = new SolidColorBrush(color);
            }
            double x = p.X * Scale, y = p.Y * Scale, z = p.Z * Scale, dx = p.Dx * Scale, dy = p.Dy * Scale, dz = p.Dz * Scale;
            var visual = new BoxVisual3D
            {
                Center = new Point3D(x + dx / 2, y + dy / 2, z + dz / 2),
                Length = dx, Width = dy, Height = dz,
                Fill = brush,
            };
            SceneRoot.Children.Add(visual);
            _boxVisuals[visual] = p;
            var target = ReferenceEquals(p, _vm.SelectedPlacement) ? selectedEdges : faded ? fadedEdges : edges;
            AddBoxEdges(target, x, y, z, x + dx, y + dy, z + dz);
        }
        SceneRoot.Children.Add(Lines(edges, Color.FromRgb(0x20, 0x20, 0x20), selection ? 2 : 1));
        SceneRoot.Children.Add(Lines(fadedEdges, Color.FromArgb(0x50, 0x40, 0x40, 0x40), 1));
        SceneRoot.Children.Add(Lines(selectedEdges, Color.FromRgb(0xFF, 0x00, 0xA0), 4));

        // Evidenzia l'ultimo pacco posato quando si scorre la sequenza (se non c'è una selezione)
        if (!selection && count > 0 && count < result.PlacedCount)
        {
            var last = result.Placements[count - 1];
            var hl = new Point3DCollection();
            AddBoxEdges(hl, last.X * Scale, last.Y * Scale, last.Z * Scale, last.Right * Scale, last.Back * Scale, last.Top * Scale);
            SceneRoot.Children.Add(Lines(hl, Colors.Red, 3));
        }
    }

    private bool IsHighlighted(Placement p) =>
        _vm.SelectedPlacement is { } s ? ReferenceEquals(s, p)
        : _vm.HighlightTypeIndex is not { } t || p.TypeIndex == t;

    // ---------- Selezione ----------

    private void Viewport_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _mouseDown = e.GetPosition(Viewport);

    private void Viewport_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Se il mouse si è spostato era una rotazione della vista, non un clic.
        if ((e.GetPosition(Viewport) - _mouseDown).Length > 4) return;
        var hit = HitBox(e.GetPosition(Viewport.Viewport));
        if (hit is null && !_vm.IsSelectionActive) return;
        if (hit is not null) BoxesGrid.UnselectAll();
        _vm.HighlightTypeIndex = null;
        _vm.SelectedPlacement = hit;
    }

    /// <summary>
    /// Primo pacco colpito sotto il mouse. Quando è evidenziato un tipo, i pacchi trasparenti vengono
    /// "attraversati" per scegliere uno di quelli evidenziati; con un singolo pacco selezionato si prende
    /// il primo colpito, così si può passare a un altro pacco con un clic.
    /// </summary>
    private Placement? HitBox(Point point)
    {
        Placement? first = null, firstSolid = null;
        bool preferSolid = _vm.SelectedPlacement is null && _vm.HighlightTypeIndex is not null;
        VisualTreeHelper.HitTest(Viewport.Viewport, null, r =>
        {
            if (r.VisualHit is Visual3D v && _boxVisuals.TryGetValue(v, out var p))
            {
                first ??= p;
                if (!preferSolid || IsHighlighted(p)) { firstSolid = p; return HitTestResultBehavior.Stop; }
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(point));
        return firstSolid ?? first;
    }

    private void OnSelectionChanged()
    {
        if (_vm.SelectedPlacement is { } p)
        {
            if (p.Sequence > _vm.VisibleCount) _vm.VisibleCount = _vm.MaxVisible; // mostra il pacco se era nascosto dallo slider
            // Dopo l'aggiornamento della selezione nella griglia, porta in vista la riga.
            Dispatcher.BeginInvoke(() => PlanGrid.ScrollIntoView(p), System.Windows.Threading.DispatcherPriority.Background);
        }
        BuildScene();
    }

    private void BoxesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm.Result is null) return;
        int index = BoxesGrid.SelectedItems.Count == 1 && BoxesGrid.SelectedItem is BoxRow row ? _vm.Boxes.IndexOf(row) : -1;
        if (index >= 0 && index < _vm.Result.Types.Count)
        {
            _vm.SelectedPlacement = null;
            _vm.HighlightTypeIndex = index;
        }
        else
        {
            // Nessuna riga, più righe o una riga aggiunta dopo il calcolo (non presente nel risultato).
            _vm.HighlightTypeIndex = null;
        }
    }

    private void ClearSelection()
    {
        BoxesGrid.UnselectAll();
        _vm.SelectedPlacement = null;
        _vm.HighlightTypeIndex = null;
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e) => ClearSelection();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm.IsSelectionActive && !BoxesGrid.IsKeyboardFocusWithin)
        {
            ClearSelection();
            e.Handled = true;
        }
    }

    private static LinesVisual3D Lines(Point3DCollection points, Color color, double thickness) =>
        new() { Points = points, Color = color, Thickness = thickness };

    private static void AddBoxEdges(Point3DCollection pts, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        Point3D[] c =
        [
            new(x0, y0, z0), new(x1, y0, z0), new(x1, y1, z0), new(x0, y1, z0),
            new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1),
        ];
        int[] e = [0, 1, 1, 2, 2, 3, 3, 0, 4, 5, 5, 6, 6, 7, 7, 4, 0, 4, 1, 5, 2, 6, 3, 7];
        foreach (int i in e) pts.Add(c[i]);
    }
}
