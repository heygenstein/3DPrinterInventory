using System.Text.Json;
using PrintInventory.Data;
using PrintInventory.Geometry;
using PrintInventory.Scanning;
using PrintInventory.Scanning.Scans;

namespace PrintInventory.Services;

public sealed class ModelAddedEventArgs(int modelId, string name) : EventArgs
{
    public int ModelId { get; } = modelId;
    public string Name { get; } = name;
}

// The phone connection (MeshCep) inside the desktop app: starts and stops the phone server,
// and adds the models the phone sends to the inventory.
public sealed class PhoneConnection : IInventoryLink, IAsyncDisposable
{
    private record Settings(bool PhoneConnectionEnabled);

    private readonly ModelLibraryService library = new ModelLibraryService();
    private readonly PrintPlanner planner = new PrintPlanner();

    public PhoneConnection()
    {
        Server = new ScanServer(new ServerOptions { DataFolder = AppPaths.PhoneFolder }, this, new RealityScanEngine());
    }

    public ScanServer Server { get; }

    // Raised on a server thread: use BeginInvoke before touching the UI.
    public event EventHandler<ModelAddedEventArgs>? ModelAdded;

    // Was the connection on when the app was closed last time?
    public static bool WasEnabled
    {
        get
        {
            try
            {
                return File.Exists(AppPaths.SettingsFile)
                       && JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.SettingsFile))?.PhoneConnectionEnabled == true;
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                return false;
            }
        }
    }

    public async Task StartAsync()
    {
        await Server.StartAsync();
        SaveEnabled(true);
    }

    public async Task StopAsync()
    {
        await Server.StopAsync();
        SaveEnabled(false);
    }

    public async ValueTask DisposeAsync() => await Server.StopAsync(); // keeps the setting for the next start

    private static void SaveEnabled(bool enabled) =>
        File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(new Settings(enabled)));

    // ----- IInventoryLink: called by the phone server -----

    public BedSize GetBedSize()
    {
        using var db = new AppDbContext();
        Printer? printer = db.Printers.OrderBy(p => p.Id).FirstOrDefault();
        return printer != null ? PrintPlanner.BedOf(printer) : new BedSize(220, 220, 270);
    }

    public Task<int> AddModelAsync(NewModel model, CancellationToken cancel) => Task.Run(() =>
    {
        Printer printer;
        FilamentMaterial material = FilamentMaterial.PLA;
        double density = PrintPlanner.DefaultDensity(material);
        using (var db = new AppDbContext())
        {
            printer = db.Printers.OrderBy(p => p.Id).FirstOrDefault()
                      ?? new Printer { Name = "Yazıcı", BuildVolumeXMm = 220, BuildVolumeYMm = 220, BuildVolumeZMm = 270 };
            // The estimate uses the density of a PLA spool on the rack, if there is one.
            Filament? pla = db.Spools.Where(s => !s.IsArchived && s.Filament.Material == FilamentMaterial.PLA)
                .Select(s => s.Filament).FirstOrDefault();
            if (pla != null && pla.DensityGPerCm3 > 0)
            {
                density = pla.DensityGPerCm3;
            }
        }

        // model.stl is already cleaned, scaled, turned and standing on the bed.
        ModelAnalysis analysis = ModelAnalysis.Load(model.StlPath, printer);
        PrintEstimate estimate = planner.QuickEstimate(analysis, material, density);

        string notes = string.IsNullOrWhiteSpace(model.Notes) ? "Telefondan tarandı (MeshCep)." : $"{model.Notes}\n\nTelefondan tarandı (MeshCep).";
        PrintModel added = library.Add(model.Name, notes, analysis.Mesh,
            model.Grams ?? estimate.Grams, model.Minutes ?? estimate.Minutes);

        ModelAdded?.Invoke(this, new ModelAddedEventArgs(added.Id, added.Name));
        return added.Id;
    }, cancel);
}
