using PrintInventory.Geometry;

namespace PrintInventory.Scanning.Scans;

// Turns raw.stl into model.stl and preview.png:
// removes crumbs, scales to the measured size, turns it to its best side and stands it on the bed.
// A scan has no "up" (photogrammetry picks a random direction), so the best side is always searched.
public class ModelProcessor(ScanStore store, IInventoryLink inventory)
{
    public const long MaxModelBytes = 100 * 1024 * 1024;
    public const double MinSideMm = 1, MaxSideMm = 2000;

    // Stores a model file (uploaded, or made by the engine) as the scan's raw model and finishes it.
    // isObj: the file is a Wavefront .obj (many scanning apps export it); it is converted to STL.
    // Throws InvalidDataException with a message for the user when the file is not usable.
    public async Task<Scan> AcceptAsync(Scan scan, Stream model, CancellationToken cancel, bool isObj = false)
    {
        string raw = store.RawModelFile(scan.Id);
        string partial = raw + ".part";
        try
        {
            await using (var output = new FileStream(partial, FileMode.Create))
            {
                await model.CopyToAsync(output, cancel);
            }
            if (isObj)
            {
                Mesh converted = await Task.Run(() => ObjFile.Read(partial), cancel);
                await Task.Run(() => StlFile.WriteBinary(raw, converted, "PrintInventory scan"), cancel);
            }
            else
            {
                await Task.Run(() => StlFile.Read(partial), cancel); // only to check it
                File.Move(partial, raw, overwrite: true);
            }
        }
        finally
        {
            File.Delete(partial);
        }
        return await Task.Run(() => Finish(scan.Id, store.Find(scan.Id)?.LongestSideMm), cancel);
    }

    // Builds model.stl and preview.png again from raw.stl, e.g. after a new size was entered.
    public Scan Finish(string scanId, double? longestSideMm)
    {
        if (longestSideMm is double side && (side < MinSideMm || side > MaxSideMm))
        {
            throw new InvalidDataException($"Ölçü {MinSideMm} ile {MaxSideMm} mm arasında olmalı.");
        }

        Mesh raw = StlFile.Read(store.RawModelFile(scanId));
        CleanResult cleaned = MeshCleaner.RemoveSmallBodies(raw);
        Mesh mesh = longestSideMm is double target ? MeshCleaner.ScaleLongestSide(cleaned.Mesh, target) : cleaned.Mesh;

        BedSize bed = inventory.GetBedSize();
        OrientationResult best = OrientationFinder.Evaluate(mesh, bed)[0];
        Mesh placed = mesh.Transform(best.Rotation).PlaceOnBed();
        StlFile.WriteBinary(store.ModelFile(scanId), placed, "PrintInventory scan");

        RasterImage preview = MeshRenderer.Render(placed, System.Numerics.Matrix4x4.Identity,
            new RenderOptions(480, 360, HighlightOverhangs: false, Bed: bed));
        preview.SavePng(store.PreviewFile(scanId));

        var info = new ModelInfo(best.Size.X, best.Size.Y, best.Size.Z, placed.TriangleCount,
            new MeshTopology(placed).IsWatertight(), best.FitsBed, cleaned.RemovedBodies);
        return store.Change(scanId, s => s with
        {
            State = s.State == ScanState.Sent ? ScanState.Sent : ScanState.Ready,
            Error = null,
            Model = info,
            LongestSideMm = longestSideMm
        });
    }

    public async Task<Scan> SendAsync(Scan scan, string? name, string? notes, double? grams, int? minutes, CancellationToken cancel)
    {
        if (scan.State is not (ScanState.Ready or ScanState.Sent) || !File.Exists(store.ModelFile(scan.Id)))
        {
            throw new InvalidOperationException("Önce model hazır olmalı.");
        }
        string cleanName = string.IsNullOrWhiteSpace(name) ? scan.Name : name.Trim();
        var model = new NewModel(
            cleanName[..Math.Min(cleanName.Length, 80)],
            string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()[..Math.Min(notes.Trim().Length, 1000)],
            store.ModelFile(scan.Id),
            File.Exists(store.PreviewFile(scan.Id)) ? store.PreviewFile(scan.Id) : null,
            grams is > 0 and < 100_000 ? grams : null,
            minutes is > 0 and < 100_000 ? minutes : null);

        int modelId = await inventory.AddModelAsync(model, cancel);
        return store.Change(scan.Id, s => s with { State = ScanState.Sent, ModelId = modelId, Name = model.Name });
    }
}
