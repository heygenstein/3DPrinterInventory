using System.Numerics;
using System.Text;
using PrintInventory.Geometry;

namespace PrintInventory.Tests;

public class GeometryTests
{
    private static readonly BedSize EnderBed = new(220, 220, 270);

    [Fact]
    public void A_box_has_the_right_volume_area_and_is_closed()
    {
        Mesh box = TestMeshes.Box(Vector3.Zero, new Vector3(10, 20, 30));

        Assert.Equal(6000, box.Volume(), 3);
        Assert.Equal(2 * (200 + 300 + 600), box.SurfaceArea(), 3);
        Assert.True(new MeshTopology(box).IsWatertight());
    }

    [Fact]
    public void A_box_with_a_missing_triangle_is_not_closed()
    {
        Mesh box = TestMeshes.Box(Vector3.Zero, Vector3.One);
        var open = new Mesh(box.Corners[3..]);

        Assert.False(new MeshTopology(open).IsWatertight());
    }

    [Fact]
    public void Binary_stl_survives_a_round_trip()
    {
        Mesh box = TestMeshes.Box(new Vector3(-1, -2, -3), new Vector3(4, 5, 6));
        var stream = new MemoryStream();

        StlFile.WriteBinary(stream, box);
        stream.Position = 0;
        Mesh read = StlFile.Read(stream);

        Assert.Equal(box.Corners, read.Corners);
    }

    [Fact]
    public void Ascii_stl_is_read()
    {
        const string text = """
            solid test
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 1.5 0 0
                  vertex 0 1e1 0
                endloop
              endfacet
            endsolid test
            """;

        Mesh mesh = StlFile.Read(new MemoryStream(Encoding.ASCII.GetBytes(text)));

        Assert.Equal(1, mesh.TriangleCount);
        Assert.Equal(new Vector3(0, 10, 0), mesh.Corners[2]);
    }

    [Theory]
    [InlineData("not a model")]
    [InlineData("")]
    public void Other_files_are_refused(string content) =>
        Assert.Throws<InvalidDataException>(() => StlFile.Read(new MemoryStream(Encoding.ASCII.GetBytes(content))));

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(-1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 0, -1)]
    [InlineData(0.3, -0.5, 0.8)]
    public void The_chosen_side_ends_up_facing_the_bed(float x, float y, float z)
    {
        Vector3 down = Vector3.Normalize(new Vector3(x, y, z));

        Vector3 turned = Vector3.TransformNormal(down, OrientationFinder.RotationToBed(down));

        Assert.True(Vector3.Distance(turned, -Vector3.UnitZ) < 1e-4f, $"got {turned}");
    }

    [Fact]
    public void A_flat_plate_stays_flat()
    {
        Mesh plate = TestMeshes.Box(Vector3.Zero, new Vector3(100, 60, 4));

        OrientationResult best = OrientationFinder.Evaluate(plate, EnderBed)[0];

        Assert.Equal(4, best.Size.Z, 2);
        Assert.Equal(0, best.SupportAreaMm2, 2);
        Assert.Equal(6000, best.ContactAreaMm2, 1);
    }

    [Fact]
    public void A_shape_that_widens_upwards_is_printed_upside_down()
    {
        // 10 mm wide at the bottom, 60 mm at the top, 15 mm high: the sides hang over by ~59°.
        Mesh cup = TestMeshes.Frustum(10, 60, 15);

        IReadOnlyList<OrientationResult> results = OrientationFinder.Evaluate(cup, EnderBed);
        OrientationResult upright = results.Single(r => r.IsOriginal);

        Assert.True(upright.SupportAreaMm2 > 3000, $"upright support {upright.SupportAreaMm2}");
        Assert.Equal("Ters çevrilmiş", results[0].Description);
        Assert.Equal(0, results[0].SupportAreaMm2, 2);
        Assert.Equal(3600, results[0].ContactAreaMm2, 1);
    }

    [Fact]
    public void A_long_bar_is_turned_to_fit_the_bed()
    {
        Mesh bar = TestMeshes.Box(Vector3.Zero, new Vector3(250, 20, 10));

        OrientationResult best = OrientationFinder.Evaluate(bar, EnderBed)[0];

        Assert.True(best.FitsBed);
        Assert.NotEqual(0, best.ZTurnDegrees);
        Assert.True(best.Size.X <= 210 && best.Size.Y <= 210);
    }

    [Fact]
    public void Something_too_big_does_not_fit()
    {
        Mesh huge = TestMeshes.Box(Vector3.Zero, new Vector3(300, 300, 300));

        Assert.All(OrientationFinder.Evaluate(huge, EnderBed), r => Assert.False(r.FitsBed));
    }

    [Fact]
    public void Small_crumbs_are_removed_and_big_parts_stay()
    {
        Mesh scan = TestMeshes.Boxes(
            (Vector3.Zero, new Vector3(50, 50, 50)),                         // the object
            (new Vector3(60, 0, 0), new Vector3(100, 40, 40)),               // a second real part
            (new Vector3(-10, -10, 0), new Vector3(-9, -9, 1)));             // a crumb

        CleanResult result = MeshCleaner.RemoveSmallBodies(scan);

        Assert.Equal(1, result.RemovedBodies);
        Assert.Equal(24, result.Mesh.TriangleCount);
    }

    [Fact]
    public void Scaling_sets_the_longest_side()
    {
        Mesh box = TestMeshes.Box(Vector3.Zero, new Vector3(2, 1, 0.5f));

        Mesh scaled = MeshCleaner.ScaleLongestSide(box, 80);

        Assert.Equal(new Vector3(80, 40, 20), scaled.GetBounds().Size);
    }

    [Fact]
    public void A_solid_cube_estimate_is_in_a_sensible_range()
    {
        // 20 mm calibration cube, 20 % infill, PLA: slicers say about 7-9 g and 35-60 minutes.
        Mesh cube = TestMeshes.Box(Vector3.Zero, new Vector3(20, 20, 20));
        OrientationResult o = OrientationFinder.Evaluate(cube, EnderBed)[0];
        var p = new PrintParameters(0.2, 2, 4, 20, 50, Support: false, DensityGPerCm3: 1.24);

        PrintEstimate estimate = PrintEstimator.Estimate(cube.Volume(), o, p);

        Assert.InRange(estimate.Grams, 4, 10);
        Assert.InRange(estimate.Minutes, 20, 70);
    }

    [Fact]
    public void The_renderer_makes_a_valid_png_and_draws_the_model()
    {
        Mesh cube = TestMeshes.Box(Vector3.Zero, new Vector3(20, 20, 20));

        RasterImage image = MeshRenderer.Render(cube, Matrix4x4.Identity, new RenderOptions(64, 48, Bed: EnderBed));
        var png = new MemoryStream();
        image.SavePng(png);

        byte[] bytes = png.ToArray();
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], bytes[..4]);
        Assert.Contains(image.Pixels, p => p != new RenderOptions(1, 1).BackgroundColor);
    }
}
