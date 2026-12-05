# Baskı Envanteri (Print Inventory)

A Windows desktop app to track 3D printer filament spools, 3D models and print jobs.
It calculates how much filament is left on each spool and what each print cost,
tells how to print an STL file with the spools on the rack, and takes models scanned
with an iPhone (the phone app **MeshCep**, which runs inside this app; nothing goes to the cloud).

Built with C# / .NET 10 / WinForms, Entity Framework Core and SQLite.
The user interface is in Turkish, with a dark "neon" design that is drawn in code
(GDI+, no UI or chart libraries). The code itself is in English.

## Requirements

- Windows 10 or 11 (dark title bars and dark scroll bars need Windows 10 1903 or newer)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

## How to run

From the solution folder (the folder with `PrintInventory.slnx`):

```
dotnet run --project PrintInventory
```

Or open `PrintInventory.slnx` in Visual Studio and press F5.

On the first start the app creates its database automatically and adds one printer
(Creality Ender 3 S1).

## Where the data is stored

Everything is under `%LocalAppData%\PrintInventory`:

| Path | Content |
|---|---|
| `printinventory.db` | The SQLite database |
| `Images\` | Copies of the model preview images (the database stores only their file paths) |
| `Models\` | STL files of models that came from the phone or were added in Baskı Hazırla |
| `Phone\` | Phone connection: `scans\` (photos and models), `certs\`, `devices.json` (paired phones) |
| `settings.json` | Whether the phone connection was on (it starts again with the app) |

To start with an empty database, close the app and delete `printinventory.db*`.
To make a backup, close the app and copy the whole folder.

## The interface

One main window, no tabs:

- **Top bar**: printer chip, **Telefon**, **Baskı Hazırla**, **+ Baskı** (new print job),
  **+ Makara** (new spool), **☰ Yönet** (manage).
- **Baskı Hazırla** (prepare a print): drop an STL file on the window (or choose one, or a model
  from the inventory) and pick the purpose of the part. The app then
  - tries several sides to put on the bed and picks the one with the least support, a wide flat base
    and a low height; it turns the model diagonally when that is needed to fit the bed;
  - switches support and brim on when needed (overhangs over 45°, small base, ABS/ASA);
  - picks the best spool on the rack: a material that suits the purpose, enough grams left,
    and among equal spools the one with the least left, so nearly empty spools get used up;
  - estimates grams, filament length, time and cost (±30 %, no slicing), and shows the slicer settings
    for the Ender-3 S1 (0.4 mm).
  The preview shows the model on the bed in the filament's color, with overhangs in red.
  "Döndürülmüş STL'yi kaydet" saves the model turned to the chosen side, ready for the slicer;
  "Profili kaydet" saves the settings as a `.curaprofile` for Creality Slicer
  (Preferences → Profiles → Import); "Envantere ekle" adds it as a model with the estimates.
  Without a model it still gives the slicer settings for a spool or material.
- **Telefon** opens the phone drawer: turn the connection on/off, the QR code for the one-time
  phone setup, the 6-digit pairing code, paired phones and the scans. When the phone sends a model,
  a message appears in the bottom right corner and the model is in ☰ Yönet → Models.
- **Summary tiles**: filament left, active spools, low stock, number of prints, success rate (ring).
- **Makara rafı** (spool rack): one card per active spool. The ring is drawn in the filament's
  real color and shows how much is left; low-stock spools glow red.
  Click a card to open its **detail drawer**: facts, adjust remaining, edit, archive, its prints.
- **Son baskılar**: the last print jobs. **Stoktaki malzemeler**: donut chart of filament per material.
- **☰ Yönet** opens a drawer with tabs: Filaments, Models (picture gallery), Printers,
  full print history (with delete), and archived spools (unarchive).

Esc or a click on the darkened background closes a drawer.

## Business rules

- Remaining grams is **calculated, not stored**:
  `Remaining = InitialWeightGrams - sum of the spool's print job UsedGrams + AdjustmentGrams`
- "Kalanı düzelt" (adjust remaining) saves a new `AdjustmentGrams`, so the formula gives the weighed value.
- A new print job uses the model's estimated grams by default; the value can be changed.
- If a job uses more grams than the spool has left, the app warns but still allows saving.
- Spools are archived, never deleted, so the print history stays complete.
- Print cost = `PricePaid / InitialWeightGrams * UsedGrams`.
- Success rate = successful / (successful + failed) prints; cancelled prints are not counted.

## Phone connection (MeshCep)

On the iPhone, MeshCep is a web app (added to the home screen) served by this app over the home Wi-Fi.
Flow: new scan → photos (40-80, from several heights) → 3D model → enter the real length of the longest
side (photos cannot tell the size) → the model is cleaned (loose crumbs removed), scaled, turned to its
best side and shown as a picture → "Gönder" adds it to the inventory.

Making a 3D model from photos uses **RealityScan** (Epic Games; free for individuals and companies
under 1 million USD yearly revenue). The app runs it in the background without its window
(`-headless`): add photos → align → largest group → normal-detail model → simplify to 300 000 triangles
→ export OBJ → the app turns it into STL. Its log is in the scan's `workealityscan.log`.
Without RealityScan, "3D model oluştur" explains what to do, and a ready STL or OBJ (for example from
another scanning app) can be uploaded with "STL / OBJ yükle"; everything after that step works.

### One-time setup

Requirements: Python 3.12, [mkcert](https://github.com/FiloSottile/mkcert) and
[RealityScan](https://www.realityscan.com/download) (install it, open it once and sign in with an
Epic account; the app finds it in `C:\Program Files\Epic Games\RealityScan*`). In the repository folder:

1. Python environment (turns HEIC photos into JPEG):
   ```powershell
   py -3.12 -m venv tools\meshproc\.venv
   tools\meshproc\.venv\Scripts\python.exe -m pip install -r tools\meshproc\requirements.txt
   ```
2. Install mkcert, then open a **new** terminal: `winget install FiloSottile.mkcert`
3. Make the certificate (again when the PC's IP address changes):
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\setup-certs.ps1
   ```
4. Once, in an **administrator** PowerShell while on the home Wi-Fi (makes the network "Private" and
   opens ports 7080 and 7443 only for the local subnet):
   ```powershell
   powershell -ExecutionPolicy Bypass -File C:\Proje\3DPrinterInventory\tools\setup-network.ps1
   ```
5. In the app: **Telefon** → **Bağlantıyı aç**. Scan the QR code with the iPhone camera and follow the
   steps on that page (install and trust the certificate, Add to Home Screen as "MeshCep"), then
   enter the 6-digit code in MeshCep.

Give the PC a fixed IP in the router (DHCP reservation), otherwise steps 3 and 5 must be repeated
when the address changes.

### Security

- Only this PC and devices in the same local subnet are accepted; unknown host names are refused.
- The phone pairs once with a single-use 6-digit code (10 minutes, 5 tries); only a hash of its token is stored.
- Every change needs the app's own header (no forged requests from other web pages).
- Uploaded files are checked by extension and content; the server chooses the file names
  (photos up to 30 MB and 150 per scan, STL up to 100 MB).
- `rootCA-key.pem` (in the mkcert folder) must never be copied anywhere; the phone only gets the public certificate.

## Tests

```
dotnet test
```

The tests cover the geometry (STL files, volume, choosing the side, cleaning, estimates, the picture),
the phone server's security, OBJ files, the RealityScan command line, and a full phone flow
against the real server over HTTPS.

## Project structure

```
PrintInventory.Geometry/   STL read/write, MeshTopology (closed? separate parts?), MeshCleaner,
                           OrientationFinder (which side down), PrintEstimator, MeshRenderer (picture)
PrintInventory.Scanning/   The phone server: ScanServer (start/stop), Api, Security, Scans
                           (ScanStore, ModelProcessor, ProcessingQueue, IReconstructionEngine),
                           wwwroot = the MeshCep phone app. Knows nothing about WinForms or the database;
                           the app gives it an IInventoryLink.
tests/PrintInventory.Tests xUnit tests
tools/                     setup-certs.ps1, setup-network.ps1, meshproc/ (Python photo preparation)
PrintInventory/
  Data/       Entity classes, AppDbContext, AppPaths, EF Core migrations
  Services/   Business rules (SpoolService, PrintJobService, DashboardService, ImageStorageService,
              PrintPlanner = the print advice, SlicerSettingsService, ModelLibraryService,
              PhoneConnection = the phone server inside the app)
  Forms/      User interface only
                MainForm            the single main window
                SpoolDetailPanel,   contents of the sliding drawer (SideDrawer)
                ManagePanel
                *EditForm           add/edit dialogs (layout helpers in UiTheme)
                DarkTheme           colors, fonts and drawing helpers (rings, cards, glow)
                SpoolCard, StatTile, RingView, MaterialDonut, ...   self-drawn controls
                DisplayText         Turkish texts for enum values and formatting
  Program.cs  Start: Turkish culture, applies migrations, opens MainForm
```

Values like `Success` or `PLA` are stored in English in the database and shown in
Turkish through `DisplayText`, so the data does not depend on the UI language.

## Changing the database schema

The schema is managed with EF Core migrations. The `dotnet-ef` tool is installed as a local tool
(see `dotnet-tools.json`), so run `dotnet tool restore` once after cloning.

1. Change or add a property in an entity class in `Data/`.
2. Create a migration:
   ```
   dotnet ef migrations add <DescriptiveName> --project PrintInventory -o Data/Migrations
   ```
3. Start the app. It applies new migrations automatically at startup (`Database.Migrate()`).

Never edit a migration that has already been applied; add a new one instead.
