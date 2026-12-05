using System.Numerics;
using PrintInventory.Geometry;
using PrintInventory.Scanning.Scans;

namespace PrintInventory.Tests;

public class RealityScanTests
{
    [Fact]
    public void An_obj_with_quads_and_relative_indices_is_read()
    {
        // A unit square as one quad (written with "v/vt/vn" and negative indices) → two triangles.
        const string obj = """
            # test
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0
            vt 0 0
            f -4/1/1 -3/1/1 -2/1/1 -1/1/1
            """;

        Mesh mesh = ObjFile.Read(new StringReader(obj));

        Assert.Equal(2, mesh.TriangleCount);
        Assert.Equal(1, mesh.SurfaceArea(), 5);
        Assert.Equal(new Vector3(1, 1, 0), mesh.Corners[2]);
    }

    [Theory]
    [InlineData("v 0 0 0\nf 1 2 3")]   // points to vertices that do not exist
    [InlineData("v 0 0 0\nv 1 0 0")]   // no faces
    [InlineData("v a b c")]
    public void Broken_obj_files_are_refused(string obj) =>
        Assert.Throws<InvalidDataException>(() => ObjFile.Read(new StringReader(obj)));

    [Fact]
    public void Without_realityscan_the_engine_explains_what_to_do()
    {
        var engine = new RealityScanEngine(@"C:\yok\RealityScan.exe");

        Assert.Contains("realityscan.com", engine.UnavailableReason);
    }

    [Fact]
    public void The_command_line_runs_headless_and_ends_with_quit()
    {
        IReadOnlyList<string> args = RealityScanEngine.BuildArguments(@"C:\scan\images", @"C:\scan\work");

        Assert.Equal("-headless", args[0]);
        Assert.Equal("-quit", args[^1]);
        Assert.Contains("appQuitOnError=true", args);
        Assert.Equal(@"C:\scan\images", args[args.ToList().IndexOf("-addFolder") + 1]);
        Assert.True(args.ToList().IndexOf("-align") < args.ToList().IndexOf("-calculateNormalModel"));
        Assert.Equal(@"C:\scan\work\model.obj", args[args.ToList().IndexOf("-exportSelectedModel") + 1]);
    }
}
