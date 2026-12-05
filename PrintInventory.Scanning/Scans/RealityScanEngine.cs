using System.Diagnostics;
using PrintInventory.Geometry;

namespace PrintInventory.Scanning.Scans;

// Runs RealityScan (Epic Games) from the command line, without its window (-headless):
// photos → align → largest part → model → simplify → OBJ → our own STL.
// RealityScan's documented export examples are OBJ, so we convert to STL ourselves.
// Commands: https://dev.epicgames.com/documentation/en-us/realityscan/command-line-operations
public sealed class RealityScanEngine(string? executablePath = null) : IReconstructionEngine
{
    public const int TargetTriangles = 300_000;                    // enough detail, STL stays ~15 MB
    private static readonly TimeSpan MaxDuration = TimeSpan.FromHours(4);

    public string Name => "RealityScan";

    // Looked up every time, so installing RealityScan works without restarting the app.
    public string? ExecutablePath => executablePath ?? FindExecutable();

    public string? UnavailableReason => ExecutablePath is string path && File.Exists(path)
        ? null
        : "RealityScan bu bilgisayarda bulunamadı. realityscan.com/download adresinden kurun, bir kez açıp " +
          "Epic hesabıyla giriş yapın. O zamana kadar başka bir uygulamada oluşturduğunuz STL veya OBJ dosyasını \"STL / OBJ yükle\" ile ekleyebilirsiniz.";

    // The usual install folders: C:\Program Files\Epic Games\RealityScan*\RealityScan.exe
    public static string? FindExecutable()
    {
        string epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Epic Games");
        if (!Directory.Exists(epic))
        {
            return null;
        }
        return Directory.GetDirectories(epic, "RealityScan*")
            .OrderByDescending(folder => folder, StringComparer.OrdinalIgnoreCase) // newest version name first
            .Select(folder => Path.Combine(folder, "RealityScan.exe"))
            .FirstOrDefault(File.Exists);
    }

    // The command line, in the order RealityScan runs the commands.
    public static IReadOnlyList<string> BuildArguments(string imagesFolder, string workFolder)
    {
        return
        [
            "-headless",
            "-silent", workFolder,                       // no warning dialogs; crash reports go here
            "-set", "appQuitOnError=true",               // on error: quit with the error code
            "-stdConsole",
            "-newScene",
            "-addFolder", imagesFolder,
            "-align",
            "-selectMaximalComponent",                   // the biggest group of aligned photos
            "-setReconstructionRegionAuto",
            "-calculateNormalModel",
            "-simplify", TargetTriangles.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "-exportSelectedModel", Path.Combine(workFolder, "model.obj"),
            "-save", Path.Combine(workFolder, "project.rsproj"),
            "-quit"
        ];
    }

    public async Task<string> ReconstructAsync(string imagesFolder, string workFolder, CancellationToken cancel)
    {
        string exe = ExecutablePath is string path && File.Exists(path)
            ? path
            : throw new InvalidOperationException(UnavailableReason);

        string obj = Path.Combine(workFolder, "model.obj");
        File.Delete(obj);

        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workFolder
        };
        foreach (string argument in BuildArguments(imagesFolder, workFolder))
        {
            start.ArgumentList.Add(argument);
        }

        string logFile = Path.Combine(workFolder, "realityscan.log");
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("RealityScan başlatılamadı.");
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancel);
        Task<string> errors = process.StandardError.ReadToEndAsync(cancel);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(MaxDuration);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            if (cancel.IsCancellationRequested)
            {
                throw;
            }
            throw new InvalidOperationException($"RealityScan {MaxDuration.TotalHours:0} saatte bitmedi ve durduruldu.");
        }

        string log = await output + await errors;
        await File.WriteAllTextAsync(logFile, log, CancellationToken.None);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"RealityScan hata verdi (kod {process.ExitCode}). Fotoğraflar hizalanamamış olabilir: daha çok ve " +
                "birbiriyle örtüşen fotoğraf çekin. Ayrıntı: " + logFile);
        }
        if (!File.Exists(obj))
        {
            throw new InvalidOperationException(
                "RealityScan bitti ama model dosyası oluşmadı. RealityScan'i bir kez açıp giriş yaptığınızdan emin olun. Ayrıntı: " + logFile);
        }

        string stl = Path.Combine(workFolder, "model.stl");
        await Task.Run(() => StlFile.WriteBinary(stl, ObjFile.Read(obj), "RealityScan"), cancel);
        return stl;
    }
}
