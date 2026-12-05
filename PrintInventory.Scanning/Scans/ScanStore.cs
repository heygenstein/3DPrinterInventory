using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PrintInventory.Scanning.Scans;

public enum ScanState
{
    Photos,     // collecting photos
    Processing, // the engine is turning the photos into a model
    Ready,      // model.stl exists
    Sent,       // added to the inventory
    Failed      // processing failed; Error says why
}

// Facts about the finished model, for the phone.
public record ModelInfo(float WidthMm, float DepthMm, float HeightMm, int Triangles, bool Watertight, bool FitsBed, int RemovedBodies);

public record Scan(
    string Id,
    string Name,
    DateTime CreatedAt,
    ScanState State = ScanState.Photos,
    bool PhotosPrepared = false,
    string? Error = null,
    ModelInfo? Model = null,
    double? LongestSideMm = null,
    int? ModelId = null);

public record ScanSummary(
    string Id, string Name, DateTime CreatedAt, ScanState State, int PhotoCount, bool PhotosPrepared,
    string? Error, ModelInfo? Model, double? LongestSideMm, int? ModelId);

// One folder per scan:
//   scans/<id>/scan.json    name and state
//   scans/<id>/originals/   uploaded files, renamed by the server (0001.jpg, 0002.heic, ...)
//   scans/<id>/images/      JPEG files for the photogrammetry engine
//   scans/<id>/raw.stl      the model as it came from the engine or the phone
//   scans/<id>/model.stl    cleaned, scaled, turned to its best side and standing on the bed
//   scans/<id>/preview.png  picture of model.stl
public partial class ScanStore(ServerOptions options)
{
    public const long MaxPhotoBytes = 30 * 1024 * 1024;
    public const int MaxPhotos = 150;
    public const int RecommendedMinPhotos = 40;

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object fileLock = new();
    private readonly string root = Path.Combine(options.DataFolder, "scans");

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex IdPattern();

    public string Folder(string id) => Path.Combine(root, id);
    public string OriginalsFolder(string id) => Path.Combine(root, id, "originals");
    public string ImagesFolder(string id) => Path.Combine(root, id, "images");
    public string RawModelFile(string id) => Path.Combine(root, id, "raw.stl");
    public string ModelFile(string id) => Path.Combine(root, id, "model.stl");
    public string PreviewFile(string id) => Path.Combine(root, id, "preview.png");

    public Scan Create(string? name)
    {
        string cleanName = string.IsNullOrWhiteSpace(name) ? $"Tarama {DateTime.Now:dd.MM HH:mm}" : name.Trim();
        var scan = new Scan(Guid.NewGuid().ToString("N"), cleanName[..Math.Min(cleanName.Length, 80)], DateTime.Now);
        Directory.CreateDirectory(OriginalsFolder(scan.Id));
        Update(scan);
        return scan;
    }

    // Returns null for unknown ids. The pattern check also blocks paths like "..\..".
    public Scan? Find(string id)
    {
        if (!IdPattern().IsMatch(id))
        {
            return null;
        }
        string file = Path.Combine(root, id, "scan.json");
        lock (fileLock)
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Scan>(File.ReadAllText(file), Json) : null;
        }
    }

    public IReadOnlyList<ScanSummary> List()
    {
        if (!Directory.Exists(root))
        {
            return [];
        }
        return Directory.GetDirectories(root)
            .Select(folder => Find(Path.GetFileName(folder)))
            .OfType<Scan>()
            .OrderByDescending(s => s.CreatedAt)
            .Select(Summarize)
            .ToList();
    }

    public ScanSummary Summarize(Scan scan) =>
        new(scan.Id, scan.Name, scan.CreatedAt, scan.State, PhotoCount(scan.Id), scan.PhotosPrepared,
            scan.Error, scan.Model, scan.LongestSideMm, scan.ModelId);

    public int PhotoCount(string id) => Directory.Exists(OriginalsFolder(id))
        ? Directory.EnumerateFiles(OriginalsFolder(id)).Count(f => !f.EndsWith(".part"))
        : 0;

    // Saves one photo. Returns an error text for the user, or null on success.
    public async Task<string?> AddPhotoAsync(Scan scan, string fileName, Stream content, long length, CancellationToken cancel)
    {
        if (length <= 0 || length > MaxPhotoBytes)
        {
            return $"Dosya boyutu 0 ile {MaxPhotoBytes / 1024 / 1024} MB arasında olmalı.";
        }

        var header = new byte[16];
        int read = await content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancel);
        string? extension = PhotoType.Detect(fileName, header.AsSpan(0, read));
        if (extension == null)
        {
            return "Yalnızca JPG, PNG veya HEIC fotoğraf yüklenebilir.";
        }

        await gate.WaitAsync(cancel);
        try
        {
            if (Find(scan.Id)?.State == ScanState.Processing)
            {
                return "Tarama işlenirken fotoğraf eklenemez.";
            }
            if (PhotoCount(scan.Id) >= MaxPhotos)
            {
                return $"Bir taramaya en fazla {MaxPhotos} fotoğraf eklenebilir.";
            }

            // The server chooses the name; the uploaded name is never used as a path.
            Directory.CreateDirectory(OriginalsFolder(scan.Id));
            int next = Directory.EnumerateFiles(OriginalsFolder(scan.Id))
                .Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out int n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max() + 1;
            string target = Path.Combine(OriginalsFolder(scan.Id), $"{next:D4}{extension}");
            string partial = target + ".part";

            try
            {
                await using (var output = new FileStream(partial, FileMode.CreateNew))
                {
                    await output.WriteAsync(header.AsMemory(0, read), cancel);
                    await content.CopyToAsync(output, cancel);
                }
                File.Move(partial, target);
            }
            finally
            {
                File.Delete(partial); // does nothing after a successful move
            }

            Change(scan.Id, s => s with { PhotosPrepared = false });
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    // Reads the newest state, changes it and saves it, so two changes never overwrite each other.
    public Scan Change(string id, Func<Scan, Scan> change)
    {
        lock (fileLock)
        {
            Scan current = Find(id) ?? throw new InvalidOperationException("Tarama bulunamadı.");
            Scan changed = change(current);
            Update(changed);
            return changed;
        }
    }

    public void Delete(Scan scan)
    {
        lock (fileLock)
        {
            Directory.Delete(Folder(scan.Id), recursive: true);
        }
    }

    private void Update(Scan scan)
    {
        lock (fileLock)
        {
            string file = Path.Combine(Folder(scan.Id), "scan.json");
            File.WriteAllText(file + ".part", JsonSerializer.Serialize(scan, Json));
            File.Move(file + ".part", file, overwrite: true);
        }
    }
}
