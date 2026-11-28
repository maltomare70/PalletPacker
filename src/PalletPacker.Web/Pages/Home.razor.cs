using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using PalletPacker.Core;

namespace PalletPacker.Web.Pages;

public partial class Home
{
    private const string NewLine = "\n";

    // ---- Dati del progetto (come nella finestra principale dell'app desktop) ----
    private List<BoxRow> Boxes { get; } = [];
    private List<PalletRow> PalletTypes { get; } = [];
    private double MinSupportPercent { get; set; } = 75;
    private Objective Objective { get; set; } = Objective.MaxCount;
    private int TimeLimitSeconds { get; set; } = 3;

    /// <summary>
    /// Codice spedizione come scritto dall'operatore o letto dal file: testo libero, senza controlli.
    /// Vuoto = al calcolo viene generato un GUID.
    /// </summary>
    private string ShipmentCode { get; set; } = "";

    private string? AssignedShipmentCode => string.IsNullOrWhiteSpace(ShipmentCode) ? null : ShipmentCode;

    // ---- Stato del calcolo e del risultato ----
    private bool IsBusy { get; set; }
    private double ProgressValue { get; set; }
    private string Status { get; set; } = "Pronto.";
    private CancellationTokenSource? _cts;

    private Shipment? Shipment { get; set; }
    private ShipmentPallet? SelectedPallet { get; set; }
    private PackResult? Result => SelectedPallet?.Result;
    private int VisibleCount { get; set; }
    private int MaxVisible => Result?.PlacedCount ?? 0;
    private Placement? SelectedPlacement { get; set; }
    private int? HighlightTypeIndex { get; set; }
    private bool IsSelectionActive => SelectedPlacement is not null || HighlightTypeIndex is not null;

    private int TotalQuantity => Boxes.Sum(b => Math.Max(0, b.Quantity));
    private bool IsDemoOverLimit => Demo.IsActive && TotalQuantity > Demo.MaxBoxes;

    // ---- Finestra di messaggio ----
    private sealed record DialogInfo(string Title, string Text, string Kind = "info", Action? OnConfirm = null);
    private DialogInfo? Dialog { get; set; }

    private void ShowMessage(string title, string text, string kind = "info") => Dialog = new(title, text, kind);
    private void CloseDialog() => Dialog = null;

    private void ConfirmDialog()
    {
        var action = Dialog?.OnConfirm;
        Dialog = null;
        action?.Invoke();
    }

    // ---- Vista 3D ----
    private ElementReference viewportElement;
    private IJSObjectReference? _scene;
    private DotNetObjectReference<Home>? _self;
    private bool _sceneDirty = true;
    private bool _zoomPending = true;
    private string? _scrollToRow;

    protected override void OnInitialized()
    {
        LoadProject(new ProjectData()); // all'avvio: progetto nuovo (come «Nuovo»)
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try
            {
                _scene = await JS.InvokeAsync<IJSObjectReference>("import", "./js/scene.js");
                _self = DotNetObjectReference.Create(this);
                await _scene.InvokeVoidAsync("init", viewportElement, _self);
            }
            catch (JSException ex)
            {
                // Di solito: three.js non raggiungibile (rete) o WebGL non disponibile.
                Status = "Vista 3D non disponibile: " + ex.Message;
                _scene = null;
                StateHasChanged();
                return;
            }
        }
        if (_scene is null) return;

        if (_sceneDirty || Result is null) // senza risultato si vede solo il pallet: segue subito le modifiche alla tabella
        {
            _sceneDirty = false;
            await _scene.InvokeVoidAsync("render", BuildSceneData());
        }
        if (_zoomPending)
        {
            _zoomPending = false;
            await _scene.InvokeVoidAsync("zoomExtents", false);
        }
        if (_scrollToRow is { } row)
        {
            _scrollToRow = null;
            await _scene.InvokeVoidAsync("scrollRowIntoView", row);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        if (_scene is not null)
        {
            try
            {
                await _scene.InvokeVoidAsync("dispose");
                await _scene.DisposeAsync();
            }
            catch (JSDisconnectedException) { }
        }
        _self?.Dispose();
    }

    // ---------- Progetto ----------

    private void LoadProject(ProjectData p)
    {
        PalletTypes.Clear();
        PalletTypes.AddRange(p.PalletTypes.Select(PalletRow.FromModel));
        MinSupportPercent = p.MinSupportPercent;
        ShipmentCode = p.ShipmentId ?? "";
        Objective = p.Objective;
        TimeLimitSeconds = p.TimeLimitSeconds;
        Boxes.Clear();
        foreach (var b in p.Boxes) AddBox(BoxRow.FromModel(b));
        SetShipment(null);
        _zoomPending = true;
    }

    private ProjectData ToProject() => new()
    {
        ShipmentId = AssignedShipmentCode,
        Objective = Objective,
        TimeLimitSeconds = TimeLimitSeconds,
        MinSupportPercent = MinSupportPercent,
        PalletTypes = PalletTypes.Select(p => p.ToModel()).ToList(),
        Boxes = Boxes.Select(b => b.ToModel()).ToList(),
    };

    private void NewProject() => LoadProject(new ProjectData());

    private void LoadSample()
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
    }

    private async Task OpenFile(InputFileChangeEventArgs e)
    {
        try
        {
            await using var stream = e.File.OpenReadStream(maxAllowedSize: 20 * 1024 * 1024);
            using var reader = new StreamReader(stream);
            LoadProject(ProjectFile.Deserialize(await reader.ReadToEndAsync()));
            Status = $"Aperto {e.File.Name}";
        }
        catch (Exception ex)
        {
            ShowMessage("Impossibile aprire il file", ex.Message, "error");
        }
    }

    private async Task SaveFile()
    {
        await Download("carico.pallet.json", ProjectFile.Serialize(ToProject()), "application/json");
        Status = "Progetto salvato (carico.pallet.json).";
    }

    private async Task ExportCsv()
    {
        if (Shipment is not { } shipment)
        {
            ShowMessage("Esporta", "Esegui prima il calcolo.");
            return;
        }
        var name = $"spedizione-{SafeFileName(shipment.Id)}.csv";
        // BOM UTF-8 in testa: Excel riconosce le lettere accentate.
        await Download(name, "﻿" + ProjectFile.BuildCsv(shipment), "text/csv;charset=utf-8");
        Status = $"Piano esportato in {name}";
    }

    private async Task Download(string fileName, string text, string mime)
    {
        if (_scene is not null) await _scene.InvokeVoidAsync("download", fileName, text, mime);
        else ShowMessage("Errore", "Il browser non ha caricato i componenti necessari per scaricare il file.", "error");
    }

    /// <summary>Il codice spedizione è libero: i caratteri non ammessi nei nomi file (Windows) diventano "_".</summary>
    private static string SafeFileName(string text) =>
        string.Concat(text.Trim().Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '_' : c));

    // ---------- Spedizione ----------

    private void NewShipmentCode()
    {
        if (string.IsNullOrWhiteSpace(ShipmentCode))
        {
            ShipmentCode = Guid.NewGuid().ToString();
            OnShipmentCodeChanged();
            return;
        }
        Dialog = new("Nuovo codice", $"Sostituire il codice spedizione attuale?{NewLine}{NewLine}{ShipmentCode}", "question", () =>
        {
            ShipmentCode = Guid.NewGuid().ToString();
            OnShipmentCodeChanged();
        });
    }

    private async Task CopyShipmentCode()
    {
        if (string.IsNullOrWhiteSpace(ShipmentCode) || _scene is null) return;
        try
        {
            await _scene.InvokeVoidAsync("copyText", ShipmentCode);
            Status = $"Codice spedizione copiato: {ShipmentCode}";
        }
        catch (JSException)
        {
            Status = "Il browser non permette di copiare: seleziona il codice e copialo a mano.";
        }
    }

    /// <summary>Se si cambia il codice dopo il calcolo, la spedizione calcolata prende il nuovo codice (vale anche per l'export).</summary>
    private void OnShipmentCodeChanged()
    {
        if (AssignedShipmentCode is { } code && Shipment is { } s && s.Id != code) Shipment = s with { Id = code };
    }

    private void SetShipment(Shipment? shipment)
    {
        Shipment = shipment;
        SelectPallet(shipment?.Pallets.FirstOrDefault()?.Number ?? 0);
    }

    private void SelectPallet(int number)
    {
        var pallet = Shipment?.Pallets.FirstOrDefault(p => p.Number == number);
        if (pallet is not null && ReferenceEquals(pallet, SelectedPallet)) return;
        SelectedPallet = pallet;
        SelectedPlacement = null;
        HighlightTypeIndex = null;
        foreach (var b in Boxes) b.Selected = false;
        VisibleCount = MaxVisible;
        _sceneDirty = true;
        _zoomPending = true;
    }

    // ---------- Calcolo ----------

    private async Task Calculate()
    {
        if (IsDemoOverLimit)
        {
            ShowMessage("Versione demo",
                $"Questa è una versione demo: puoi caricare al massimo {Demo.MaxBoxes} pacchi in totale.{NewLine}{NewLine}" +
                $"Pacchi inseriti: {TotalQuantity}. Riduci le quantità e riprova.");
            return;
        }

        // Codice non assegnato: si genera un GUID, che resta nel campo (e quindi nel file salvato).
        if (AssignedShipmentCode is null) ShipmentCode = Guid.NewGuid().ToString();
        var shipmentId = AssignedShipmentCode!;

        var project = ToProject();
        var pallets = project.EnabledPallets();
        var types = project.Boxes;
        var error = Validate(pallets, types);
        if (error is not null)
        {
            ShowMessage("Dati non validi", error, "warning");
            return;
        }

        _cts = new CancellationTokenSource();
        IsBusy = true;
        ProgressValue = 0;
        Status = "Calcolo in corso…";
        var options = new OptimizerOptions
        {
            Objective = Objective,
            TimeLimit = TimeSpan.FromSeconds(Math.Clamp(TimeLimitSeconds, 0, 600)),
        };
        var progress = new InlineProgress<ShipmentProgress>(p =>
        {
            ProgressValue = p.TotalCount == 0 ? 0 : (p.ShippedCount + p.Step.Fraction * p.Step.Best.PlacedCount) / p.TotalCount;
            Status = $"Pallet {p.PalletNumber} ({p.Pallet.Name}): {p.Step.Iterations:N0} tentativi · " +
                     $"migliore finora {p.Step.Best.PlacedCount} pacchi · già assegnati {p.ShippedCount}/{p.TotalCount}";
        });

        // Nel browser c'è un solo thread: il calcolo cede il controllo ogni ~50 ms, così la pagina
        // si aggiorna e «Interrompi» funziona. La pagina si ridisegna al massimo ogni 150 ms.
        var clock = Stopwatch.StartNew();
        long lastRender = 0;
        async Task Pause()
        {
            if (clock.ElapsedMilliseconds - lastRender >= 150)
            {
                lastRender = clock.ElapsedMilliseconds;
                StateHasChanged();
            }
            await Task.Delay(1);
        }

        try
        {
            StateHasChanged();
            await Task.Delay(1); // mostra subito lo stato "in corso"
            var shipment = await ShipmentOptimizer.OptimizeAsync(pallets, types, options, Pause, progress, _cts.Token, shipmentId);
            SetShipment(shipment);
            ProgressValue = 1;
            Status = $"Spedizione {shipment.Id}: {shipment.Pallets.Count} pallet, " +
                     $"{shipment.PlacedCount}/{shipment.RequestedCount} pacchi spediti.";
            if (shipment.UnplacedTypeIndexes.Count > 0)
            {
                var missing = shipment.UnplacedTypeIndexes.GroupBy(i => i)
                    .Select(g => $"• {shipment.Types[g.Key].Code}: {g.Count()}{(shipment.Types[g.Key].Mandatory ? " (obbligatorio)" : "")}");
                if (shipment.MandatoryUnplacedCount > 0)
                    Status = $"Attenzione: {shipment.MandatoryUnplacedCount} pacchi obbligatori non spediti.";
                ShowMessage("Pacchi non spediti",
                    (shipment.PalletLimitReached
                        ? $"Questi pacchi non sono stati spediti: è stato raggiunto il numero massimo di pallet dei tipi disponibili:{NewLine}{NewLine}"
                        : $"Questi pacchi non entrano in nessuno dei pallet disponibili:{NewLine}{NewLine}") + string.Join(NewLine, missing) +
                    (shipment.PalletLimitReached
                        ? $"{NewLine}{NewLine}Aumenta «Max n°» (0 = nessun limite) o attiva altri tipi di pallet."
                        : $"{NewLine}{NewLine}Controlla dimensioni, peso massimo, altezza massima e strato richiesto."),
                    shipment.MandatoryUnplacedCount > 0 ? "warning" : "info");
            }
        }
        catch (Exception ex)
        {
            Status = "Errore durante il calcolo.";
            ShowMessage("Errore", ex.Message, "error");
        }
        finally
        {
            IsBusy = false;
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

    private void Cancel() => _cts?.Cancel();

    // ---------- Tabella pacchi ----------

    private void AddBox() => AddBox(new BoxRow());

    private void AddBox(BoxRow row)
    {
        if (string.IsNullOrWhiteSpace(row.Code)) row.Code = $"P{Boxes.Count + 1}";
        Boxes.Add(row);
    }

    private void RemoveSelectedBoxes()
    {
        Boxes.RemoveAll(b => b.Selected);
        SetShipment(null);
    }

    /// <summary>Una sola riga spuntata: si evidenziano nel 3D tutti i pezzi caricati di quel tipo.</summary>
    private void OnBoxSelectionChanged()
    {
        if (Result is null) return;
        var selected = Boxes.Select((b, i) => (b, i)).Where(x => x.b.Selected).ToList();
        if (selected.Count == 1 && selected[0].i < Result.Types.Count)
        {
            SelectedPlacement = null;
            HighlightTypeIndex = selected[0].i;
        }
        else
        {
            // Nessuna riga, più righe o una riga aggiunta dopo il calcolo (non presente nel risultato).
            HighlightTypeIndex = null;
        }
        _sceneDirty = true;
    }

    // ---------- Selezione nel 3D ----------

    private void SelectPlacement(Placement? p)
    {
        if (p is not null)
        {
            foreach (var b in Boxes) b.Selected = false;
            if (p.Sequence > VisibleCount) VisibleCount = MaxVisible; // mostra il pacco se era nascosto dallo slider
            _scrollToRow = $"plan-{p.Sequence}";
        }
        HighlightTypeIndex = null;
        SelectedPlacement = p;
        _sceneDirty = true;
    }

    private void ClearSelection()
    {
        foreach (var b in Boxes) b.Selected = false;
        SelectedPlacement = null;
        HighlightTypeIndex = null;
        _sceneDirty = true;
    }

    /// <summary>
    /// Clic nel 3D. <paramref name="ids"/> sono gli indici dei pacchi colpiti, dal più vicino.
    /// Quando è evidenziato un tipo, i pacchi trasparenti vengono "attraversati" per scegliere uno di quelli
    /// evidenziati; con un singolo pacco selezionato si prende il primo colpito, così si passa a un altro pacco con un clic.
    /// </summary>
    [JSInvokable]
    public void OnBoxClicked(int[] ids)
    {
        if (Result is not { } r) return;
        var hits = ids.Where(i => i >= 0 && i < r.Placements.Count).Select(i => r.Placements[i]).ToList();
        bool preferSolid = SelectedPlacement is null && HighlightTypeIndex is not null;
        var hit = (preferSolid ? hits.FirstOrDefault(IsHighlighted) : null) ?? hits.FirstOrDefault();
        if (hit is null && !IsSelectionActive) return;
        SelectPlacement(hit);
        StateHasChanged();
    }

    [JSInvokable]
    public void OnEscape()
    {
        if (!IsSelectionActive || Dialog is not null) return;
        ClearSelection();
        StateHasChanged();
    }

    private bool IsHighlighted(Placement p) =>
        SelectedPlacement is { } s ? ReferenceEquals(s, p)
        : HighlightTypeIndex is not { } t || p.TypeIndex == t;

    private void OnSliderInput(ChangeEventArgs e)
    {
        if (int.TryParse(e.Value?.ToString(), out var v)) VisibleCount = Math.Clamp(v, 0, MaxVisible);
        _sceneDirty = true;
    }

    private async Task ZoomExtents(bool keepDirection)
    {
        if (_scene is not null) await _scene.InvokeVoidAsync("zoomExtents", keepDirection);
    }

    /// <summary>Pallet da mostrare nel 3D prima del calcolo: il più grande tra quelli attivi.</summary>
    private PalletSpec PreviewPallet =>
        ToProject().EnabledPallets().Where(p => p.Length > 0 && p.Width > 0).OrderByDescending(p => p.Area).FirstOrDefault() ?? new PalletSpec();

    private object BuildSceneData()
    {
        var pallet = Result?.Pallet ?? PreviewPallet;
        var boxes = new List<object>();
        int? last = null;
        bool selection = IsSelectionActive;
        if (Result is { } r)
        {
            int count = Math.Clamp(VisibleCount, 0, r.PlacedCount);
            for (int i = 0; i < count; i++)
            {
                var p = r.Placements[i];
                boxes.Add(new
                {
                    id = i,
                    x = p.X / 10.0, y = p.Y / 10.0, z = p.Z / 10.0,
                    dx = p.Dx / 10.0, dy = p.Dy / 10.0, dz = p.Dz / 10.0,
                    color = Palette.For(p.TypeIndex),
                    faded = selection && !IsHighlighted(p),
                    selected = ReferenceEquals(p, SelectedPlacement),
                });
            }
            // Evidenzia l'ultimo pacco posato quando si scorre la sequenza (se non c'è una selezione).
            if (!selection && count > 0 && count < r.PlacedCount) last = count - 1;
        }
        return new
        {
            pallet = new { l = pallet.Length / 10.0, w = pallet.Width / 10.0, h = pallet.MaxLoadHeight / 10.0, deck = pallet.DeckHeight / 10.0 },
            boxes,
            last,
            selection,
        };
    }

    // ---------- Testi ----------

    private static string Cm(int mm) => (mm / 10.0).ToString("0.#");

    private static string PalletLabel(ShipmentPallet p, int total)
    {
        var r = p.Result;
        return $"Pallet {p.Number} di {total}  ·  {p.Pallet.DisplayName}  ·  {r.PlacedCount} pacchi  ·  " +
               $"{r.TotalWeightKg:N1} kg  ·  h {r.LoadHeight / 10.0:N1} cm  ·  riemp. {r.FillRatioUsed:P0}";
    }

    private string? PalletCaption => SelectedPallet is { } p && Shipment is { } s
        ? $"Pallet {p.Number} di {s.Pallets.Count} · {p.Pallet.DisplayName}"
        : null;

    private string ShipmentSummary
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
            return string.Join(NewLine, lines);
        }
    }

    private string PalletSummary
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
            return string.Join(NewLine, lines);
        }
    }

    private string? SelectionInfo
    {
        get
        {
            if (SelectedPlacement is { } p)
                return $"Pacco n° {p.Sequence} della sequenza  ·  {p.Type.Code}{(p.Type.Mandatory ? "  (obbligatorio)" : "")}{NewLine}" +
                       $"Strato: {p.Layer}{NewLine}" +
                       $"Posizione: X {p.X / 10.0:0.#} · Y {p.Y / 10.0:0.#} · Z {p.Z / 10.0:0.#} cm{NewLine}" +
                       $"Ingombro: {p.Dx / 10.0:0.#} × {p.Dy / 10.0:0.#} × {p.Dz / 10.0:0.#} cm" +
                       $"{(p.Dz != p.Type.Height ? "  (coricato)" : "")}{NewLine}" +
                       $"Peso: {p.Type.WeightKg:0.##} kg";
            if (HighlightTypeIndex is { } t && Result is { } r && t < r.Types.Count)
            {
                int placed = r.Placements.Count(x => x.TypeIndex == t);
                var s = Shipment;
                int inShipment = s?.Pallets.Sum(sp => sp.Result.Placements.Count(x => x.TypeIndex == t)) ?? placed;
                int missing = s?.UnplacedTypeIndexes.Count(x => x == t) ?? r.UnplacedTypeIndexes.Count(x => x == t);
                return $"Tipo «{r.Types[t].Code}»: {placed} pacchi su questo pallet (evidenziati)" +
                       (s is { Pallets.Count: > 1 } ? $", {inShipment} in tutta la spedizione" : "") +
                       (missing > 0 ? $", {missing} non spediti" : "");
            }
            return null;
        }
    }
}
