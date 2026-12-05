using PrintInventory.Geometry;

namespace PrintInventory.Scanning;

// A finished scan that the phone sends to the inventory. The files are inside the scan folder;
// the inventory copies what it keeps.
public sealed record NewModel(string Name, string? Notes, string StlPath, string? PreviewPngPath, double? Grams, int? Minutes);

// What the phone server needs from the inventory app.
public interface IInventoryLink
{
    // The bed of the printer, to warn when a model does not fit.
    BedSize GetBedSize();

    // Adds the model to the inventory and returns its id.
    Task<int> AddModelAsync(NewModel model, CancellationToken cancel);
}
