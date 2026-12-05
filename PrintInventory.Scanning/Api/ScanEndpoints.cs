using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using PrintInventory.Scanning.Scans;

namespace PrintInventory.Scanning.Api;

public record CreateScanRequest(string? Name);
public record ScaleRequest(double? LongestSideMm);
public record SendRequest(string? Name, string? Notes, double? Grams, int? Minutes);

public static class ScanEndpoints
{
    public static void MapScanEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder scans = app.MapGroup("/api/scans");

        scans.MapGet("/", (ScanStore store) => store.List());

        scans.MapPost("/", (CreateScanRequest request, ScanStore store) => store.Summarize(store.Create(request.Name)));

        scans.MapGet("/{id}", (string id, ScanStore store) =>
            store.Find(id) is { } scan ? Results.Ok(store.Summarize(scan)) : NotFound());

        // One photo per request: the phone can show progress and retry only what failed.
        scans.MapPost("/{id}/photos", async (string id, HttpRequest request, ScanStore store, CancellationToken cancel) =>
        {
            if (store.Find(id) is not { } scan)
            {
                return NotFound();
            }
            if (await ReadSingleFileAsync(request, ScanStore.MaxPhotoBytes, cancel) is not { } file)
            {
                return Error("Her istekte tek dosya gönderin (en fazla 30 MB).");
            }

            await using Stream content = file.OpenReadStream();
            string? error = await store.AddPhotoAsync(scan, file.FileName, content, file.Length, cancel);
            return error == null ? Results.Ok(store.Summarize(store.Find(id)!)) : Error(error);
        });

        scans.MapPost("/{id}/prepare", async (string id, ScanStore store, PhotoPreparer preparer, CancellationToken cancel) =>
        {
            if (store.Find(id) is null)
            {
                return NotFound();
            }
            if (store.PhotoCount(id) == 0)
            {
                return Error("Önce fotoğraf yükleyin.");
            }

            try
            {
                PrepareResult result = await preparer.PrepareAsync(store.OriginalsFolder(id), store.ImagesFolder(id), cancel);
                if (result.Failed.Length == 0)
                {
                    store.Change(id, s => s with { PhotosPrepared = true });
                }
                return Results.Ok(new
                {
                    converted = result.Converted,
                    failed = result.Failed,
                    tooFew = result.Converted < ScanStore.RecommendedMinPhotos
                });
            }
            catch (InvalidOperationException error)
            {
                return Results.Json(new { error = error.Message }, statusCode: 500);
            }
        });

        // Starts making a 3D model from the photos (in the background).
        scans.MapPost("/{id}/process", (string id, ScanStore store, ProcessingQueue queue) =>
        {
            if (store.Find(id) is not { } scan)
            {
                return NotFound();
            }
            string? error = queue.Enqueue(scan);
            return error == null ? Results.Ok(store.Summarize(store.Find(id)!)) : Error(error);
        });

        // A ready STL or OBJ made elsewhere (another scanning app, or a download).
        scans.MapPost("/{id}/model", async (string id, HttpRequest request, ScanStore store, ModelProcessor processor, CancellationToken cancel) =>
        {
            if (store.Find(id) is not { } scan)
            {
                return NotFound();
            }
            if (scan.State == ScanState.Processing)
            {
                return Error("Tarama işlenirken model yüklenemez.");
            }
            if (await ReadSingleFileAsync(request, ModelProcessor.MaxModelBytes, cancel) is not { } file
                || Path.GetExtension(file.FileName).ToLowerInvariant() is not (".stl" or ".obj"))
            {
                return Error("Tek bir .stl veya .obj dosyası seçin (en fazla 100 MB).");
            }

            try
            {
                await using Stream content = file.OpenReadStream();
                bool isObj = file.FileName.EndsWith(".obj", StringComparison.OrdinalIgnoreCase);
                Scan updated = await processor.AcceptAsync(scan, content, cancel, isObj);
                return Results.Ok(store.Summarize(updated));
            }
            catch (InvalidDataException error)
            {
                return Error(error.Message);
            }
        });

        // The real size: photos alone cannot tell how big the object is.
        scans.MapPost("/{id}/scale", async (string id, ScaleRequest request, ScanStore store, ModelProcessor processor) =>
        {
            if (store.Find(id) is not { } scan)
            {
                return NotFound();
            }
            if (scan.Model == null || !File.Exists(store.RawModelFile(id)))
            {
                return Error("Önce model hazır olmalı.");
            }
            try
            {
                Scan updated = await Task.Run(() => processor.Finish(id, request.LongestSideMm));
                return Results.Ok(store.Summarize(updated));
            }
            catch (InvalidDataException error)
            {
                return Error(error.Message);
            }
        });

        scans.MapGet("/{id}/preview.png", (string id, ScanStore store) =>
            store.Find(id) != null && File.Exists(store.PreviewFile(id))
                ? Results.File(store.PreviewFile(id), "image/png")
                : NotFound());

        scans.MapGet("/{id}/model.stl", (string id, ScanStore store) =>
            store.Find(id) is { } scan && File.Exists(store.ModelFile(id))
                ? Results.File(store.ModelFile(id), "model/stl", SafeFileName(scan.Name) + ".stl")
                : NotFound());

        scans.MapPost("/{id}/send", async (string id, SendRequest request, ScanStore store, ModelProcessor processor, CancellationToken cancel) =>
        {
            if (store.Find(id) is not { } scan)
            {
                return NotFound();
            }
            try
            {
                Scan sent = await processor.SendAsync(scan, request.Name, request.Notes, request.Grams, request.Minutes, cancel);
                return Results.Ok(store.Summarize(sent));
            }
            catch (InvalidOperationException error)
            {
                return Error(error.Message);
            }
        });

        scans.MapDelete("/{id}", (string id, ScanStore store) =>
        {
            if (store.Find(id) is not { } scan)
            {
                return NotFound();
            }
            if (scan.State == ScanState.Processing)
            {
                return Error("Tarama işlenirken silinemez.");
            }
            store.Delete(scan);
            return Results.NoContent();
        });
    }

    // Reads a form with exactly one file. Returns null when it is missing, too big or broken.
    private static async Task<IFormFile?> ReadSingleFileAsync(HttpRequest request, long maxBytes, CancellationToken cancel)
    {
        if (!request.HasFormContentType)
        {
            return null;
        }
        // Each upload has its own limit; the server cuts the connection above it.
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = maxBytes + 1024 * 1024;
        }
        try
        {
            IFormCollection form = await request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = maxBytes + 1024 * 1024 }, cancel);
            return form.Files.Count == 1 && form.Files[0].Length is > 0 and var length && length <= maxBytes ? form.Files[0] : null;
        }
        catch (Exception ex) when (ex is BadHttpRequestException or InvalidDataException)
        {
            return null;
        }
    }

    private static string SafeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return safe == "" ? "model" : safe;
    }

    private static IResult NotFound() => Results.Json(new { error = "Tarama bulunamadı." }, statusCode: 404);

    private static IResult Error(string message) => Results.Json(new { error = message }, statusCode: 400);
}
