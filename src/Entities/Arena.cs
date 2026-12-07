using Brutal.Box2DApi;
using Brutal.Numerics;
using Milsim.Physics;
using Milsim.Rendering;

namespace Milsim.Entities;

/// <summary>The test range: perimeter walls plus scattered static cover. Built once at startup.</summary>
public sealed class Arena
{
    public const float HalfWidth = 24f;
    public const float HalfHeight = 16f;

    /// <summary>Direction shadows fall (sun from the top-left), metres of offset per metre of height.</summary>
    public static readonly float2 ShadowOffset = new(0.18f, -0.22f);

    public readonly CoverObstacle[] Obstacles;

    public Arena(PhysicsWorld physics)
    {
        const float t = 0.5f; // wall half-thickness
        Obstacles =
        [
            // Perimeter.
            CoverObstacle.Create(physics, new float2(0, HalfHeight + t), new float2(HalfWidth + 2 * t, t), 0, CoverKind.Wall),
            CoverObstacle.Create(physics, new float2(0, -HalfHeight - t), new float2(HalfWidth + 2 * t, t), 0, CoverKind.Wall),
            CoverObstacle.Create(physics, new float2(HalfWidth + t, 0), new float2(t, HalfHeight), 0, CoverKind.Wall),
            CoverObstacle.Create(physics, new float2(-HalfWidth - t, 0), new float2(t, HalfHeight), 0, CoverKind.Wall),

            // Building stub with a doorway.
            CoverObstacle.Create(physics, new float2(10f, 8f), new float2(4f, 0.2f), 0, CoverKind.Wall),
            CoverObstacle.Create(physics, new float2(6.2f, 5.5f), new float2(0.2f, 2.3f), 0, CoverKind.Wall),
            CoverObstacle.Create(physics, new float2(13.8f, 6.4f), new float2(0.2f, 1.4f), 0, CoverKind.Wall),

            // Cover.
            CoverObstacle.Create(physics, new float2(4f, 1.5f), new float2(1.2f, 0.3f), 0, CoverKind.Concrete),
            CoverObstacle.Create(physics, new float2(-3.5f, 3f), new float2(1.2f, 0.3f), 25, CoverKind.Concrete),
            CoverObstacle.Create(physics, new float2(-6f, -2.5f), new float2(1.4f, 0.35f), 90, CoverKind.Sandbags),
            CoverObstacle.Create(physics, new float2(2f, -4f), new float2(1.6f, 0.35f), -10, CoverKind.Sandbags),
            CoverObstacle.Create(physics, new float2(7.5f, -2f), new float2(0.6f, 0.6f), 15, CoverKind.Crate),
            CoverObstacle.Create(physics, new float2(8.6f, -1.2f), new float2(0.45f, 0.45f), 40, CoverKind.Crate),
            CoverObstacle.Create(physics, new float2(-10f, 6f), new float2(0.6f, 0.6f), 0, CoverKind.Crate),
            CoverObstacle.Create(physics, new float2(-12f, -8f), new float2(2.0f, 0.3f), -35, CoverKind.Concrete),
            CoverObstacle.Create(physics, new float2(14f, -9f), new float2(1.4f, 0.35f), 60, CoverKind.Sandbags),
        ];
    }

    /// <summary>The cover piece a raycast hit, found by comparing body handles (16 entries).</summary>
    public bool TryFindObstacle(B2Shape shape, out CoverKind kind)
    {
        var body = shape.GetBody();
        for (var i = 0; i < Obstacles.Length; i++)
        {
            if (Obstacles[i].Body == body)
            {
                kind = Obstacles[i].Kind;
                return true;
            }
        }

        kind = CoverKind.Concrete;
        return false;
    }

    public void DrawFloor(PrimitiveRenderer r, float2 viewMin, float2 viewMax, float worldPerPixel)
    {
        var min = new float2(MathF.Max(viewMin.X, -HalfWidth), MathF.Max(viewMin.Y, -HalfHeight));
        var max = new float2(MathF.Min(viewMax.X, HalfWidth), MathF.Min(viewMax.Y, HalfHeight));
        if (min.X >= max.X || min.Y >= max.Y)
            return;

        var minorWidth = worldPerPixel * 1.0f;
        var majorWidth = worldPerPixel * 2.0f;

        for (var x = MathF.Ceiling(min.X); x <= max.X; x += 1f)
        {
            var major = ((int)x % 5) == 0;
            r.Line(new float2(x, min.Y), new float2(x, max.Y), major ? majorWidth : minorWidth, major ? Palette.GridMajor : Palette.GridMinor);
        }

        for (var y = MathF.Ceiling(min.Y); y <= max.Y; y += 1f)
        {
            var major = ((int)y % 5) == 0;
            r.Line(new float2(min.X, y), new float2(max.X, y), major ? majorWidth : minorWidth, major ? Palette.GridMajor : Palette.GridMinor);
        }
    }

    public void DrawShadows(PrimitiveRenderer r)
    {
        for (var i = 0; i < Obstacles.Length; i++)
            Obstacles[i].DrawShadow(r, ShadowOffset);
    }

    public void Draw(PrimitiveRenderer r)
    {
        for (var i = 0; i < Obstacles.Length; i++)
            Obstacles[i].Draw(r);
    }
}
