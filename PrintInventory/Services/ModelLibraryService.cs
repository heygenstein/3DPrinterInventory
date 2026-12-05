using System.Numerics;
using PrintInventory.Data;
using PrintInventory.Geometry;

namespace PrintInventory.Services;

// Adds models to the inventory with their own copies of the files:
// the .stl goes into the Models folder, the preview picture into the Images folder.
public class ModelLibraryService
{
    private readonly ImageStorageService imageStorage = new ImageStorageService();

    // Saves the mesh (already turned the way it should be printed) and a preview, then adds the model.
    public PrintModel Add(string name, string? notes, Mesh mesh, double grams, int minutes, string? previewPngPath = null)
    {
        string stlPath = Path.Combine(AppPaths.ModelsFolder, $"{Guid.NewGuid()}.stl");
        StlFile.WriteBinary(stlPath, mesh.PlaceOnBed(), "PrintInventory");

        string imagePath;
        if (previewPngPath != null && File.Exists(previewPngPath))
        {
            imagePath = imageStorage.CopyToImagesFolder(previewPngPath);
        }
        else
        {
            imagePath = Path.Combine(AppPaths.ImagesFolder, $"{Guid.NewGuid()}.png");
            RenderPreview(mesh, Matrix4x4.Identity).SavePng(imagePath);
        }

        var model = new PrintModel
        {
            Name = name,
            Notes = notes,
            FilePath = stlPath,
            PreviewImagePath = imagePath,
            EstimatedGrams = Math.Round(grams, 1),
            EstimatedPrintTimeMinutes = minutes,
            CreatedDate = DateTime.Now
        };
        using var db = new AppDbContext();
        db.PrintModels.Add(model);
        db.SaveChanges();
        return model;
    }

    // Stores new estimates on an existing model (and a preview when it has none yet).
    public void UpdateEstimates(int modelId, double grams, int minutes, Mesh mesh, Matrix4x4 rotation)
    {
        using var db = new AppDbContext();
        PrintModel model = db.PrintModels.Find(modelId) ?? throw new InvalidOperationException($"Model with Id {modelId} was not found.");
        model.EstimatedGrams = Math.Round(grams, 1);
        model.EstimatedPrintTimeMinutes = minutes;
        if (string.IsNullOrEmpty(model.PreviewImagePath) || !File.Exists(model.PreviewImagePath))
        {
            string imagePath = Path.Combine(AppPaths.ImagesFolder, $"{Guid.NewGuid()}.png");
            RenderPreview(mesh, rotation).SavePng(imagePath);
            model.PreviewImagePath = imagePath;
        }
        db.SaveChanges();
    }

    // Without the bed, so the model fills the gallery tile.
    public static RasterImage RenderPreview(Mesh mesh, Matrix4x4 rotation) =>
        MeshRenderer.Render(mesh, rotation, new RenderOptions(480, 360, HighlightOverhangs: false));
}
