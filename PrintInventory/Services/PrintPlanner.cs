using PrintInventory.Data;
using PrintInventory.Geometry;

namespace PrintInventory.Services;

// What we learned from an STL file. Made once per file (it can take a few seconds).
public sealed class ModelAnalysis
{
    public required string SourcePath { get; init; }
    public required Mesh Mesh { get; init; }
    public required double VolumeMm3 { get; init; }
    public required double SurfaceAreaMm2 { get; init; }
    public required bool IsWatertight { get; init; }
    public required int BodyCount { get; init; }
    public required Printer Printer { get; init; }
    public required IReadOnlyList<OrientationResult> Orientations { get; init; } // best first

    public BedSize Bed => PrintPlanner.BedOf(Printer);

    public static ModelAnalysis Load(string stlPath, Printer printer)
    {
        Mesh mesh = StlFile.Read(stlPath);
        var topology = new MeshTopology(mesh);
        topology.FindBodies(out int bodies);
        return new ModelAnalysis
        {
            SourcePath = stlPath,
            Mesh = mesh,
            VolumeMm3 = mesh.Volume(),
            SurfaceAreaMm2 = mesh.SurfaceArea(),
            IsWatertight = topology.IsWatertight(),
            BodyCount = bodies,
            Printer = printer,
            Orientations = OrientationFinder.Evaluate(mesh, PrintPlanner.BedOf(printer))
        };
    }
}

// The filament to print with: a real spool, or only a material.
public sealed record FilamentSource(FilamentMaterial Material, Filament? Filament, SpoolStatus? Spool);

// One spool with how well it suits this print.
public sealed record SpoolOption(SpoolStatus Spool, int Rank, bool HasEnough, double NeededGrams, string Reason);

public sealed record PrintPlan(
    OrientationResult Orientation,
    FilamentSource Filament,
    SlicerRecommendation Slicer,
    PrintEstimate Estimate,
    decimal? Cost,
    bool NeedsSupport,
    bool NeedsBrim,
    List<string> Notes);

// Puts the pieces together: the model's shape, the purpose of the part, the spools on the rack
// and the printer → how to print it. All numbers are estimates, the slicer has the last word.
public class PrintPlanner
{
    private const double SupportNeededMm2 = 30;    // smaller overhangs bridge without support
    private const double GramsSafetyFactor = 1.1;  // estimate error, purge and skirt
    private const double GramsSafetyExtra = 5;

    private readonly SlicerSettingsService slicer = new SlicerSettingsService();
    private readonly PrintJobService printJobService = new PrintJobService();

    public static BedSize BedOf(Printer printer) =>
        printer.BuildVolumeXMm > 0 && printer.BuildVolumeYMm > 0 && printer.BuildVolumeZMm > 0
            ? new BedSize(printer.BuildVolumeXMm, printer.BuildVolumeYMm, printer.BuildVolumeZMm)
            : new BedSize(220, 220, 270);

    public static bool SuggestSupport(OrientationResult orientation) => orientation.SupportAreaMm2 > SupportNeededMm2;

    // A small or narrow base, or a material that warps, gets a brim.
    public static bool SuggestBrim(OrientationResult orientation, FilamentMaterial material)
    {
        if (material is FilamentMaterial.ABS or FilamentMaterial.ASA)
        {
            return true;
        }
        double contact = orientation.ContactAreaMm2;
        return contact < 150 || orientation.Size.Z > 3 * Math.Sqrt(Math.Max(contact, 1));
    }

    public PrintPlan Plan(ModelAnalysis model, OrientationResult orientation, PrintPurpose purpose,
        FilamentSource source, bool needsSupport, bool needsBrim)
    {
        SlicerRecommendation recommendation = slicer.Recommend(source.Material, source.Filament, purpose, needsSupport, needsBrim);
        PrintEstimate estimate = Estimate(model.VolumeMm3, orientation, recommendation, needsSupport,
            source.Filament?.DensityGPerCm3 ?? DefaultDensity(source.Material));

        decimal? cost = source.Spool != null ? printJobService.CalculateCost(source.Spool.Spool, estimate.Grams) : null;
        var notes = new List<string>();

        if (!orientation.FitsBed)
        {
            notes.Add($"Model {model.Printer.Name} tablasına ({model.Bed.X:0}×{model.Bed.Y:0}×{model.Bed.Z:0} mm) sığmıyor. " +
                      "Dilimleyicide küçültün veya parçalara bölün.");
        }
        else if (orientation.ZTurnDegrees != 0)
        {
            notes.Add($"Tablaya sığması için {orientation.ZTurnDegrees:0}° çapraz döndürüldü.");
        }
        if (!orientation.IsOriginal)
        {
            notes.Add("Yön dosyadakinden farklı: \"Döndürülmüş STL'yi kaydet\" ile kaydedip o dosyayı dilimleyin.");
        }
        if (needsSupport)
        {
            notes.Add($"Sarkan yüzey yaklaşık {orientation.SupportAreaMm2 / 100:0.#} cm²; destek açık.");
        }
        if (!model.IsWatertight)
        {
            notes.Add("Modelin yüzeyinde delikler var: gram ve süre tahmini kaba. Dilimleyici çoğu zaman yine basar.");
        }
        if (model.BodyCount > 1)
        {
            notes.Add($"Dosyada {model.BodyCount} ayrı parça var.");
        }
        if (source.Spool != null)
        {
            double needed = estimate.Grams * GramsSafetyFactor + GramsSafetyExtra;
            if (source.Spool.RemainingGrams < needed)
            {
                notes.Add($"Bu makarada {source.Spool.RemainingGrams:0} g kaldı, yaklaşık {needed:0} g gerekiyor. Baskı yarıda kalabilir.");
            }
        }

        return new PrintPlan(orientation, source, recommendation, estimate, cost, needsSupport, needsBrim, notes);
    }

    // Orders the active spools for this print: suitable material first, then spools that have
    // enough left; among equal ones the spool with the least left, so nearly empty spools get used up.
    public List<SpoolOption> RankSpools(ModelAnalysis model, OrientationResult orientation, PrintPurpose purpose,
        IEnumerable<SpoolStatus> spools, bool needsSupport)
    {
        var options = new List<SpoolOption>();
        foreach (SpoolStatus spool in spools)
        {
            Filament filament = spool.Spool.Filament;
            SlicerRecommendation recommendation = slicer.Recommend(filament.Material, filament, purpose, needsSupport,
                SuggestBrim(orientation, filament.Material));
            double grams = Estimate(model.VolumeMm3, orientation, recommendation, needsSupport, filament.DensityGPerCm3).Grams;
            double needed = grams * GramsSafetyFactor + GramsSafetyExtra;
            bool hasEnough = spool.RemainingGrams >= needed;
            (int materialRank, string materialReason) = MaterialFit(filament.Material, purpose);

            string reason = hasEnough
                ? $"{materialReason}; yaklaşık {needed:0} g gerekiyor, {spool.RemainingGrams:0} g var."
                : $"Yetmez: yaklaşık {needed:0} g gerekiyor, {Math.Max(0, spool.RemainingGrams):0} g kaldı.";
            options.Add(new SpoolOption(spool, materialRank + (hasEnough ? 0 : 10), hasEnough, needed, reason));
        }
        return options
            .OrderBy(o => o.Rank)
            .ThenBy(o => o.HasEnough ? o.Spool.RemainingGrams : -o.Spool.RemainingGrams)
            .ToList();
    }

    // Default parameters, for a model that comes from the phone without grams or time.
    public PrintEstimate QuickEstimate(ModelAnalysis model, FilamentMaterial material, double density)
    {
        OrientationResult best = model.Orientations[0];
        SlicerRecommendation recommendation = slicer.Recommend(material, null, PrintPurpose.Decorative,
            SuggestSupport(best), SuggestBrim(best, material));
        return Estimate(model.VolumeMm3, best, recommendation, SuggestSupport(best), density);
    }

    // 0 = the best material for the purpose. The Ender-3 S1 is open (no enclosure), so ABS/ASA rank lower.
    private static (int Rank, string Reason) MaterialFit(FilamentMaterial material, PrintPurpose purpose)
    {
        switch (purpose)
        {
            case PrintPurpose.Strong:
                return material switch
                {
                    FilamentMaterial.PETG => (0, "PETG dayanıklı ve kolay basılır"),
                    FilamentMaterial.ASA or FilamentMaterial.ABS => (1, "Dayanıklı ama kapalı kabin ister"),
                    FilamentMaterial.PLA => (2, "PLA sert ama kırılgan; yük az ise yeter"),
                    FilamentMaterial.TPU => (3, "TPU esnek, yük taşıyan sert parça için uygun değil"),
                    _ => (3, "Malzeme bilinmiyor")
                };
            case PrintPurpose.Flexible:
                return material == FilamentMaterial.TPU
                    ? (0, "Esnek parça için TPU gerekir")
                    : (4, "Esnek değil; esnek parça için TPU gerekir");
            default: // Decorative, Detail, Draft
                return material switch
                {
                    FilamentMaterial.PLA => (0, "PLA en kolay ve en temiz basan malzeme"),
                    FilamentMaterial.PETG => (1, "PETG olur ama ince detayda iplik yapabilir"),
                    FilamentMaterial.ASA or FilamentMaterial.ABS => (2, "Kapalı kabin ister, gereksiz zahmet"),
                    FilamentMaterial.TPU => (4, "TPU yavaş ve zor basılır"),
                    _ => (3, "Malzeme bilinmiyor")
                };
        }
    }

    private static PrintEstimate Estimate(double volume, OrientationResult orientation, SlicerRecommendation recommendation,
        bool needsSupport, double density)
    {
        var parameters = new PrintParameters(
            LayerHeightMm: Convert.ToDouble(Value(recommendation, "layer_height")),
            WallCount: Convert.ToInt32(Value(recommendation, "wall_line_count")),
            TopBottomLayers: Convert.ToInt32(Value(recommendation, "top_layers")),
            InfillPercent: Convert.ToInt32(Value(recommendation, "infill_sparse_density")),
            SpeedMmS: Convert.ToDouble(Value(recommendation, "speed_print")),
            Support: needsSupport,
            DensityGPerCm3: density > 0 ? density : 1.24);
        return PrintEstimator.Estimate(volume, orientation, parameters);
    }

    private static object Value(SlicerRecommendation recommendation, string key) =>
        recommendation.Settings.First(s => s.Key == key).Value;

    public static double DefaultDensity(FilamentMaterial material) => material switch
    {
        FilamentMaterial.PETG => 1.27,
        FilamentMaterial.ABS => 1.04,
        FilamentMaterial.ASA => 1.07,
        FilamentMaterial.TPU => 1.21,
        _ => 1.24
    };
}
