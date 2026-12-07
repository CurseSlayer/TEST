using Brutal;
using Brutal.GlfwApi;
using Brutal.Numerics;
using Brutal.OpenGlApi;
using Milsim.Audio;
using Milsim.Effects;
using Milsim.Entities;
using Milsim.Physics;
using Milsim.Rendering;
using Milsim.Rendering.PostFx;
using Milsim.Weapons;

namespace Milsim.Core;

/// <summary>
/// Owns the window, renderer, audio, physics world and entities, and runs the main loop:
/// poll input → fixed 60 Hz simulation → weapons → animate (interpolated) → ballistics, effects
/// and audio → realism render pipeline → HUD. Everything is created before the loop, and the loop
/// body performs no managed allocations (verified by <see cref="AllocationMonitor"/>).
/// </summary>
public static class Game
{
    public const string Title = "Milsim Prototype";
    public const int Width = 1280;
    public const int Height = 720;

    private const double MaxFrameTime = 0.25; // cap catch-up after a stall (spiral-of-death guard)
    private const float AimRange = 60f;

    /// <summary>The concrete pad inside the building stub (footstep surface + ground shader).</summary>
    private static readonly float4 ConcretePad = new(6.2f, 3.2f, 13.8f, 8f);

    public static void Run()
    {
        // OpenGL 4.1 core: the newest version macOS supports, enough for everything here.
        Glfw.WindowHint(GlfwWindowHint.ContextVersionMajor, 4);
        Glfw.WindowHint(GlfwWindowHint.ContextVersionMinor, 1);
        Glfw.WindowHint(GlfwWindowHint.OpenGlProfile, Glfw.Constants.GLFW_OPENGL_CORE_PROFILE);
        if (Platform.IsMacOS)
            Glfw.WindowHint(GlfwWindowHint.OpenGlForwardCompat, Glfw.Constants.GLFW_TRUE);
        Glfw.WindowHint(GlfwWindowHint.Resizable, Glfw.Constants.GLFW_FALSE);
        Glfw.WindowHint(GlfwWindowHint.Samples, 4); // used when post-FX is off (the HDR target has its own MSAA)

        // Disposed in reverse declaration order: GL objects (while the context is still current),
        // the physics world, audio, then the window. GLFW itself is terminated by Program.Main.
        using var window = Glfw.CreateWindow(new GlfwWindow.CreateInfo { Title = Title, Size = new int2(Width, Height) });
        window.MakeContextCurrent();
        Glfw.SwapInterval(1);

        unsafe
        {
            if (!Glad.Initialize(Glfw.PInvoke.GetProcAddress))
                throw new InvalidOperationException("Failed to initialize OpenGL");
        }

        using var audio = new AudioSystem(Path.Combine(AppContext.BaseDirectory, "assets", "sounds"));
        using var physics = new PhysicsWorld();
        using var renderer = new PrimitiveRenderer();
        using var pipeline = new RealismPipeline(samples: 4);
        pipeline.ConcretePad = ConcretePad;
        pipeline.ArenaHalf = new float2(Arena.HalfWidth, Arena.HalfHeight);

        var arena = new Arena(physics);
        var player = new Player(physics, new float2(0f, -1f), MathF.PI * 0.5f);
        var rig = player.Rig;
        var input = new InputState(window);
        var camera = new Camera2D { Position = player.Position };
        var random = new Random(1234);
        var effects = new EffectsSystem(audio);
        var ballistics = new Ballistics(physics, arena, effects, audio);
        var loadout = new Loadout(WeaponDef.Catalog);
        var weaponEvents = new WeaponWorldEvents(audio, effects, rig);
        var allocations = new AllocationMonitor();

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

        // Toggles.
        var postFx = true;
        var lineOfSight = true;
        var night = false;
        var flashlight = false;
        var showHelp = true;

        // Weapon-against-wall springs, camera shake, bookkeeping.
        var retract = new Spring();
        var highReady = new Spring();
        var shake = 0f;
        var fps = 60f;
        var time = 0f;
        var lastFootfalls = rig.Footfalls;

        var previousTime = Glfw.Time;
        var accumulator = 0.0;
        var aimPoint = player.Position + new float2(0f, 3f);

        while (!window.ShouldClose)
        {
            allocations.BeginFrame();
            Glfw.PollEvents();
            input.Poll();

            var now = Glfw.Time;
            var frameTime = Math.Min(now - previousTime, MaxFrameTime);
            previousTime = now;
            var dt = (float)frameTime;
            time += dt;
            if (dt > 0f)
                fps = MathX.Lerp(fps, 1f / dt, 0.05f);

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

            // ------------------------------------------------------------ toggles and weapon keys
            if (input.Pressed(GlfwKey.P))
                postFx = !postFx;
            if (input.Pressed(GlfwKey.L))
                lineOfSight = !lineOfSight;
            if (input.Pressed(GlfwKey.N))
                night = !night;
            if (input.Pressed(GlfwKey.H))
                showHelp = !showHelp;
            if (input.Pressed(GlfwKey.F))
            {
                flashlight = !flashlight;
                weaponEvents.PlayWeaponSound(SoundId.Selector, 0.5f);
            }

            for (var slot = 0; slot < loadout.Weapons.Length && slot < 9; slot++)
            {
                if (input.Pressed(GlfwKey.Number1 + slot))
                    loadout.RequestSwitch(slot, weaponEvents);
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

            // ------------------------------------------------------------ camera
            player.Interpolate(alpha);
            var lookahead = MathX.ClampLength((aimPoint - player.Position) * (input.Aim ? 0.42f : 0.25f), input.Aim ? 6f : 4f);
            camera.Position = float2.Lerp(camera.Position, player.Position + lookahead, MathX.ExpDecay(8f, dt));
            shake *= MathF.Exp(-10f * dt);
            var viewPosition = camera.Position + MathX.Dir(random.NextSingle() * MathF.Tau) * (shake * 0.06f);
            aimPoint = camera.ScreenToWorld(input.Cursor, windowSize);

            // ------------------------------------------------------------ weapon vs walls
            // Raycast the bore from the shoulder (pistol: the chest) out to the muzzle. If cover is in
            // the way the weapon first slides back along the bore, then tips up to high ready, and
            // cannot fire once the muzzle is jammed. Longer guns hit walls sooner, as in real CQB.
            var weapon = loadout.Active;
            var def = weapon.Def;
            var boreDir = MathX.Dir(rig.AimBoreYaw);
            var pistol = def.Action == ActionType.Pistol;
            var boreOrigin = pistol ? rig.Chest : rig.ShoulderPocket;
            var reach = (pistol ? 0.42f : 0f) + def.Length + 0.04f;
            var penetration = 0f;
            if (physics.RayCast(boreOrigin, boreDir * reach, CollisionLayers.World, out _, out _, out var fraction))
                penetration = reach * (1f - fraction);
            var retractMax = def.Length * 0.3f;
            retract.CriticallyDamped(MathF.Min(penetration, retractMax), 2f / 0.05f, dt);
            highReady.CriticallyDamped(MathX.Saturate((penetration - retractMax) / 0.15f), 2f / 0.08f, dt);
            rig.Retract = MathF.Max(0f, retract.X);
            rig.HighReady = MathX.Saturate(highReady.X);
            var obstructed = rig.HighReady > 0.45f;

            // ------------------------------------------------------------ weapons
            var weaponInput = new WeaponInput
            {
                FireHeld = input.FireHeld,
                FirePressed = input.FirePressed,
                ReloadPressed = input.Pressed(GlfwKey.R),
                ModePressed = input.Pressed(GlfwKey.B),
            };
            var triggerBlocked = obstructed || rig.Ready > 0.3f;
            var shots = loadout.Update(dt, weaponInput, triggerBlocked, weaponEvents);
            weapon = loadout.Active; // may have changed mid-switch
            def = weapon.Def;
            loadout.ApplyPose(rig);

            for (var i = 0; i < shots; i++)
            {
                rig.Fire(def.RecoilKick, (random.NextSingle() * 2f - 1f) * def.RecoilYaw);
                shake = MathF.Min(1f, shake + def.CameraShake * 4f);
            }

            player.Animate(dt, aimPoint);
            allocations.End(AllocationMonitor.Section.Animation);

            // ------------------------------------------------------------ shots, effects, audio
            var muzzle = rig.MuzzlePoint;
            var speed = player.Velocity.Length();
            var spread = CurrentSpread(weapon, input.Aim, speed);
            for (var i = 0; i < shots; i++)
            {
                ballistics.Fire(muzzle, rig.WeaponDirection, def, spread);
                audio.Play(def.ShotSound, muzzle, def.ShotGain, 1f, 0.03f);
                effects.MuzzleFlash(muzzle, rig.WeaponDirection, def.Pellets > 1 ? 0.16f : pistol ? 0.08f : 0.12f);
            }

            if (rig.Footfalls != lastFootfalls)
            {
                lastFootfalls = rig.Footfalls;
                var onConcrete = rig.LastFootfall.X > ConcretePad.X && rig.LastFootfall.X < ConcretePad.Z
                    && rig.LastFootfall.Y > ConcretePad.Y && rig.LastFootfall.Y < ConcretePad.W;
                var stepGain = MathX.Lerp(0.18f, 0.75f, MathX.Saturate(speed / player.SprintSpeed));
                audio.Play(onConcrete ? SoundId.StepStone : SoundId.StepDirt, rig.LastFootfall, stepGain, 1f, 0.08f);
            }

            effects.Update(dt);
            audio.SetListener(player.Position);
            audio.Update(dt);

            // Aim line (only while aiming): from the muzzle along the bore, stopped by cover.
            var aimEnd = muzzle + rig.WeaponDirection * MathF.Min(float2.Distance(muzzle, aimPoint), AimRange);
            var aimHit = physics.RayCast(muzzle, aimEnd - muzzle, CollisionLayers.BulletMask, out var aimHitPoint, out _, out _);
            if (aimHit)
                aimEnd = aimHitPoint;
            allocations.End(AllocationMonitor.Section.Queries);

            // ------------------------------------------------------------ render the world
            var half = camera.HalfExtents;
            var worldMin = viewPosition - half;
            var worldMax = viewPosition + half;
            var viewProjection = float4x4.CreateOrthographicOffCenter(worldMin.X, worldMax.X, worldMin.Y, worldMax.Y, -1f, 1f);
            var worldPerPixel = camera.WorldPerPixel(framebuffer.Y);

            if (postFx)
            {
                pipeline.BeginScene(framebuffer.X, framebuffer.Y, worldMin, worldMax);
            }
            else
            {
                OpenGl.BindFramebuffer(OpenGl.GL_FRAMEBUFFER, default);
                OpenGl.Viewport(0, 0, framebuffer.X, framebuffer.Y);
                OpenGl.ClearColor(Palette.Background);
                OpenGl.Clear(GlClearBit.Color);
            }

            renderer.Begin(viewProjection);
            if (!postFx)
                arena.DrawFloor(renderer, worldMin, worldMax, worldPerPixel);
            arena.DrawShadows(renderer);
            effects.DrawDebris(renderer, Arena.ShadowOffset);
            var visual = new WeaponVisual { Look = def.Look, MagInHand = weapon.MagInHand, Flashlight = flashlight };
            SoldierRenderer.Draw(renderer, rig, Arena.ShadowOffset, visual);
            arena.Draw(renderer);
            effects.DrawDecals(renderer);
            effects.DrawAir(renderer);
            if (input.Aim && rig.Ready < 0.5f && !obstructed)
                renderer.Line(muzzle, aimEnd, worldPerPixel * 1.5f, aimHit ? Palette.AimBlocked : Palette.AimLine);
            renderer.End();

            if (postFx)
            {
                pipeline.BeginLineOfSight();
                renderer.Begin(viewProjection);
                LineOfSight.DrawOccluders(renderer, rig.Head, arena.Obstacles);
                renderer.End();

                effects.CollectLights();
                var frame = new RealismFrame
                {
                    WorldMin = worldMin,
                    WorldMax = worldMax,
                    Eye = rig.Head,
                    Facing = MathX.Dir(rig.HeadYaw),
                    Time = time,
                    Night = night,
                    Flashlight = flashlight,
                    FlashlightPos = muzzle - rig.WeaponDirection * 0.25f,
                    FlashlightDir = rig.WeaponDirection,
                    LineOfSight = lineOfSight,
                };
                pipeline.Composite(frame, effects.LightPositions, effects.LightColors, effects.LightRadii, effects.LightCount);
            }

            allocations.End(AllocationMonitor.Section.Render);

            // ------------------------------------------------------------ HUD (screen space, after post-FX)
            OpenGl.Viewport(0, 0, framebuffer.X, framebuffer.Y);
            renderer.Begin(BitmapFont.ScreenProjection(framebuffer.X, framebuffer.Y));
            var pixelScale = new float2((float)framebuffer.X / windowSize.X, (float)framebuffer.Y / windowSize.Y);
            var cursorPixels = new float2((float)input.Cursor.X * pixelScale.X, (float)input.Cursor.Y * pixelScale.Y);
            var aimDistance = float2.Distance(muzzle, aimPoint);
            var crosshairGap = aimDistance * MathF.Tan(spread * 2f) / MathF.Max(worldPerPixel, 1e-5f);
            var status = new HudStatus
            {
                Fps = (int)MathF.Round(fps),
                PostFx = postFx,
                LineOfSight = postFx && lineOfSight,
                Night = night,
                Flashlight = flashlight,
                Obstructed = obstructed,
                Sprinting = rig.Ready > 0.3f,
                ShowHelp = showHelp,
                AudioEnabled = audio.Enabled,
            };
            Hud.Draw(renderer, framebuffer.X, framebuffer.Y, loadout, status, cursorPixels, crosshairGap);
            renderer.End();

            window.SwapBuffers();
            allocations.End(AllocationMonitor.Section.Present);
            if (!window.ShouldClose) // the shutdown frame runs one-time close paths; not gameplay
                allocations.EndFrame(frameTime);
        }

        allocations.Report(Console.Out);
    }

    /// <summary>Current cone half-angle: hip vs aimed, movement penalty, recoil bloom.</summary>
    private static float CurrentSpread(Weapon weapon, bool aiming, float speed)
    {
        var d = weapon.Def;
        var spread = d.AimSpread * (aiming ? 1f : d.HipSpreadMultiplier);
        spread *= 1f + speed * 0.35f;
        return spread + weapon.Bloom;
    }
}
