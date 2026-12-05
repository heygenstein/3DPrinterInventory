using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace PrintInventory.Scanning.Scans;

public record PrepareResult(int Converted, string[] Failed);

// Runs tools/meshproc/prepare_images.py: turns every original into a JPEG and reports broken files.
public class PhotoPreparer(ServerOptions options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PrepareResult> PrepareAsync(string originals, string images, CancellationToken cancel)
    {
        if (!File.Exists(options.PythonPath))
        {
            throw new InvalidOperationException("Python ortamı bulunamadı. README'deki kurulum adımını uygulayın.");
        }

        var start = new ProcessStartInfo(options.PythonPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(Path.Combine(options.ToolsFolder, "meshproc", "prepare_images.py"));
        start.ArgumentList.Add(originals);
        start.ArgumentList.Add(images);

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancel);
        Task<string> errors = process.StandardError.ReadToEndAsync(cancel);
        try
        {
            await process.WaitForExitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Fotoğraflar hazırlanamadı: {await errors}");
        }
        return JsonSerializer.Deserialize<PrepareResult>(await output, Json)!;
    }
}
