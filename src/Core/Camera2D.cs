using Brutal.Numerics;

namespace Milsim.Core;

/// <summary>Orthographic top-down camera. World is Y-up, metres.</summary>
public sealed class Camera2D
{
    public float2 Position;

    /// <summary>Half the visible world height in metres (zoom).</summary>
    public float HalfHeight = 4.5f;

    public float MinHalfHeight = 1.5f;
    public float MaxHalfHeight = 20f;

    /// <summary>Viewport width / height.</summary>
    public float Aspect = 16f / 9f;

    public float2 HalfExtents => new(HalfHeight * Aspect, HalfHeight);

    /// <summary>
    /// View-projection matrix. Brutal.Numerics matrices are row-major with the System.Numerics
    /// row-vector convention; uploading untransposed lets GLSL compute <c>uViewProj * vec4(p, 0, 1)</c>.
    /// </summary>
    public float4x4 ViewProjection
    {
        get
        {
            var half = HalfExtents;
            return float4x4.CreateOrthographicOffCenter(
                Position.X - half.X,
                Position.X + half.X,
                Position.Y - half.Y,
                Position.Y + half.Y,
                -1f,
                1f
            );
        }
    }

    /// <summary>Converts a GLFW cursor position (window pixels, origin top-left, Y down) to world space.</summary>
    public float2 ScreenToWorld(double2 cursor, int2 windowSize)
    {
        if (windowSize.X <= 0 || windowSize.Y <= 0)
            return Position;

        var ndcX = (float)(cursor.X / windowSize.X) * 2f - 1f;
        var ndcY = 1f - (float)(cursor.Y / windowSize.Y) * 2f;
        var half = HalfExtents;
        return Position + new float2(ndcX * half.X, ndcY * half.Y);
    }

    /// <summary>World metres covered by one framebuffer pixel vertically.</summary>
    public float WorldPerPixel(int framebufferHeight) =>
        framebufferHeight > 0 ? 2f * HalfHeight / framebufferHeight : 0.01f;

    public void Zoom(float wheelSteps) =>
        HalfHeight = Math.Clamp(HalfHeight * MathF.Pow(0.9f, wheelSteps), MinHalfHeight, MaxHalfHeight);
}
