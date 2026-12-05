namespace PrintInventory.Geometry;

// The slicer values that change how much material and time a print takes.
public sealed record PrintParameters(
    double LayerHeightMm,
    int WallCount,
    int TopBottomLayers,
    int InfillPercent,
    double SpeedMmS,
    bool Support,
    double DensityGPerCm3,
    double LineWidthMm = 0.4,
    double FilamentDiameterMm = 1.75);

public sealed record PrintEstimate(double Grams, int Minutes, double FilamentMeters, double ExtrudedVolumeMm3);

// A rough estimate without slicing: walls and top/bottom from the surface, infill from the
// inside volume, support from the space under the overhangs. Expect ±30 %; the slicer knows better.
public static class PrintEstimator
{
    private const double SupportDensity = 0.15;   // support is mostly air
    private const double OverlapFactor = 1.15;    // slicers overlap lines and add infill walls
    private const double MotionOverhead = 1.35;   // acceleration, travel moves, retraction
    private const double SecondsPerLayer = 1.5;   // layer change
    private const double FirstLayerSeconds = 60;  // slow first layer and heating up is not counted

    public static PrintEstimate Estimate(double volumeMm3, OrientationResult orientation, PrintParameters p)
    {
        double wallThickness = p.WallCount * p.LineWidthMm;
        double topBottomThickness = p.TopBottomLayers * p.LayerHeightMm;

        double shell = orientation.SideAreaMm2 * wallThickness + orientation.HorizontalAreaMm2 * topBottomThickness;
        shell = Math.Min(shell, volumeMm3); // a thin part is solid
        double infill = (volumeMm3 - shell) * p.InfillPercent / 100.0;
        double support = p.Support ? orientation.SupportVolumeMm3 * SupportDensity : 0;
        double extruded = (shell + infill) * OverlapFactor + support;

        double grams = extruded / 1000.0 * p.DensityGPerCm3;
        double filamentArea = Math.PI * Math.Pow(p.FilamentDiameterMm / 2, 2);
        double meters = extruded / filamentArea / 1000.0;

        double flowMm3PerSecond = p.SpeedMmS * p.LayerHeightMm * p.LineWidthMm;
        double layers = Math.Ceiling(orientation.Size.Z / p.LayerHeightMm);
        double seconds = extruded / flowMm3PerSecond * MotionOverhead + layers * SecondsPerLayer + FirstLayerSeconds;

        return new PrintEstimate(grams, (int)Math.Ceiling(seconds / 60), meters, extruded);
    }
}
