namespace PrintInventory.Scanning.Scans;

// A photogrammetry program that turns photos into a 3D model.
// Kept behind this interface so the program can be swapped (RealityScan, Meshroom, ...).
public interface IReconstructionEngine
{
    string Name { get; }

    // null when the engine can run; otherwise a Turkish explanation for the user.
    string? UnavailableReason { get; }

    // Makes a model from the JPEG files in imagesFolder; may use workFolder for its own files.
    // Returns the path of the STL file it made.
    Task<string> ReconstructAsync(string imagesFolder, string workFolder, CancellationToken cancel);
}

// Used until a photogrammetry engine is installed and checked on this PC.
public sealed class NoReconstructionEngine : IReconstructionEngine
{
    public string Name => "Yok";

    public string? UnavailableReason =>
        "Fotoğraftan 3D model üreten program (fotogrametri motoru) bu bilgisayarda henüz kurulu değil. " +
        "Şimdilik başka bir uygulamada oluşturduğunuz STL veya OBJ dosyasını \"STL / OBJ yükle\" ile ekleyebilirsiniz.";

    public Task<string> ReconstructAsync(string imagesFolder, string workFolder, CancellationToken cancel) =>
        throw new InvalidOperationException(UnavailableReason);
}
