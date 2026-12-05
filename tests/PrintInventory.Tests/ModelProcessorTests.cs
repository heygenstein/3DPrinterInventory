using System.Numerics;
using PrintInventory.Geometry;
using PrintInventory.Scanning;
using PrintInventory.Scanning.Scans;

namespace PrintInventory.Tests;

public class ModelProcessorTests : IDisposable
{
    private class FakeInventory : IInventoryLink
    {
        public List<NewModel> Added { get; } = [];
        public BedSize GetBedSize() => new(220, 220, 270);
        public Task<int> AddModelAsync(NewModel model, CancellationToken cancel)
        {
            Added.Add(model);
            return Task.FromResult(41 + Added.Count);
        }
    }

    private readonly string folder = Directory.CreateTempSubdirectory("printinventory-test-").FullName;
    private readonly ScanStore store;
    private readonly FakeInventory inventory = new();
    private readonly ModelProcessor processor;

    public ModelProcessorTests()
    {
        store = new ScanStore(new ServerOptions { DataFolder = folder });
        processor = new ModelProcessor(store, inventory);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static MemoryStream StlOf(Mesh mesh)
    {
        var stream = new MemoryStream();
        StlFile.WriteBinary(stream, mesh);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task An_uploaded_stl_is_cleaned_scaled_and_sent()
    {
        Scan scan = store.Create("Kupa");
        // A scan in "random" units with a crumb next to it.
        Mesh scanned = TestMeshes.Boxes(
            (Vector3.Zero, new Vector3(2, 1, 0.5f)),
            (new Vector3(3, 3, 3), new Vector3(3.01f, 3.01f, 3.01f)));

        Scan ready = await processor.AcceptAsync(scan, StlOf(scanned), CancellationToken.None);

        Assert.Equal(ScanState.Ready, ready.State);
        Assert.Equal(1, ready.Model!.RemovedBodies);
        Assert.True(File.Exists(store.PreviewFile(scan.Id)));

        Scan scaled = processor.Finish(scan.Id, 80);
        Mesh model = StlFile.Read(store.ModelFile(scan.Id));
        Bounds bounds = model.GetBounds();
        Assert.Equal(80, MathF.Max(bounds.Size.X, MathF.Max(bounds.Size.Y, bounds.Size.Z)), 2);
        Assert.Equal(0, bounds.Min.Z, 3);          // stands on the bed
        Assert.Equal(20, bounds.Size.Z, 2);        // lying on its biggest side (0.5 × 40)
        Assert.True(scaled.Model!.FitsBed);
        Assert.True(scaled.Model.Watertight);

        Scan sent = await processor.SendAsync(scaled, "Kupa v2", " not ", 12.5, 40, CancellationToken.None);

        Assert.Equal(ScanState.Sent, sent.State);
        Assert.Equal(42, sent.ModelId);
        NewModel added = Assert.Single(inventory.Added);
        Assert.Equal(("Kupa v2", "not", 12.5, 40), (added.Name, added.Notes, added.Grams, added.Minutes));
    }

    [Fact]
    public async Task An_obj_from_a_scanning_app_is_converted()
    {
        Scan scan = store.Create("Küp");
        // A closed 10 mm cube: 8 vertices, 6 quads, outward winding.
        const string obj = """
            v 0 0 0
            v 10 0 0
            v 10 10 0
            v 0 10 0
            v 0 0 10
            v 10 0 10
            v 10 10 10
            v 0 10 10
            f 1 4 3 2
            f 5 6 7 8
            f 1 2 6 5
            f 2 3 7 6
            f 3 4 8 7
            f 4 1 5 8
            """;

        Scan ready = await processor.AcceptAsync(scan, new MemoryStream(System.Text.Encoding.ASCII.GetBytes(obj)),
            CancellationToken.None, isObj: true);

        Assert.Equal(ScanState.Ready, ready.State);
        Assert.Equal(12, ready.Model!.Triangles);
        Assert.True(ready.Model.Watertight);
        Assert.Equal(1000, StlFile.Read(store.ModelFile(scan.Id)).Volume(), 1);
    }

    [Fact]
    public async Task A_file_that_is_not_stl_is_refused_and_nothing_is_kept()
    {
        Scan scan = store.Create(null);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            processor.AcceptAsync(scan, new MemoryStream("merhaba"u8.ToArray()), CancellationToken.None));

        Assert.False(File.Exists(store.RawModelFile(scan.Id)));
        Assert.Equal(ScanState.Photos, store.Find(scan.Id)!.State);
    }

    [Fact]
    public async Task A_scan_without_a_model_cannot_be_sent()
    {
        Scan scan = store.Create(null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            processor.SendAsync(scan, null, null, null, null, CancellationToken.None));
        Assert.Empty(inventory.Added);
    }

    [Fact]
    public void Without_an_engine_processing_explains_what_to_do()
    {
        var queue = new ProcessingQueue(store, null!, new NoReconstructionEngine(), processor,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ProcessingQueue>.Instance);

        string? error = queue.Enqueue(store.Create(null));

        Assert.Contains("STL", error);
    }
}
