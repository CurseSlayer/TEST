using Brutal.GlfwApi;
using Brutal.Numerics;

namespace Milsim.Core;

/// <summary>
/// Polled input snapshot, refreshed once per rendered frame after <c>Glfw.PollEvents()</c>.
/// Uses <see cref="GlfwWindow.GetKey"/>, <see cref="GlfwWindow.GetMouseButton"/> and the cached
/// <see cref="GlfwWindow.CursorPos"/> property; none of them allocate.
/// </summary>
public sealed class InputState
{
    private readonly GlfwWindow _window;
    private bool _previousFire;

    /// <summary>WASD movement intent, length 0 or 1, world space (W = +Y).</summary>
    public float2 Move;

    public bool Sprint;
    public bool Walk;
    public bool Aim;
    public bool FireHeld;
    public bool FirePressed;

    /// <summary>Cursor in window pixels, origin top-left, Y down.</summary>
    public double2 Cursor;

    public InputState(GlfwWindow window) => _window = window;

    public void Poll()
    {
        var x = 0f;
        var y = 0f;
        if (IsDown(GlfwKey.D))
            x += 1f;
        if (IsDown(GlfwKey.A))
            x -= 1f;
        if (IsDown(GlfwKey.W))
            y += 1f;
        if (IsDown(GlfwKey.S))
            y -= 1f;

        Move = x != 0f && y != 0f ? new float2(x, y) * 0.70710678f : new float2(x, y);

        Sprint = IsDown(GlfwKey.LeftShift);
        Walk = IsDown(GlfwKey.LeftControl) || IsDown(GlfwKey.LeftAlt);
        Aim = _window.GetMouseButton(GlfwMouseButton.Right) is GlfwButtonAction.Press;

        FireHeld = _window.GetMouseButton(GlfwMouseButton.Left) is GlfwButtonAction.Press;
        FirePressed = FireHeld && !_previousFire;
        _previousFire = FireHeld;

        Cursor = _window.CursorPos;
    }

    private bool IsDown(GlfwKey key) => _window.GetKey(key) is GlfwKeyAction.Press;
}
