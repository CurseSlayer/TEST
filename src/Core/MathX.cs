using System.Runtime.CompilerServices;
using Brutal.Numerics;

namespace Milsim.Core;

/// <summary>
/// Small scalar/vector helpers Brutal.Numerics does not provide (it has no Rotate/Perpendicular/
/// angle helpers on float2). Conventions: world is Y-up, metres, angles in radians measured
/// counter-clockwise from +X.
/// </summary>
public static class MathX
{
    public const float Deg = MathF.PI / 180f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float2 Dir(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

    /// <summary>Rotates <paramref name="v"/> 90 degrees counter-clockwise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float2 Left(float2 v) => new(-v.Y, v.X);

    /// <summary>Rotates <paramref name="v"/> 90 degrees clockwise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float2 Right(float2 v) => new(v.Y, -v.X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Cross(float2 a, float2 b) => a.X * b.Y - a.Y * b.X;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Angle(float2 v) => MathF.Atan2(v.Y, v.X);

    /// <summary>Wraps an angle into [-pi, pi].</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float WrapPi(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    /// <summary>Interpolates along the shortest arc.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float LerpAngle(float a, float b, float t) => a + WrapPi(b - a) * t;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Saturate(float x) => Math.Clamp(x, 0f, 1f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SmoothStep(float t) => t * t * (3f - 2f * t);

    /// <summary>Frame-rate independent lerp factor for exponential smoothing at <paramref name="rate"/> per second.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ExpDecay(float rate, float dt) => 1f - MathF.Exp(-rate * dt);

    /// <summary>Rotates <paramref name="v"/> by the unit vector <paramref name="rotation"/> (cos, sin).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float2 Rotate(float2 v, float2 rotation) =>
        new(rotation.X * v.X - rotation.Y * v.Y, rotation.Y * v.X + rotation.X * v.Y);

    public static float2 ClampLength(float2 v, float maxLength)
    {
        var lengthSquared = v.LengthSquared();
        if (lengthSquared <= maxLength * maxLength)
            return v;
        return v * (maxLength / MathF.Sqrt(lengthSquared));
    }

    /// <summary>The part of <paramref name="v"/> perpendicular to the unit vector <paramref name="axis"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float2 Reject(float2 v, float2 axis) => v - axis * float2.Dot(v, axis);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float3 Lerp(float3 a, float3 b, float t) => a + (b - a) * t;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float2 Xy(float3 v) => new(v.X, v.Y);
}

/// <summary>A scalar spring (position + velocity). Value type, no allocations.</summary>
public struct Spring
{
    public float X;
    public float V;

    /// <summary>
    /// Exact critically damped spring towards <paramref name="target"/> (framerate independent).
    /// <paramref name="omega"/> is 2 / smoothTime.
    /// </summary>
    public void CriticallyDamped(float target, float omega, float dt)
    {
        var c = X - target;
        var j = V + omega * c;
        var e = MathF.Exp(-omega * dt);
        X = target + (c + j * dt) * e;
        V = (V - omega * j * dt) * e;
    }

    /// <summary>As <see cref="CriticallyDamped"/>, but along the shortest arc; keeps X in [-pi, pi].</summary>
    public void CriticallyDampedAngle(float target, float omega, float dt)
    {
        var c = MathX.WrapPi(X - target);
        var j = V + omega * c;
        var e = MathF.Exp(-omega * dt);
        X = MathX.WrapPi(target + (c + j * dt) * e);
        V = (V - omega * j * dt) * e;
    }

    /// <summary>Underdamped (bouncy) spring, semi-implicit Euler sub-stepped at 1/120 s or finer.</summary>
    public void Underdamped(float target, float omega, float zeta, float dt)
    {
        var steps = Math.Max(1, (int)MathF.Ceiling(dt * 120f));
        var h = dt / steps;
        for (var i = 0; i < steps; i++)
        {
            var acceleration = -omega * omega * (X - target) - 2f * zeta * omega * V;
            V += acceleration * h;
            X += V * h;
        }
    }
}

/// <summary>A 2D critically damped spring.</summary>
public struct Spring2
{
    public float2 X;
    public float2 V;

    public void CriticallyDamped(float2 target, float omega, float dt)
    {
        var c = X - target;
        var j = V + c * omega;
        var e = MathF.Exp(-omega * dt);
        X = target + (c + j * dt) * e;
        V = (V - j * (omega * dt)) * e;
    }
}
