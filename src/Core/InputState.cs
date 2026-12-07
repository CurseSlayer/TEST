using Brutal.GlfwApi;
using Brutal.Numerics;

namespace Milsim.Core;

/// <summary>
/// Polled input snapshot, refreshed once per rendered frame after <c>Glfw.PollEvents()</c>.
/// Held state comes from <see cref="GlfwWindow.GetKey"/> / <see cref="GlfwWindow.GetMouseButton"/>
/// and the cached <see cref="GlfwWindow.CursorPos"/>. Key presses (edges) are captured from the
/// key callback so even a tap shorter than a frame is never missed. Nothing here allocates per
/// frame (the callback is subscribed once).
/// </summary>
public sealed class InputState
{
    private const int KeySlots = 512;

    private readonly GlfwWindow _window;
    private readonly bool[] _pendingPresses = new bool[KeySlots];
    private readonly bool[] _presses = new bool[KeySlots];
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

    public InputState(GlfwWindow window)
    {
        _window = window;
        window.OnKey += (_, key, _, action, _) =>
        {
            var index = (int)key;
            if (action == GlfwKeyAction.Press && index >= 0 && index < KeySlots)
                _pendingPresses[index] = true;
        };
    }

    /// <summary>True if <paramref name="key"/> went down since the previous frame.</summary>
    public bool Pressed(GlfwKey key)
    {
        var index = (int)key;
        return index >= 0 && index < KeySlots && _presses[index];
    }

    public void Poll()
    {
        Array.Copy(_pendingPresses, _presses, KeySlots);
        Array.Clear(_pendingPresses);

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
