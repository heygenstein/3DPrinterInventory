using System.Numerics;
using PrintInventory.Geometry;

namespace PrintInventory.Tests;

// Small closed meshes made of boxes, for the tests.
public static class TestMeshes
{
    public static Mesh Box(Vector3 min, Vector3 max) => new(BoxCorners(min, max).ToArray());

    public static Mesh Boxes(params (Vector3 Min, Vector3 Max)[] boxes) =>
        new(boxes.SelectMany(b => BoxCorners(b.Min, b.Max)).ToArray());

    // A square "upside-down pyramid" with the top cut off: bottomSide wide at z = 0,
    // topSide wide at z = height. With a wide top its sides hang over.
    public static Mesh Frustum(float bottomSide, float topSide, float height) =>
        new(HexahedronCorners(i =>
        {
            float half = ((i & 4) == 0 ? bottomSide : topSide) / 2;
            return new Vector3((i & 1) == 0 ? -half : half, (i & 2) == 0 ? -half : half, (i & 4) == 0 ? 0 : height);
        }).ToArray());

    // Twelve triangles, counter-clockwise seen from outside.
    private static IEnumerable<Vector3> BoxCorners(Vector3 min, Vector3 max) =>
        HexahedronCorners(i => new((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z));

    // Point i: bit 1 = +X side, bit 2 = +Y side, bit 4 = top.
    private static IEnumerable<Vector3> HexahedronCorners(Func<int, Vector3> P)
    {
        int[][] faces =
        [
            [0, 2, 3, 1], // bottom (-Z)
            [4, 5, 7, 6], // top (+Z)
            [0, 1, 5, 4], // front (-Y)
            [2, 6, 7, 3], // back (+Y)
            [0, 4, 6, 2], // left (-X)
            [1, 3, 7, 5]  // right (+X)
        ];
        foreach (int[] f in faces)
        {
            yield return P(f[0]); yield return P(f[1]); yield return P(f[2]);
            yield return P(f[0]); yield return P(f[2]); yield return P(f[3]);
        }
    }
}
