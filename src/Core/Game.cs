using Brutal;
using Brutal.GlfwApi;
using Brutal.Numerics;
using Brutal.OpenGlApi;
using Milsim.Entities;
using Milsim.Physics;
using Milsim.Rendering;

namespace Milsim.Core;

/// <summary>
/// Owns the window, GL renderer, physics world and entities, and runs the main loop:
/// poll input → fixed 60 Hz simulation ticks → per-frame animation (interpolated) → render.
/// Everything is created before the loop; the loop body performs no managed allocations.
/// </summary>
public static class Game
{
    public const string Title = "Milsim Prototype";
    public const int Width = 1280;
    public const int Height = 720;

    private const double MaxFrameTime = 0.25; // cap catch-up after a stall (spiral-of-death guard)
    private const float TracerLifetime = 0.06f;
    private const float AimRange = 60f;

    public static void Run()
    {
        // OpenGL 4.1 core: the newest version macOS supports, enough for everything here.
        Glfw.WindowHint(GlfwWindowHint.ContextVersionMajor, 4);
        Glfw.WindowHint(GlfwWindowHint.ContextVersionMinor, 1);
        Glfw.WindowHint(GlfwWindowHint.OpenGlProfile, Glfw.Constants.GLFW_OPENGL_CORE_PROFILE);
        if (Platform.IsMacOS)
            Glfw.WindowHint(GlfwWindowHint.OpenGlForwardCompat, Glfw.Constants.GLFW_TRUE);
        Glfw.WindowHint(GlfwWindowHint.Resizable, Glfw.Constants.GLFW_FALSE);
        Glfw.WindowHint(GlfwWindowHint.Samples, 4); // MSAA for smooth primitive edges

        // Disposed in reverse declaration order: renderer (GL objects, while the context is still
        // current), then the physics world, then the window. GLFW itself is terminated by Program.Main.
        using var window = Glfw.CreateWindow(new GlfwWindow.CreateInfo { Title = Title, Size = new int2(Width, Height) });
        window.MakeContextCurrent();
        Glfw.SwapInterval(1);

        unsafe
        {
            if (!Glad.Initialize(Glfw.PInvoke.GetProcAddress))
                throw new InvalidOperationException("Failed to initialize OpenGL");
        }

        using var physics = new PhysicsWorld();
        using var renderer = new PrimitiveRenderer();

        var arena = new Arena(physics);
        var player = new Player(physics, new float2(0f, -1f), MathF.PI * 0.5f);
        var input = new InputState(window);
        var camera = new Camera2D { Position = player.Position };
        var random = new Random(1234);

        // Event subscriptions allocate once, here, never in the loop.
        window.OnKey += (handle, key, _, action, _) =>
        {
            if (key == GlfwKey.Escape && action == GlfwKeyAction.Press)
                handle.ShouldClose = true;
        };
        window.OnScroll += (_, offset) => camera.Zoom((float)offset.Y);

        // We draw our own crosshair.
        window.SetInputMode(GlfwInputMode.Cursor, Glfw.Constants.GLFW_CURSOR_HIDDEN);

        OpenGl.Enable(GlCapability.Blend);
        OpenGl.BlendFunc(OpenGl.GL_SRC_ALPHA, OpenGl.GL_ONE_MINUS_SRC_ALPHA);
        OpenGl.Enable(GlCapability.Multisample);
        OpenGl.ClearColor(Palette.Background);

        // Shot feedback (fixed fields, no per-shot allocation).
        var tracerStart = float2.Zero;
        var tracerEnd = float2.Zero;
        var tracerTime = 0f;
        var tracerHit = false;

        var previousTime = Glfw.Time;
        var accumulator = 0.0;
        var aimPoint = player.Position + new float2(0f, 3f);
        var allocations = new AllocationMonitor();

        while (!window.ShouldClose)
        {
            allocations.BeginFrame();
            Glfw.PollEvents();
            input.Poll();

            var now = Glfw.Time;
            var frameTime = Math.Min(now - previousTime, MaxFrameTime);
            previousTime = now;
            var dt = (float)frameTime;

            var framebuffer = window.FramebufferSize;
            var windowSize = window.Size;
            if (framebuffer.X <= 0 || framebuffer.Y <= 0)
            {
                // Minimised: no SwapBuffers/vsync to pace us, so sleep until an event (or 100 ms)
                // instead of spinning a core. The loop condition still sees a taskbar close.
                // (Not window.WaitForWindow(): it never checks ShouldClose and would hang on close.)
                Glfw.WaitEventsTimeout(0.1);
                continue;
            }

            allocations.End(AllocationMonitor.Section.Events);

            camera.Aspect = (float)framebuffer.X / framebuffer.Y;
            aimPoint = camera.ScreenToWorld(input.Cursor, windowSize);
            var aimDirection = float2.NormalizeOrZero(aimPoint - player.Position);

            // ------------------------------------------------------------ fixed-step simulation
            accumulator += frameTime;
            while (accumulator >= PhysicsWorld.TimeStep)
            {
                player.FixedUpdate(input, aimDirection, PhysicsWorld.TimeStep);
                physics.Step();
                player.PostPhysics();
                accumulator -= PhysicsWorld.TimeStep;
            }

            var alpha = (float)(accumulator / PhysicsWorld.TimeStep);
            allocations.End(AllocationMonitor.Section.Simulation);

            // ------------------------------------------------------------ per-frame animation
            player.Interpolate(alpha);

            // Camera: follow the player with a lookahead toward the cursor, then re-project the
            // cursor so the rig, shots, aim line and crosshair all use the same aim point.
            var lookahead = MathX.ClampLength((aimPoint - player.Position) * 0.25f, 4f);
            camera.Position = float2.Lerp(camera.Position, player.Position + lookahead, MathX.ExpDecay(8f, dt));
            aimPoint = camera.ScreenToWorld(input.Cursor, windowSize);

            player.Animate(dt, aimPoint);
            allocations.End(AllocationMonitor.Section.Animation);

            var rig = player.Rig;
            var muzzle = rig.MuzzlePoint;

            // Is the muzzle poking into cover? Then the barrel is blocked right at the body.
            var barrelBlocked = physics.RayCast(rig.Chest, muzzle - rig.Chest, CollisionLayers.BulletMask, out var blockPoint, out _, out _);

            // Aim line: from the muzzle along the bore to the cursor distance, stopped by cover.
            var aimDistance = MathF.Min(float2.Distance(muzzle, aimPoint), AimRange);
            var aimEnd = muzzle + rig.WeaponDirection * aimDistance;
            var aimHit = false;
            if (barrelBlocked)
            {
                aimEnd = blockPoint;
            }
            else if (physics.RayCast(muzzle, aimEnd - muzzle, CollisionLayers.BulletMask, out var aimHitPoint, out _, out _))
            {
                aimHit = true;
                aimEnd = aimHitPoint;
            }

            // ------------------------------------------------------------ shooting (cosmetic for now)
            tracerTime -= dt;
            if (input.FirePressed && rig.Ready < 0.3f)
            {
                rig.Fire(0.9f, (random.NextSingle() * 2f - 1f) * 1.5f);
                tracerStart = muzzle;
                var shotEnd = muzzle + rig.WeaponDirection * AimRange;
                if (barrelBlocked)
                {
                    tracerEnd = blockPoint;
                    tracerHit = true;
                }
                else
                {
                    tracerHit = physics.RayCast(muzzle, shotEnd - muzzle, CollisionLayers.BulletMask, out var hitPoint, out _, out _);
                    tracerEnd = tracerHit ? hitPoint : shotEnd;
                }
                tracerTime = TracerLifetime;
            }

            allocations.End(AllocationMonitor.Section.Queries);

            // ------------------------------------------------------------ render
            OpenGl.Viewport(0, 0, framebuffer.X, framebuffer.Y);
            OpenGl.Clear(GlClearBit.Color);

            var worldPerPixel = camera.WorldPerPixel(framebuffer.Y);
            var half = camera.HalfExtents;

            renderer.Begin(camera.ViewProjection);

            arena.DrawFloor(renderer, camera.Position - half, camera.Position + half, worldPerPixel);
            arena.DrawShadows(renderer);
            SoldierRenderer.Draw(renderer, rig, Arena.ShadowOffset);
            arena.Draw(renderer);

            // Aim line (hidden at low ready).
            if (rig.Ready < 0.5f)
            {
                renderer.Line(muzzle, aimEnd, worldPerPixel * 2f, aimHit || barrelBlocked ? Palette.AimBlocked : Palette.AimLine);
                if (aimHit || barrelBlocked)
                    renderer.Circle(aimEnd, worldPerPixel * 4f, Palette.AimBlocked);
            }

            if (tracerTime > 0f)
            {
                var fade = tracerTime / TracerLifetime;
                var tracerColor = Palette.Tracer;
                tracerColor.W *= fade;
                renderer.Line(tracerStart, tracerEnd, 0.03f, tracerColor);
                renderer.Circle(tracerStart + rig.WeaponDirection * 0.06f, 0.09f * fade + 0.03f, Palette.MuzzleFlash);
                if (tracerHit)
                    renderer.Circle(tracerEnd, 0.08f * fade + 0.02f, Palette.MuzzleFlash);
            }

            DrawCrosshair(renderer, aimPoint, worldPerPixel);

            renderer.End();
            allocations.End(AllocationMonitor.Section.Render);

            window.SwapBuffers();
            allocations.End(AllocationMonitor.Section.Present);
            if (!window.ShouldClose) // the shutdown frame runs one-time close paths; not gameplay
                allocations.EndFrame(frameTime);
        }

        allocations.Report(Console.Out);
    }

    private static void DrawCrosshair(PrimitiveRenderer r, float2 p, float worldPerPixel)
    {
        var w = worldPerPixel * 2f;
        var gap = worldPerPixel * 5f;
        var length = worldPerPixel * 10f;
        r.Line(p + new float2(gap, 0f), p + new float2(gap + length, 0f), w, Palette.Crosshair);
        r.Line(p - new float2(gap, 0f), p - new float2(gap + length, 0f), w, Palette.Crosshair);
        r.Line(p + new float2(0f, gap), p + new float2(0f, gap + length), w, Palette.Crosshair);
        r.Line(p - new float2(0f, gap), p - new float2(0f, gap + length), w, Palette.Crosshair);
        r.Circle(p, worldPerPixel * 1.5f, Palette.Crosshair);
    }
}
