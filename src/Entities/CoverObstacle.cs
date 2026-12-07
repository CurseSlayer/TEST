using Brutal.Box2DApi;
using Brutal.Numerics;
using Milsim.Core;
using Milsim.Physics;
using Milsim.Rendering;

namespace Milsim.Entities;

public enum CoverKind : byte
{
    Concrete,
    Sandbags,
    Crate,
    Wall,
}

/// <summary>A static box of hard cover: one Box2D static body plus its visual description.</summary>
public struct CoverObstacle
{
    public B2Body Body;
    public float2 Center;
    public float2 HalfExtents;
    public float2 Rotation; // (cos, sin) of the box angle
    public CoverKind Kind;

    public static CoverObstacle Create(PhysicsWorld physics, float2 center, float2 halfExtents, float angleDegrees, CoverKind kind)
    {
        var angle = angleDegrees * MathX.Deg;
        return new CoverObstacle
        {
            Body = physics.CreateStaticBox(center, halfExtents, angle, CollisionLayers.World),
            Center = center,
            HalfExtents = halfExtents,
            Rotation = MathX.Dir(angle),
            Kind = kind,
        };
    }

    public readonly void DrawShadow(PrimitiveRenderer r, float2 shadowOffset)
    {
        var height = Kind switch
        {
            CoverKind.Wall => 2.5f,
            CoverKind.Concrete => 1.0f,
            CoverKind.Crate => 1.1f,
            _ => 0.7f,
        };
        r.Rect(Center + shadowOffset * height, HalfExtents.X, HalfExtents.Y, Rotation, Palette.Shadow);
    }

    public readonly void Draw(PrimitiveRenderer r)
    {
        const float outline = 0.03f;
        r.Rect(Center, HalfExtents.X + outline, HalfExtents.Y + outline, Rotation, Palette.Outline);

        switch (Kind)
        {
            case CoverKind.Concrete:
                r.Rect(Center, HalfExtents.X, HalfExtents.Y, Rotation, Palette.Concrete);
                // Jersey barrier: narrower raised top.
                r.Rect(Center, HalfExtents.X - 0.05f, HalfExtents.Y * 0.45f, Rotation, Palette.ConcreteTop);
                break;

            case CoverKind.Sandbags:
            {
                r.Rect(Center, HalfExtents.X, HalfExtents.Y, Rotation, Palette.SandbagSeam);
                // A row of bags along the long axis.
                var alongX = HalfExtents.X >= HalfExtents.Y;
                var axis = alongX ? Rotation : MathX.Left(Rotation);
                var halfLength = alongX ? HalfExtents.X : HalfExtents.Y;
                var halfWidth = alongX ? HalfExtents.Y : HalfExtents.X;
                var bags = Math.Max(1, (int)MathF.Round(halfLength * 2f / 0.55f));
                var bagHalf = halfLength / bags;
                for (var i = 0; i < bags; i++)
                {
                    var c = Center + axis * (-halfLength + bagHalf * (2 * i + 1));
                    r.Ellipse(c, bagHalf * 0.98f, halfWidth * 0.95f, axis, Palette.Sandbag);
                }
                break;
            }

            case CoverKind.Crate:
                r.Rect(Center, HalfExtents.X, HalfExtents.Y, Rotation, Palette.Crate);
                r.Rect(Center, HalfExtents.X - 0.08f, HalfExtents.Y - 0.08f, Rotation, Palette.CrateTop);
                var d1 = MathX.Rotate(HalfExtents - new float2(0.08f), Rotation);
                var d2 = MathX.Rotate(new float2(HalfExtents.X - 0.08f, -(HalfExtents.Y - 0.08f)), Rotation);
                r.Line(Center - d1, Center + d1, 0.05f, Palette.Crate);
                r.Line(Center - d2, Center + d2, 0.05f, Palette.Crate);
                break;

            default:
                r.Rect(Center, HalfExtents.X, HalfExtents.Y, Rotation, Palette.Wall);
                r.Rect(Center, HalfExtents.X - 0.06f, HalfExtents.Y - 0.06f, Rotation, Palette.WallTop);
                break;
        }
    }
}
