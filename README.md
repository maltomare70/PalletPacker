# Pallet Packer

Applicazione desktop Windows (C# / .NET 10 / WPF) che distribuisce pacchi di varie dimensioni su più pallet (EPAL 2/3, EPAL 1, EPAL 6) sotto un unico codice spedizione, con visualizzazione 3D.

Esiste anche una **versione web** (Blazor WebAssembly) con le stesse funzioni, che gira interamente nel browser: vedi [Versione web](#versione-web).

## Avvio

```powershell
dotnet run --project src/PalletPacker.App
```

Test: `dotnet test PalletPacker.slnx`

Eseguibile unico da distribuire:

```powershell
dotnet publish src/PalletPacker.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

## Versione demo (temporanea)

Per ora l'app viene compilata **in versione demo**: al massimo **10 pacchi** in totale, sommando le quantità. Il titolo della finestra e un banner lo segnalano, e il calcolo si blocca se si supera il limite.

Versione completa senza modificare il codice:

```powershell
dotnet build src/PalletPacker.App -p:DemoMode=false
```

Il limite si cambia con `MaxBoxes` in `src/PalletPacker.App/Demo.cs`.

Per eliminare la demo definitivamente:
1. Cancellare i due `PropertyGroup` "VERSIONE DEMO" in `PalletPacker.App.csproj` e il file `Demo.cs`.
2. Togliere le righe marcate "Versione demo" in `ViewModels.cs`, `MainWindow.xaml` e `MainWindow.xaml.cs`.

La versione web ha la stessa demo, con lo stesso interruttore (`-p:DemoMode=false`) e il limite in `src/PalletPacker.Web/Rows.cs`. **Nel browser il limite non è una protezione:** l'app viene scaricata sul computer dell'utente e chi è esperto può aggirarlo.

## Versione web

`src/PalletPacker.Web` è un sito **statico** (Blazor WebAssembly): il Core C# gira nel browser, non serve un server applicativo. Stesse funzioni dell'app desktop: tabelle pallet e pacchi, calcolo con avanzamento e «Interrompi», elenco pallet, piano di carico, vista 3D con selezione dei pacchi (three.js), Apri/Salva del file di progetto JSON, export CSV.

Il sito ha due parti:
- **Home** (`/`): pagina di presentazione statica, `wwwroot/index.html`, ricavata da `docs/pallet-packer.html` con in più i pulsanti «Apri l'applicazione». Si apre subito, senza scaricare l'app.
- **Applicazione** (`/app/`): l'app Blazor, pagina ospite `wwwroot/app/index.html`.

Se si modifica `docs/pallet-packer.html`, va riportata la modifica anche in `wwwroot/index.html`.

Prova in locale (http://localhost:5218; l'app è su http://localhost:5218/app/index.html, perché il server di sviluppo rimanda alla home tutti gli indirizzi che non sono file):

```powershell
dotnet run --project src/PalletPacker.Web
```

Pubblicazione (versione completa, senza demo):

```powershell
dotnet publish src/PalletPacker.Web -c Release -p:DemoMode=false -o publish/web
```

Il sito da caricare è la cartella `publish/web/wwwroot` (circa 2,5 MB scaricati dal browser al primo avvio, poi in cache).

**Su Cloudflare Pages, con accesso riservato:**
1. Cloudflare → *Workers & Pages* → *Create* → *Pages* → *Upload assets*: si carica la cartella `wwwroot`. Il sito risponde su `https://<nome>.pages.dev`.
   Pages serve da solo `app/index.html` per l'indirizzo `/app/`; per gli altri indirizzi `/app/...` la home rimanda all'app.
2. Cloudflare *Zero Trust* → *Access* → *Applications* → *Add an application* → *Self-hosted*, dominio `<nome>.pages.dev`. Nella policy si mettono le email autorizzate (o il dominio aziendale). Gratis fino a 50 utenti.
3. Chi apre il sito deve prima inserire la sua email e il codice che riceve; gli altri non scaricano nemmeno l'app.

Per aggiornare il sito si ripete la pubblicazione e si carica una nuova versione nello stesso progetto Pages.

Note:
- **three.js** (vista 3D) viene caricato da cdn.jsdelivr.net, versione fissata in `wwwroot/app/index.html`. Senza quel CDN il calcolo funziona, ma mancano la vista 3D, Salva, Esporta e Copia.
- Nel browser il calcolo gira in un solo thread: l'ottimizzatore cede il controllo ogni 50 ms (`ShipmentOptimizer.OptimizeAsync`), così la pagina resta reattiva. Fa meno tentativi al secondo dell'app desktop. Se la scheda va in secondo piano il browser la rallenta: meglio restare sulla pagina durante il calcolo.
- Apri/Salva usano il caricamento e il download del browser: il file salvato si chiama sempre `carico.pallet.json` e finisce nella cartella Download.

## Struttura

| Progetto | Contenuto |
|---|---|
| `src/PalletPacker.Core` | Modello dati e algoritmi, senza dipendenze dall'interfaccia |
| `src/PalletPacker.App` | Interfaccia WPF e vista 3D (HelixToolkit.Wpf) |
| `src/PalletPacker.Web` | Versione web: Blazor WebAssembly, vista 3D con three.js (`wwwroot/js/scene.js`) |
| `tests/PalletPacker.Tests` | Test xUnit: nessuna sovrapposizione, limiti, appoggio, peso |

## Trovare un pacco nella vista 3D

- **Clic su un pacco** nella vista 3D: il pacco viene selezionato, resta pieno con il bordo magenta e gli altri diventano trasparenti, così si vede anche se è dentro la pila. Un riquadro mostra numero nella sequenza, codice, strato, posizione, ingombro e peso.
- **Riga del "Piano di carico"**: selezionare una riga evidenzia il pacco corrispondente nel 3D. Vale anche al contrario: il clic nel 3D seleziona e porta in vista la riga.
- **Riga della tabella "Pacchi da caricare"**: evidenzia tutti i pezzi caricati di quel tipo.
- **Esc** oppure **✕** annullano la selezione. Trascinare col tasto sinistro continua a ruotare la vista.

## Spedizione multi-pallet

I pacchi vengono distribuiti su più pallet. Tutti i pallet della spedizione hanno un unico **codice spedizione**, nel riquadro "Spedizione". Di solito arriva dal sistema esterno nel file di progetto (`ShipmentId`) ed è un testo libero: viene usato così com'è, senza controlli di formato. Si può anche scrivere a mano, o generare con **Nuovo codice**. Se il campo è vuoto, al calcolo viene generato un GUID, che resta nel campo e quindi viene salvato. Se si cambia il codice dopo il calcolo, la spedizione calcolata e l'export prendono il nuovo codice.

Tipi di pallet disponibili (tabella "Pallet disponibili": si possono escludere con «Usa», modificarne altezza e peso massimi e limitarne il numero con «Max n°»):

| Tipo | Misure |
|---|---|
| EPAL 2 / EPAL 3 (industriale) | 1200 × 1000 mm |
| EPAL 1 (Europallet) | 1200 × 800 mm |
| EPAL 6 (mezzo pallet) | 800 × 600 mm |

Procedura (`ShipmentOptimizer`):
1. Si riempie un pallet del tipo **più grande** con i pacchi ancora da spedire, usando l'ottimizzatore descritto sotto.
2. I pacchi rimasti fuori passano al pallet successivo; si ripete finché tutti i pacchi sono assegnati.
3. Quando i pacchi rimasti entrano tutti in un pallet, si prova il tipo **più piccolo** che li contiene ancora tutti (es. un EPAL 6 per gli ultimi pezzi).
4. I pacchi che non entrano in nessun tipo di pallet vengono segnalati.

**Numero massimo di pallet per tipo** («Max n°»): `0` = nessun limite (default). Con un limite, raggiunto quel numero il tipo non viene più usato e si prosegue con gli altri, sempre dal più grande ancora disponibile; vale anche per la scelta del pallet più piccolo per gli ultimi pezzi. Se tutti i tipi hanno raggiunto il limite e restano pacchi, questi vengono segnalati come non spediti per limite raggiunto.

Il tempo di ottimizzazione vale per ciascun pallet. «Interrompi» ferma l'ottimizzazione ma completa comunque la spedizione con l'euristica di base. I pacchi obbligatori hanno la precedenza: vengono messi nei primi pallet. Lo strato obbligato vale su ogni pallet.

Nell'elenco dei pallet si sceglie quale mostrare nel 3D e nel piano di carico. L'export CSV contiene tutti i pallet: ogni riga ha codice spedizione, numero e tipo del pallet.

## File di progetto (JSON)

**Salva** e **Apri** usano lo stesso formato: il file salvato contiene esattamente i dati dell'interfaccia e si può preparare anche a mano o da un altro programma. Misure in **millimetri**, peso in kg, appoggio minimo in **percentuale**.

```json
{
  "ShipmentId": "3f2b8c1e-4d5a-4b6c-9e7f-0a1b2c3d4e5f",
  "Objective": "MaxCount",
  "TimeLimitSeconds": 3,
  "MinSupportPercent": 75,
  "PalletTypes": [
    { "Enabled": true, "Name": "EPAL 1", "Length": 1200, "Width": 800, "MaxLoadHeight": 1650, "MaxWeightKg": 1000, "MaxCount": 0 },
    { "Enabled": true, "Name": "EPAL 2 / EPAL 3", "Length": 1200, "Width": 1000, "MaxLoadHeight": 1650, "MaxWeightKg": 1000, "MaxCount": 0 },
    { "Enabled": true, "Name": "EPAL 6", "Length": 800, "Width": 600, "MaxLoadHeight": 1650, "MaxWeightKg": 1000, "MaxCount": 0 }
  ],
  "Boxes": [
    { "Code": "Medio", "Length": 600, "Width": 400, "Height": 400, "WeightKg": 12, "Quantity": 10, "KeepUpright": true, "Layer": 0, "Mandatory": true }
  ]
}
```

| Campo | Significato |
|---|---|
| `ShipmentId` | codice spedizione: un testo qualsiasi, usato e salvato così com'è (di default un GUID). `null`, `""` o campo assente = al calcolo viene generato un GUID. Un numero scritto senza virgolette viene letto come testo |
| `Objective` | `MaxCount` (massimo numero di pacchi) o `MaxVolume` (massimo volume) |
| `TimeLimitSeconds` | tempo di ottimizzazione per pallet |
| `MinSupportPercent` | appoggio minimo, comune a tutti i pallet (0–100) |
| `PalletTypes[].Enabled` | `true` = tipo usato nella spedizione («Usa») |
| `PalletTypes[].MaxLoadHeight` | altezza massima del carico sopra la pedana |
| `PalletTypes[].MaxCount` | numero massimo di pallet di quel tipo, `0` = nessun limite |
| `Boxes[].KeepUpright` | `true` = «Lato alto» |
| `Boxes[].Layer` | strato obbligato, `0` = libero |
| `Boxes[].Mandatory` | pacco obbligatorio |

I campi mancanti prendono il valore di default. Se manca `PalletTypes` si usano i tre pallet standard. Il nome non decide l'ordine dei pallet nel calcolo, che è sempre dal piano più grande.

I file salvati con le versioni precedenti (sezione `"Pallet"`, oppure tipi di pallet annidati in `"Spec"`) si aprono ancora e vengono convertiti. Al salvataggio successivo si scrive solo il formato attuale.

## Algoritmo

1. **Extreme Points** (`ExtremePointPacker`): i pacchi vengono posati uno alla volta nel punto libero più basso, più indietro e più a sinistra in cui stanno. Si provano tutte le rotazioni ammesse e si verificano i vincoli: dentro il pallet, nessuna collisione, appoggio minimo sui pacchi sottostanti, peso massimo.
2. **Ottimizzazione** (`PackingOptimizer`): si parte da più ordinamenti classici (per volume, area, altezza, peso). Poi un *Simulated Annealing* rimescola l'ordine di inserimento per il tempo impostato e tiene la soluzione migliore.

Vincoli gestiti: dimensioni del pallet, altezza e peso massimi, percentuale minima di appoggio, "lato alto" (solo rotazione orizzontale) oppure rotazione libera, strato obbligato, pacchi obbligatori.

**Obbligatorio**: tutti i pezzi del tipo devono essere caricati. Ogni pezzo obbligatorio lasciato fuori pesa più di qualunque guadagno sull'obiettivo, e l'ottimizzatore parte anche da ordinamenti che li posano per primi. Se proprio non entrano, per dimensioni, peso, altezza o strato richiesto, il programma lo segnala con un avviso.

**Strato**: un pacco sul pallet è allo strato 1. Un pacco appoggiato sopra altri è allo strato 1 + lo strato più alto tra i pacchi che ha sotto. Se per un tipo di pacco si imposta `Strato > 0`, il programma lo posa solo in quello strato. Con `0` il pacco è libero. I pacchi vengono posati nell'ordine della sequenza di carico e nessun pacco può essere infilato sotto uno già posato: così la sequenza è eseguibile davvero, caricando dall'alto.

Obiettivi: massimo numero di pacchi oppure massimo volume. A parità di risultato si preferisce il carico più basso.

Le misure interne sono in millimetri interi. L'interfaccia usa i centimetri.
