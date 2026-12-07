using Brutal.Numerics;
using Milsim.Core;
using Milsim.Entities;

namespace Milsim.Rendering.PostFx;

/// <summary>
/// Builds the occlusion geometry for the line-of-sight mask. For every cover box, each edge that
/// faces away from the eye is extruded away from the eye to a long distance. The union of those
/// quads is exactly the area hidden behind the box, and the box's own top stays visible (you see
/// the wall, not what is behind it).
/// </summary>
public static class LineOfSight
{
    private const float Extrude = 80f;

    public static void DrawOccluders(PrimitiveRenderer r, float2 eye, CoverObstacle[] obstacles)
    {
        var black = new float4(0f, 0f, 0f, 1f);
        Span<float2> corners = stackalloc float2[4];

        foreach (ref readonly var o in obstacles.AsSpan())
        {
            // Corners counter-clockwise, so each edge's outward normal is Right(edge).
            corners[0] = o.Center + MathX.Rotate(new float2(-o.HalfExtents.X, -o.HalfExtents.Y), o.Rotation);
            corners[1] = o.Center + MathX.Rotate(new float2(o.HalfExtents.X, -o.HalfExtents.Y), o.Rotation);
            corners[2] = o.Center + MathX.Rotate(new float2(o.HalfExtents.X, o.HalfExtents.Y), o.Rotation);
            corners[3] = o.Center + MathX.Rotate(new float2(-o.HalfExtents.X, o.HalfExtents.Y), o.Rotation);

            for (var i = 0; i < 4; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) & 3];
                var normal = MathX.Right(b - a);
                if (float2.Dot(normal, (a + b) * 0.5f - eye) <= 0f)
                    continue; // faces the eye: not a shadow-casting edge

                var farA = a + float2.NormalizeOrZero(a - eye) * Extrude;
                var farB = b + float2.NormalizeOrZero(b - eye) * Extrude;
                r.Quad(a, b, farB, farA, black);
            }
        }
    }
}
