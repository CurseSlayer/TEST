using Brutal.Box2DApi;
using Brutal.Numerics;

namespace Milsim.Physics;

/// <summary>
/// Owns the Box2D world. Top-down: zero gravity, bodies are moved by velocity and stopped by
/// static cover. <see cref="B2World"/>, <see cref="B2Body"/> and <see cref="B2Shape"/> are
/// value-type handles; disposing the world destroys every body and shape in it.
/// </summary>
public sealed class PhysicsWorld : IDisposable
{
    public const float TimeStep = 1f / 60f;
    public const int SubSteps = 4;

    public readonly B2World World;

    public PhysicsWorld()
    {
        // new B2WorldDef { ... } starts from B2WorldDef.Default (its parameterless ctor copies it);
        // never use default(B2WorldDef), its InternalValue would be invalid.
        World = Box2D.CreateWorld(new B2WorldDef { Gravity = float2.Zero });
    }

    public void Step() => World.Step(TimeStep, SubSteps);

    public B2Body CreateStaticBox(float2 center, float2 halfExtents, float angle, ulong category)
    {
        var body = World.CreateBody(new B2BodyDef { Type = B2BodyType.Static, Position = center, Rotation = new B2Rot(angle) });

        var shapeDef = new B2ShapeDef();
        shapeDef.Filter.CategoryBits = category;
        shapeDef.Filter.MaskBits = CollisionLayers.All;
        body.CreatePolygonShape(shapeDef, Box2D.MakeBox(halfExtents.X, halfExtents.Y));
        return body;
    }

    /// <summary>A rotation-locked, never-sleeping dynamic circle, driven by setting its velocity.</summary>
    public B2Body CreateCharacterCircle(float2 position, float radius, ulong category)
    {
        var body = World.CreateBody(
            new B2BodyDef
            {
                Type = B2BodyType.Dynamic,
                Position = position,
                FixedRotation = true,
                EnableSleep = false,
                LinearDamping = 0f,
            }
        );

        // r = 0.3 m disc has 0.283 m^2 of area; 280 kg/m^2 gives ~80 kg. Mass only matters for pushes.
        var shapeDef = new B2ShapeDef { Density = 280f };
        shapeDef.Material.Friction = 0f; // slide along cover instead of sticking to it
        shapeDef.Filter.CategoryBits = category;
        shapeDef.Filter.MaskBits = CollisionLayers.All;
        body.CreateCircleShape(shapeDef, new B2Circle { Center = float2.Zero, Radius = radius });
        return body;
    }

    /// <summary>
    /// Closest hit along a segment. <paramref name="translation"/> is end − origin, not the end point.
    /// Uses the callback-free <c>CastRayClosest</c>, so it does not allocate.
    /// </summary>
    public bool RayCast(float2 origin, float2 translation, ulong mask, out float2 point, out float2 normal, out float fraction)
    {
        var filter = B2QueryFilter.Default;
        filter.CategoryBits = CollisionLayers.Projectile;
        filter.MaskBits = mask;

        var result = World.CastRayClosest(origin, translation, filter);
        point = result.Point;
        normal = result.Normal;
        fraction = result.Fraction;
        return result.Hit;
    }

    /// <summary>As <see cref="RayCast(float2, float2, ulong, out float2, out float2, out float)"/>, also returning the shape hit.</summary>
    public bool RayCast(float2 origin, float2 translation, ulong mask, out float2 point, out float2 normal, out float fraction, out B2Shape shape)
    {
        var filter = B2QueryFilter.Default;
        filter.CategoryBits = CollisionLayers.Projectile;
        filter.MaskBits = mask;

        var result = World.CastRayClosest(origin, translation, filter);
        point = result.Point;
        normal = result.Normal;
        fraction = result.Fraction;
        shape = result.ShapeId;
        return result.Hit;
    }

    public void Dispose() => World.Dispose();
}
