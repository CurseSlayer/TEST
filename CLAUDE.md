# Milsim Prototype

A 2D top-down milsim built from scratch in C# (.NET 10) directly on the BRUTAL framework
(`Ahwoo.Brutal.*` NuGet packages). It is inspired by Space Station 14, with one key difference:
characters are **not sprite puppets**. Every soldier is a procedural, IK-driven body: feet are
planted and stepped, hips, chest and head twist on springs, and the arms hold the rifle with
two-bone IK.

The BRUTAL source and samples live in a sibling checkout at `../BRUTAL`. There is **no `src/`
folder there**: each top-level `Brutal.*` folder is one library, and the samples are
`../BRUTAL/samples/{Hello,Demo}/*.cs`. `samples/Demo/DemoBox2D.cs` is the reference for
Glfw + OpenGl + Box2D together. When unsure of an API, grep the library source or the XML docs
shipped in `~/.nuget/packages/ahwoo.brutal.<name>/<version>/lib/net10.0/*.xml`. Do not guess.

## Build and run

```sh
dotnet build          # must stay at 0 errors, 0 warnings
dotnet run            # opens the 1280x720 "Milsim Prototype" window
```

Requires a .NET SDK that can target `net10.0` (10.x or newer), plus the .NET 10 runtime.

Packages are pinned in `MilsimPrototype.csproj`: Core 2026.10.4, Numerics 2026.10.2, Glfw 2026.10.5,
OpenGl 2026.10.2, Box2D 2026.10.2, OpenAl 2026.10.3. These were the latest published versions and match the sample pins.
`AllowUnsafeBlocks` is required (Glad init, Box2D user data).

## Controls

| Input | Action |
|---|---|
| W A S D | Move (2.8 m/s; backpedal at 70%) |
| Left Shift | Sprint (5.2 m/s, low ready, cannot fire). Only when moving toward the aim and not aiming |
| Left Ctrl / Left Alt | Walk (1.4 m/s) |
| Right mouse | Aim: tighter spread, 1.6 m/s, longer camera lookahead, sight line |
| Left mouse | Fire |
| R | Reload (magazine change, or shell-by-shell for the shotgun and bolt action) |
| B | Toggle semi / auto |
| 1-6 | M4A1, AK-74M, MP5A3, Glock 17, M870, M24 |
| F | Weapon light |
| N | Day / night |
| P | Post-FX (realism shader pack) on / off |
| L | Line of sight on / off |
| H | Help overlay |
| Mouse wheel | Zoom |
| Esc | Quit (prints the allocation report) |

## Layout

```
src/
  Program.cs              Glfw.Init / try Game.Run / finally Glfw.Terminate
  Core/
    Game.cs               window, GL state, main loop (input → fixed 60 Hz physics → animate → render)
    AllocationMonitor.cs  per-section GC byte counter for the loop; prints an [alloc] report on exit
    InputState.cs         polled WASD / mouse snapshot (GetKey, GetMouseButton, CursorPos)
    Camera2D.cs           ortho camera, screen→world, zoom
    MathX.cs              Dir/Left/Right/WrapPi/LerpAngle + Spring/Spring2 (critically damped, underdamped)
    TwoBoneIk.cs          analytic 2.5D two-bone IK (law of cosines + pole vector)
  Physics/
    PhysicsWorld.cs       B2World owner: zero gravity, static boxes, character circle, CastRayClosest
    CollisionLayers.cs    category/mask bits
  Audio/
    AudioSystem.cs        OpenAL device, one AL buffer per variant, 32-voice pool, 2D positional; SoundId enum
    SoundSynth.cs         procedural foley (mag in/out, charging handle, pump, bolt, casings, impacts, ricochet)
    WavLoader.cs          PCM WAV -> mono 16-bit (load time only)
  Weapons/
    WeaponDef.cs          the six guns: real specs (capacity, rpm, velocity, length) + handling
    Weapon.cs             rounds/chamber/mode + manipulation timelines that drive the IK hand anchors
    Loadout.cs            carried weapons, switching, copies the weapon pose onto the rig
    Ballistics.cs         hitscan with wood penetration, ricochets off concrete, impact effects + sounds
    WeaponWorldEvents.cs  weapon events -> sounds at the weapon, brass ejection, dropped magazines
  Effects/
    EffectsSystem.cs      ring buffers: particles, tracers, decals, falling brass/mags, short-lived lights
  Rendering/
    PrimitiveRenderer.cs  batched triangle renderer (quad, rect, line, circle, ellipse, capsule)
    BitmapFont.cs         built-in 5x7 pixel font (no font files)
    Hud.cs                weapon panel, crosshair (spread-sized), status, help
    Palette.cs            colours
    PostFx/
      RealismPipeline.cs  "realism shader pack": procedural ground, HDR+MSAA scene, bloom, lighting,
                          line of sight, ACES, grade, vignette, grain, chromatic aberration (GLSL 410)
      LineOfSight.cs      shadow-volume extrusion of cover edges from the eye into the LOS mask
      RenderTarget.cs     texture + FBO (+ MSAA renderbuffer and resolve blit)
      FullscreenShader.cs fullscreen-triangle pass (gl_VertexID, empty VAO)
assets/sounds/            CC0 WAVs (see assets/sounds/CREDITS.md); override/ is local-only and git-ignored
  Entities/
    Player.cs             Box2D circle + WASD controller, feeds the rig with interpolated state
    ProceduralBody.cs     the IK soldier: yaw chain, foot planting/stepping, leg + arm IK, rifle frame
    SoldierRenderer.cs    draws a ProceduralBody (shadows, outline pass, fill pass)
    CoverObstacle.cs      static cover box (concrete / sandbags / crate / wall)
    Arena.cs              range layout, obstacle lookup by Box2D shape, debug floor grid
```

Namespaces follow folders: `Milsim`, `Milsim.Core`, `Milsim.Physics`, `Milsim.Rendering`, `Milsim.Entities`.

## Verified BRUTAL API surface (in use)

Namespaces: `Brutal` (Platform, Bool8), `Brutal.GlfwApi`, `Brutal.OpenGlApi`, `Brutal.Box2DApi`,
`Brutal.Numerics`.

**Glfw** (`Brutal.GlfwApi`)
- `Glfw.Init()` → bool, `Glfw.GetError(out string?)`, `Glfw.Terminate()`. The window must be disposed first.
- `Glfw.WindowHint(GlfwWindowHint.X, int)` with `ContextVersionMajor/Minor`, `OpenGlProfile`
  (`Glfw.Constants.GLFW_OPENGL_CORE_PROFILE`), `OpenGlForwardCompat`, `Resizable`, `Samples`.
- `Glfw.CreateWindow(new GlfwWindow.CreateInfo { Title, Size = new int2(w, h) })` returns a
  `GlfwWindow` (a class, IDisposable). It **throws** on failure and never returns null.
- `window.MakeContextCurrent()`, `Glfw.SwapInterval(1)`, `window.SwapBuffers()`, `window.ShouldClose`.
- `Glfw.PollEvents()` rethrows exceptions from managed callbacks. `Glfw.Time` is a **property** (double).
- Polling: `window.GetKey(GlfwKey.W) is GlfwKeyAction.Press`,
  `window.GetMouseButton(GlfwMouseButton.Left) is GlfwButtonAction.Press`.
  `window.CursorPos` is a cached `double2` property (pixels, top-left origin, Y down).
  **There is no `GetCursorPos()` and no static `Glfw.GetKey`.**
- `window.FramebufferSize` / `window.Size` are cached `int2` properties.
- Events: `OnKey (w, key, scancode, GlfwKeyAction, GlfwModifier)`, `OnScroll (w, double2)`,
  `OnMouseButton`, `OnCursorPos`, `OnFramebufferSize`. Subscribe once at startup.
- `window.SetInputMode(GlfwInputMode.Cursor, Glfw.Constants.GLFW_CURSOR_HIDDEN)`.
- Avoid per frame: setting `window.Title` and calling `window.Refresh()`. Both allocate a string.

**OpenGl** (`Brutal.OpenGlApi`). Chosen over Vulkan: one VAO/VBO and two `u8` shaders, against
roughly 500 lines of swapchain and pipeline setup.
- `unsafe { Glad.Initialize(Glfw.PInvoke.GetProcAddress) }` runs once, after `MakeContextCurrent`.
- `OpenGl.CreateShader(GlShaderType.Vertex).SetSource("""..."""u8).Compile()`. `GlShader` is a
  disposable record struct. Compile throws `GlShader.CompileException`.
- `OpenGl.CreateProgram().Attach(vs, fs).Link()` (throws `GlProgram.LinkException`), `program.Use()`.
- `program.GetUniformLocation("name"u8)` → int. Cache it. `program.Uniform(loc, in float4x4)`
  uses `glProgramUniform*`. Upload Brutal's row-major matrices **untransposed** and write
  `uViewProj * vec4(p, 0, 1)` in GLSL.
- `OpenGl.GenVertexArray().Bind()`, `OpenGl.GenBuffer().Bind(GlBindTarget.ArrayBuffer)`. These are not
  IDisposable: delete them with `OpenGl.DeleteVertexArrays([vao])` / `DeleteBuffers([vbo])` while the context is alive.
- `OpenGl.BufferData(GlBindTarget.ArrayBuffer, span, GlBufferUsage.StreamDraw)`: use the
  **Span overload** to upload the used slice without allocating. The `T data` overload allocates.
- `OpenGl.VertexAttribute(new GlAttribute(loc, count, OpenGl.GL_FLOAT, GlScaling.Float, stride, offset))`,
  `OpenGl.EnableVertexAttribArray(i)`, `OpenGl.Draw(GlTopology.Triangles, vertexCount, 1, 0, 0)`.
- `OpenGl.Enable(GlCapability.Blend)`, `OpenGl.BlendFunc(OpenGl.GL_SRC_ALPHA, OpenGl.GL_ONE_MINUS_SRC_ALPHA)`,
  `OpenGl.Viewport`, `OpenGl.Clear(GlClearBit.Color)`, `OpenGl.ClearColor(float4)`.
- Lines wider than 1 px are not portable in core profile. Draw thick lines as quads (see `PrimitiveRenderer.Line`).

**Box2D** (`Brutal.Box2DApi`, Box2D v3.1 layout)
- `Box2D.CreateWorld(new B2WorldDef { Gravity = float2.Zero })` returns `B2World`, a 4-byte
  disposable record struct. Disposing it destroys every body.
- `world.Step(1f / 60f, 4)` runs on a fixed-step accumulator.
- `world.CreateBody(new B2BodyDef { Type = B2BodyType.Dynamic, Position, Rotation = new B2Rot(angle), FixedRotation = true, EnableSleep = false })`.
  `B2BodyType.Static` is the default. `FixedRotation` exists. **`MotionLocks` does not exist.**
- **Always** build defs with `new XDef { ... }` or `XDef.Default`. `default(XDef)` and array
  elements are zeroed, which leaves `InternalValue` invalid and makes native asserts fire.
- Shapes: `body.CreatePolygonShape(shapeDef, Box2D.MakeBox(halfW, halfH))` and
  `body.CreateCircleShape(shapeDef, new B2Circle { Center, Radius })`. Friction lives in
  `shapeDef.Material.Friction`, not `shapeDef.Friction`. Filters use `shapeDef.Filter.CategoryBits/MaskBits` (ulong).
- `body.GetPosition()`, `GetLinearVelocity()`, `SetLinearVelocity(float2)`, `GetTransform()` (`.P`, `.Q.C/.S`).
  `B2Rot(sine, cosine)` takes **sine first**. `B2Rot(angle)` takes radians.
- Raycasts: `world.CastRayClosest(origin, translation, B2QueryFilter)` returns `B2RayResult { Hit, Point, Normal, Fraction }`.
  `translation` is **end − origin**. It does not allocate. The callback `CastRay`/`Overlap*` variants
  allocate a delegate thunk unless the delegate is cached in a `static readonly` field.
- `B2Joint` is a **class**, and every API call that returns a joint allocates. Cache joints.

**OpenAL** (`Brutal.OpenAlApi`, package `Ahwoo.Brutal.OpenAl` 2026.10.3)
- `Alc.OpenDevice()` returns a `Device` (class, IDisposable) and **throws** `AlcException` when there is no
  device. `device.CreateContext()` then `context.MakeCurrent()`. Teardown: delete sources and buffers,
  `Context.MakeCurrent(null)`, dispose the context, dispose the device.
- `Al.GenBuffers(Span<AlBuffer>)` / `Al.GenSources(Span<AlSource>)` (the `int count` overloads allocate arrays).
  `buffer.SetData(AlFormat.Mono16, bytes, rate)`. Only **mono** buffers are spatialised.
- `AlSource` is a struct handle: `.Buffer`, `.Position` (float3), `.Gain`, `.Pitch`, `.ReferenceDistance`,
  `.RolloffFactor`, `.MaxDistance`, `.State`, `.Play()`, `.Stop()`. None of these allocate.
- `Al.DistanceModel`, `Al.Listener.Position`, `Al.Listener.Orientation = (at, up)`, `Al.Listener.Gain`.

**Numerics** (`Brutal.Numerics`)
- Lowercase types `float2/float3/float4/int2/double2/float4x4` have PascalCase **fields** `X/Y/Z/W`.
- `v.Length()` and `v.LengthSquared()` are **methods**. `float2.Dot`, `float2.Distance`, `float2.Lerp`,
  and `float2.NormalizeOrZero` are static. `float2.Normalize` throws on a zero vector.
- No Rotate/Perpendicular/Cross on float2. Use `MathX` helpers. Scalar math is BCL `MathF` / `Math.Clamp`.
- `float4.Rgb(r, g, b)` and `float4.Rgba(r, g, b, a)` build colours.
  `float4x4.CreateOrthographicOffCenter(l, r, b, t, n, f)` builds the 2D camera matrix.

## Architectural rules

1. **BRUTAL only.** Do not use any Unity, Godot, MonoGame, Raylib, or RobustToolbox (SS14) API,
   namespace, or pattern dependency (`UnityEngine`, `Godot`, `Robust.*`, IoC/ECS frameworks). SS14 is
   design inspiration only: write our own systems on top of BRUTAL. Do not add a third-party
   engine package without asking.
2. **No per-frame GC allocations** in the main loop or anything it calls:
   - no `new` of classes or arrays, no LINQ, no capturing lambdas or delegates created per frame, no string
     formatting or concatenation, no boxing (e.g. `object` params, non-generic collections).
   - Preallocate at startup: renderer vertex arrays, entity arrays, tables. Value types (`struct`,
     `float2`, Box2D handles) are fine.
   - `foreach` only over arrays, spans, or `List<T>` (struct enumerators). `NativeList<T>`'s
     enumerator allocates, so iterate `AsSpan()` instead.
   - Event subscriptions (`window.OnKey += ...`) happen once at startup.
   - Box2D queries: use `CastRayClosest`. Callback queries need a cached `static readonly` delegate.
   - **Verify, don't assume.** On exit (Esc) the game prints `[alloc] N frames measured ...: 0 frames allocated`.
     Any non-zero line names the loop section (`Events/Simulation/Animation/Queries/Render/Present`) that
     regressed. Keep it at zero. The first 3 s are warm-up (JIT tiering), and the shutdown frame is excluded.
3. **Fixed-step simulation, variable-rate presentation.** Physics and gameplay tick at
   `PhysicsWorld.TimeStep` (1/60 s) on an accumulator capped at 0.25 s. Animation and rendering run
   per frame from state interpolated with `alpha`.
4. **Characters are procedural bodies, never puppets.** Physics owns a single circle root. The
   `ProceduralBody` reads root position/velocity and the aim point, and it never writes back to physics.
   New limbs or poses go through `TwoBoneIk` with 2.5D heights and pole vectors. Use springs
   (`Spring.CriticallyDamped*`) for smoothing, never raw lerps with frame-dependent factors.
   Gait invariants, all verified with a headless harness at walk 1.4, jog 2.8, strafe, backpedal and
   sprint 5.2 m/s, plus reversal and stop:
   - legs never overstretch: the pelvis drops instead.
   - feet stay within about 0.5 m of the root.
   - locomotion swings land on their gait-clock phase.
   - both feet are airborne 0% of the time walking, about 19% jogging and about 27% sprinting.
   - `ProceduralBody.Update` allocates 0 bytes.

   Re-check these when tuning gait constants.
5. **Units and conventions:** metres, seconds, radians. World is Y-up, and angles are measured CCW from +X.
   Screen-space Y-down conversion happens only in `Camera2D.ScreenToWorld`.
6. **Ownership and disposal:** GLFW init/terminate lives in `Program.Main`. Everything else is created in
   `Game.Run` with `using` in dependency order. GL objects die before the window, and the window
   dies before `Glfw.Terminate()`. Never `Dispose` individual Box2D bodies the world owns unless
   you are removing them.
7. **Draw order is submission order** (painter's algorithm, no depth buffer): floor → shadows →
   characters → cover → effects → UI.
8. Keep `dotnet build` at **0 errors, 0 warnings**. Verify API names against `../BRUTAL` before
   using them.
9. **Assets must be redistributable.** The repo is public, so only commit CC0 / public-domain (or
   explicitly licensed) files, and record each source in `assets/sounds/CREDITS.md`. Never add audio
   or art extracted from commercial games. Local-only experiments go in the git-ignored
   `assets/sounds/override/<SoundId>/`. Missing sounds should be synthesised in `SoundSynth`.
10. **Weapons are data + timelines.** A manipulation is a timeline in `Weapon` that sets hand anchors
    (`HandAnchor`) and fires sound and ammo events when the hand gets there. The rig solves the arms by
    IK, so add new animations as anchor timelines, never as keyframed sprites.
11. **Post-FX stays allocation-free.** Uniform locations are cached at startup, and render targets are
    only rebuilt when the framebuffer size changes. Emissive things (tracers, flashes, sparks) use
    colour values above 1 so they bloom.
