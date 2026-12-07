namespace Milsim.Physics;

/// <summary>Box2D category bits (<c>B2Filter.CategoryBits</c> / <c>B2QueryFilter.MaskBits</c>).</summary>
public static class CollisionLayers
{
    public const ulong World = 1ul << 0; // static cover and walls
    public const ulong Player = 1ul << 1;
    public const ulong Projectile = 1ul << 2; // ray queries "are" projectiles

    public const ulong All = ulong.MaxValue;

    /// <summary>What a bullet / aim ray hits.</summary>
    public const ulong BulletMask = World;
}
