using Brutal.Numerics;

namespace Milsim.Core;

/// <summary>
/// Analytic two-bone IK (law of cosines) solved in 2.5D: every joint carries a height (Z, metres
/// above the ground) and the chain bends in the plane chosen by a pole direction. The renderer
/// draws the XY projection, which is what makes limbs foreshorten correctly from a top-down view
/// instead of sticking out like a flat 2D puppet.
/// </summary>
public static class TwoBoneIk
{
    /// <summary>
    /// Solves a chain root → joint → end.
    /// </summary>
    /// <param name="root">Shoulder / hip.</param>
    /// <param name="target">Desired wrist / ankle.</param>
    /// <param name="upper">Upper bone length.</param>
    /// <param name="lower">Lower bone length.</param>
    /// <param name="pole">Direction the middle joint (elbow / knee) should bend towards.</param>
    /// <param name="reached">The end effector actually reached (target clamped to the reachable range).</param>
    /// <returns>The middle joint position.</returns>
    public static float3 Solve(float3 root, float3 target, float upper, float lower, float3 pole, out float3 reached)
    {
        var delta = target - root;
        var distance = delta.Length();

        float3 axis;
        if (distance > 1e-5f)
        {
            axis = delta * (1f / distance);
        }
        else
        {
            // Degenerate: target sits on the root. Fall back to the pole's horizontal direction.
            var horizontal = new float3(pole.X, pole.Y, 0f);
            var horizontalLength = horizontal.Length();
            axis = horizontalLength > 1e-5f ? horizontal * (1f / horizontalLength) : new float3(1f, 0f, 0f);
        }

        // Too close / too far: clamp so acos/sqrt inputs stay valid and the chain never snaps straight.
        var clamped = Math.Clamp(distance, MathF.Abs(upper - lower) + 1e-3f, (upper + lower) * 0.9999f);
        reached = root + axis * clamped;

        var cosRoot = Math.Clamp(
            (upper * upper + clamped * clamped - lower * lower) / (2f * upper * clamped),
            -1f,
            1f
        );
        var sinRoot = MathF.Sqrt(MathF.Max(0f, 1f - cosRoot * cosRoot));

        // Gram-Schmidt: the bend direction is the pole with its component along the chain removed.
        var bend = pole - axis * float3.Dot(pole, axis);
        var bendLength = bend.Length();
        if (bendLength < 1e-4f)
        {
            bend = new float3(-axis.Y, axis.X, 0f);
            bendLength = bend.Length();
            bend = bendLength > 1e-4f ? bend * (1f / bendLength) : new float3(1f, 0f, 0f);
        }
        else
        {
            bend *= 1f / bendLength;
        }

        return root + axis * (upper * cosRoot) + bend * (upper * sinRoot);
    }
}
