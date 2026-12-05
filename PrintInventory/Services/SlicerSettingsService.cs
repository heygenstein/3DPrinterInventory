using PrintInventory.Data;

namespace PrintInventory.Services;

// What the part is for. It decides layer height, walls and infill.
public enum PrintPurpose
{
    Decorative,
    Strong,
    Detail,
    Draft,
    Flexible
}

// One slicer setting.
//   Key      the name Creality Slicer (Cura) uses, e.g. "material_print_temperature"
//   IsGlobal true = belongs to the printer, false = belongs to the extruder
//   Value    number (int/double), bool or text
//   Label    Turkish name for the screen; null = written to the profile but not shown
public record SlicerSetting(string Key, bool IsGlobal, object Value, string? Label = null, string Unit = "");

public record SlicerRecommendation(List<SlicerSetting> Settings, List<string> Warnings);

// Picks slicer settings for a Creality Ender-3 S1 with a 0.4 mm nozzle.
// These are general starting values, not values measured on this printer.
public class SlicerSettingsService
{
    private const int MaxNozzleTempC = 260; // Ender-3 S1 hotend limit
    private const int MaxBedTempC = 100;    // Ender-3 S1 bed limit

    private record MaterialProfile(
        int NozzleTempC, int BedTempC, int FanPercent, int SpeedMmS,
        double RetractionMm, int RetractionSpeedMmS);

    private record PurposeProfile(
        double LayerHeightMm, int WallCount, int TopBottomLayers, int InfillPercent,
        string InfillPattern, double SpeedFactor);

    // filament can be null: then only the material is known, no temperatures from the spool label.
    public SlicerRecommendation Recommend(
        FilamentMaterial material, Filament? filament, PrintPurpose purpose, bool needsSupport, bool needsBrim)
    {
        MaterialProfile m = ForMaterial(material);
        PurposeProfile p = ForPurpose(purpose);
        var warnings = new List<string>();

        int nozzle = filament?.RecommendedNozzleTempC ?? m.NozzleTempC;
        int bed = filament?.RecommendedBedTempC ?? m.BedTempC;
        if (nozzle > MaxNozzleTempC)
        {
            warnings.Add($"Nozzle {nozzle} °C yazıcının sınırını aşıyor; {MaxNozzleTempC} °C kullanıldı.");
            nozzle = MaxNozzleTempC;
        }
        if (bed > MaxBedTempC)
        {
            warnings.Add($"Tabla {bed} °C yazıcının sınırını aşıyor; {MaxBedTempC} °C kullanıldı.");
            bed = MaxBedTempC;
        }

        int speed = (int)Math.Round(m.SpeedMmS * p.SpeedFactor);
        if (material == FilamentMaterial.TPU)
        {
            speed = Math.Min(speed, 30); // soft filament jams when pushed fast
        }

        double topBottomMm = Math.Round(p.LayerHeightMm * p.TopBottomLayers, 2);
        bool fanOn = m.FanPercent > 0;

        var settings = new List<SlicerSetting>
        {
            new("material_print_temperature", false, nozzle, "Nozzle sıcaklığı", "°C"),
            new("material_print_temperature_layer_0", false, nozzle),
            new("material_bed_temperature", true, bed, "Tabla sıcaklığı", "°C"),
            new("material_bed_temperature_layer_0", true, bed),
            new("cool_fan_enabled", false, fanOn),
            new("cool_fan_speed", false, m.FanPercent, "Fan", "%"),
            new("layer_height", true, p.LayerHeightMm, "Katman yüksekliği", "mm"),
            new("layer_height_0", true, 0.2),
            new("wall_line_count", false, p.WallCount, "Duvar sayısı"),
            new("wall_thickness", false, Math.Round(p.WallCount * 0.4, 1), "Duvar kalınlığı", "mm"),
            new("top_layers", false, p.TopBottomLayers, "Üst katman sayısı"),
            new("bottom_layers", false, p.TopBottomLayers, "Alt katman sayısı"),
            new("top_bottom_thickness", false, topBottomMm),
            new("infill_sparse_density", false, p.InfillPercent, "Dolgu", "%"),
            new("infill_pattern", false, p.InfillPattern, "Dolgu deseni"),
            new("speed_print", false, speed, "Baskı hızı", "mm/s"),
            new("speed_layer_0", false, Math.Min(20, speed), "İlk katman hızı", "mm/s"),
            new("retraction_enable", false, true),
            new("retraction_amount", false, m.RetractionMm, "Geri çekme", "mm"),
            new("retraction_speed", false, m.RetractionSpeedMmS, "Geri çekme hızı", "mm/s"),
            new("support_enable", true, needsSupport, "Destek"),
            new("adhesion_type", true, needsBrim ? "brim" : "skirt", "Tabla tutunması")
        };

        AddMaterialWarnings(material, warnings);
        if (filament?.DiameterMm is double diameter && Math.Abs(diameter - 1.75) > 0.1)
        {
            warnings.Add($"Bu filament {diameter} mm; Ender-3 S1 1,75 mm filament kullanır.");
        }

        return new SlicerRecommendation(settings, warnings);
    }

    private static MaterialProfile ForMaterial(FilamentMaterial material)
    {
        switch (material)
        {
            case FilamentMaterial.PETG: return new MaterialProfile(235, 75, 40, 40, 1.0, 35);
            case FilamentMaterial.ABS: return new MaterialProfile(245, 100, 0, 45, 0.8, 40);
            case FilamentMaterial.ASA: return new MaterialProfile(250, 100, 10, 45, 0.8, 40);
            case FilamentMaterial.TPU: return new MaterialProfile(225, 50, 50, 25, 0.5, 25);
            default: return new MaterialProfile(205, 60, 100, 50, 0.8, 40); // PLA and Other
        }
    }

    private static PurposeProfile ForPurpose(PrintPurpose purpose)
    {
        switch (purpose)
        {
            case PrintPurpose.Strong: return new PurposeProfile(0.2, 4, 5, 35, "gyroid", 0.9);
            case PrintPurpose.Detail: return new PurposeProfile(0.12, 3, 6, 15, "grid", 0.8);
            case PrintPurpose.Draft: return new PurposeProfile(0.28, 2, 3, 10, "lines", 1.2);
            case PrintPurpose.Flexible: return new PurposeProfile(0.2, 3, 4, 15, "gyroid", 1.0);
            default: return new PurposeProfile(0.2, 2, 4, 12, "grid", 1.0); // Decorative
        }
    }

    private static void AddMaterialWarnings(FilamentMaterial material, List<string> warnings)
    {
        switch (material)
        {
            case FilamentMaterial.PETG:
                warnings.Add("PETG nemliyse iplik yapar; filamenti kuru sakla.");
                break;
            case FilamentMaterial.ABS:
            case FilamentMaterial.ASA:
                warnings.Add("ABS/ASA için kapalı kabin gerekir, yoksa parça kalkar veya çatlar. Odayı havalandır.");
                break;
            case FilamentMaterial.TPU:
                warnings.Add("TPU'yu yavaş bas ve makaranın serbest döndüğünden emin ol.");
                break;
            case FilamentMaterial.Other:
                warnings.Add("Malzeme bilinmiyor; PLA değerleri kullanıldı. Makara etiketine bak.");
                break;
        }
    }
}
