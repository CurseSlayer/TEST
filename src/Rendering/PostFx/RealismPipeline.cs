using Brutal.Numerics;
using Brutal.OpenGlApi;
using Milsim.Core;

namespace Milsim.Rendering.PostFx;

/// <summary>Per-frame inputs of the realism pass.</summary>
public struct RealismFrame
{
    public float2 WorldMin;
    public float2 WorldMax;
    public float2 Eye;
    public float2 Facing;
    public float Time;
    public bool Night;
    public bool Flashlight;
    public float2 FlashlightPos;
    public float2 FlashlightDir;
    public bool LineOfSight;
}

/// <summary>
/// The "realism shader pack". Frame order:
/// <list type="number">
/// <item><see cref="BeginScene"/>: bind a 4x MSAA HDR (RGBA16F) scene target and paint the
/// procedural ground into it. The caller then draws the world with <see cref="PrimitiveRenderer"/>.
/// Emissive things (tracers, sparks, flashes) use colour values above 1.</item>
/// <item><see cref="RenderLineOfSight"/>: shadow volumes from the soldier's eyes go into a
/// half-resolution R8 mask. Each back-facing edge of every cover box is extruded away from the
/// eye, so everything behind cover is masked while the cover itself stays visible.</item>
/// <item><see cref="Composite"/>: a bright pass plus a separable Gaussian builds the bloom. The
/// composite then applies lighting (ambient, muzzle-flash point lights, flashlight cone), the
/// line-of-sight treatment, ACES filmic tone mapping, a muted military grade, vignette, film
/// grain and edge chromatic aberration, and writes to the window.</item>
/// </list>
/// Nothing here allocates per frame.
/// </summary>
public sealed class RealismPipeline : IDisposable
{
    private const string Common =
        """
        float hash12(vec2 p)
        {
            vec3 p3 = fract(vec3(p.xyx) * 0.1031);
            p3 += dot(p3, p3.yzx + 33.33);
            return fract((p3.x + p3.y) * p3.z);
        }

        float valueNoise(vec2 p)
        {
            vec2 i = floor(p);
            vec2 f = fract(p);
            vec2 u = f * f * (3.0 - 2.0 * f);
            float a = hash12(i);
            float b = hash12(i + vec2(1.0, 0.0));
            float c = hash12(i + vec2(0.0, 1.0));
            float d = hash12(i + vec2(1.0, 1.0));
            return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
        }

        float fbm(vec2 p)
        {
            float sum = 0.0;
            float amp = 0.5;
            for (int i = 0; i < 5; i++)
            {
                sum += amp * valueNoise(p);
                p = p * 2.03 + vec2(17.1, 9.2);
                amp *= 0.5;
            }
            return sum;
        }
        """;

    private const string GroundSource =
        "#version 410 core\nin vec2 vUv;\nout vec4 FragColor;\n" + Common +
        """

        uniform vec2 uWorldMin;
        uniform vec2 uWorldMax;
        uniform vec2 uArenaHalf;
        uniform vec4 uPad; // concrete pad: min.xy, max.zw

        void main()
        {
            vec2 w = mix(uWorldMin, uWorldMax, vUv);

            // Dry dirt with large-scale tone variation and dry grass patches.
            float large = fbm(w * 0.07);
            float mid = fbm(w * 0.55 + 3.1);
            float fine = valueNoise(w * 9.0);
            vec3 dirt = mix(vec3(0.45, 0.39, 0.29), vec3(0.35, 0.30, 0.23), large);
            float grassMask = smoothstep(0.5, 0.72, fbm(w * 0.22 + 11.0));
            float blades = valueNoise(w * vec2(38.0, 31.0));
            vec3 grass = mix(vec3(0.33, 0.35, 0.21), vec3(0.44, 0.43, 0.27), blades);
            vec3 col = mix(dirt, grass, grassMask * (0.55 + 0.45 * mid));

            // Gravel: sparse light stones with a dark contact edge.
            float g = valueNoise(w * 21.0 + 7.0);
            float stone = smoothstep(0.84, 0.9, g);
            float stoneEdge = smoothstep(0.80, 0.84, g) - stone;
            col = mix(col, vec3(0.58, 0.56, 0.51) * (0.85 + 0.3 * fine), stone * 0.7);
            col *= 1.0 - 0.25 * stoneEdge;

            col *= 0.86 + 0.28 * mid;
            col *= 0.95 + 0.1 * fine;

            // Vehicle track worn into the ground: two parallel ruts.
            float lane = w.y + 3.0 + 1.6 * sin(w.x * 0.12);
            float ruts = smoothstep(0.35, 0.05, abs(abs(lane) - 0.85));
            col *= 1.0 - 0.12 * ruts * (0.6 + 0.4 * mid);

            // Concrete pad: panels, seams, stains and hairline cracks.
            if (all(greaterThan(w, uPad.xy)) && all(lessThan(w, uPad.zw)))
            {
                vec3 c = vec3(0.57, 0.56, 0.53) * (0.88 + 0.18 * fbm(w * 1.4));
                vec2 cell = fract(w / 2.5);
                float seam = max(step(cell.x, 0.008), step(cell.y, 0.008));
                c *= 1.0 - 0.28 * seam;
                float crack = smoothstep(0.018, 0.0, abs(fbm(w * 1.1 + 4.0) - 0.5)) * step(0.55, valueNoise(w * 0.6));
                c *= 1.0 - 0.35 * crack;
                c *= 1.0 - 0.15 * smoothstep(0.55, 0.75, fbm(w * 0.4 + 30.0)); // oil stains
                col = c;
            }

            // Beyond the range: darker, scrubby ground.
            vec2 outside = max(abs(w) - uArenaHalf, 0.0);
            col *= 1.0 - 0.4 * smoothstep(0.0, 2.5, max(outside.x, outside.y));

            FragColor = vec4(col, 1.0);
        }
        """;

    private const string BrightSource =
        """
        #version 410 core
        in vec2 vUv;
        out vec4 FragColor;
        uniform sampler2D uScene;
        uniform vec2 uTexel; // of the source
        uniform float uThreshold;
        void main()
        {
            // 4-tap box downsample, then keep only what is brighter than paper-white (emissive).
            vec3 c = vec3(0.0);
            c += texture(uScene, vUv + uTexel * vec2(-0.5, -0.5)).rgb;
            c += texture(uScene, vUv + uTexel * vec2( 0.5, -0.5)).rgb;
            c += texture(uScene, vUv + uTexel * vec2(-0.5,  0.5)).rgb;
            c += texture(uScene, vUv + uTexel * vec2( 0.5,  0.5)).rgb;
            c = pow(max(c * 0.25, 0.0), vec3(2.2));
            FragColor = vec4(max(c - uThreshold, 0.0), 1.0);
        }
        """;

    private const string BlurSource =
        """
        #version 410 core
        in vec2 vUv;
        out vec4 FragColor;
        uniform sampler2D uSource;
        uniform vec2 uStep; // texel * direction
        void main()
        {
            // 9-tap Gaussian (sigma ~2) along one axis.
            vec3 c = texture(uSource, vUv).rgb * 0.227027;
            c += texture(uSource, vUv + uStep * 1.0).rgb * 0.1945946;
            c += texture(uSource, vUv - uStep * 1.0).rgb * 0.1945946;
            c += texture(uSource, vUv + uStep * 2.0).rgb * 0.1216216;
            c += texture(uSource, vUv - uStep * 2.0).rgb * 0.1216216;
            c += texture(uSource, vUv + uStep * 3.0).rgb * 0.054054;
            c += texture(uSource, vUv - uStep * 3.0).rgb * 0.054054;
            c += texture(uSource, vUv + uStep * 4.0).rgb * 0.016216;
            c += texture(uSource, vUv - uStep * 4.0).rgb * 0.016216;
            FragColor = vec4(c, 1.0);
        }
        """;

    private const string CompositeSource =
        "#version 410 core\nin vec2 vUv;\nout vec4 FragColor;\n" + Common +
        """

        uniform sampler2D uScene;
        uniform sampler2D uBloom;
        uniform sampler2D uLos;
        uniform vec2 uLosTexel;
        uniform vec2 uWorldMin;
        uniform vec2 uWorldMax;
        uniform vec2 uEye;
        uniform vec2 uFacing;
        uniform float uFovCos;
        uniform float uAwareness;
        uniform int uLosEnabled;
        uniform vec3 uAmbient;
        uniform int uLightCount;
        uniform vec2 uLightPos[8];
        uniform vec3 uLightColor[8];
        uniform float uLightRadius[8];
        uniform int uFlashlight;
        uniform vec2 uFlashPos;
        uniform vec2 uFlashDir;
        uniform float uTime;
        uniform float uExposure;
        uniform float uBloomStrength;
        uniform float uGrain;
        uniform float uVignette;
        uniform float uAberration;
        uniform vec2 uResolution;

        vec3 aces(vec3 x)
        {
            return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), 0.0, 1.0);
        }

        float losAt(vec2 uv)
        {
            // Soft edge: 5-tap blur of the half-resolution mask.
            float v = texture(uLos, uv).r * 0.4;
            v += texture(uLos, uv + vec2(uLosTexel.x, 0.0)).r * 0.15;
            v += texture(uLos, uv - vec2(uLosTexel.x, 0.0)).r * 0.15;
            v += texture(uLos, uv + vec2(0.0, uLosTexel.y)).r * 0.15;
            v += texture(uLos, uv - vec2(0.0, uLosTexel.y)).r * 0.15;
            return v;
        }

        void main()
        {
            vec2 uv = vUv;
            vec2 centered = uv - 0.5;
            float r2 = dot(centered, centered);

            // Lens: slight lateral chromatic aberration growing toward the edges.
            vec2 ca = centered * (uAberration * r2);
            vec3 s = vec3(texture(uScene, uv + ca).r, texture(uScene, uv).g, texture(uScene, uv - ca).b);
            vec3 albedo = pow(max(s, 0.0), vec3(2.2)); // palette is authored in sRGB; HDR > 1 survives

            vec2 w = mix(uWorldMin, uWorldMax, uv);

            // ---- what the soldier can see
            float visible = 1.0;
            float los = 1.0;
            if (uLosEnabled == 1)
            {
                los = losAt(uv);
                vec2 d = w - uEye;
                float dist = length(d);
                float cone = smoothstep(uFovCos - 0.15, uFovCos + 0.05, dot(d / max(dist, 1e-4), uFacing));
                float near = 1.0 - smoothstep(uAwareness * 0.6, uAwareness, dist); // you hear / sense what is next to you
                visible = los * max(cone, near);
            }

            // ---- lighting
            vec3 light = uAmbient;
            for (int i = 0; i < 8; i++)
            {
                if (i >= uLightCount) break;
                float d = length(w - uLightPos[i]);
                float a = max(0.0, 1.0 - d / uLightRadius[i]);
                light += uLightColor[i] * (a * a);
            }
            if (uFlashlight == 1)
            {
                vec2 d = w - uFlashPos;
                float dist = length(d);
                float cone = smoothstep(0.86, 0.975, dot(d / max(dist, 1e-3), uFlashDir));
                float hotspot = smoothstep(0.975, 0.995, dot(d / max(dist, 1e-3), uFlashDir));
                float falloff = 1.0 / (1.0 + 0.06 * dist * dist);
                light += vec3(1.0, 0.95, 0.82) * (2.6 * cone + 1.2 * hotspot) * falloff * los;
            }

            vec3 col = albedo * light;

            // ---- out of sight: a dim, desaturated, cool "last known" view
            float lum = dot(col, vec3(0.2126, 0.7152, 0.0722));
            vec3 hidden = mix(vec3(lum), col, 0.12) * 0.3 * vec3(0.82, 0.93, 1.12);
            col = mix(hidden, col, visible);

            col += texture(uBloom, uv).rgb * uBloomStrength;

            // ---- tone map and grade
            col = aces(col * uExposure);
            float l = dot(col, vec3(0.2126, 0.7152, 0.0722));
            col = mix(vec3(l), col, 0.86);                                           // muted military palette
            col += vec3(0.025, 0.012, -0.02) * smoothstep(0.35, 1.0, l);              // warm highlights
            col += vec3(-0.012, 0.006, 0.02) * (1.0 - smoothstep(0.0, 0.45, l));      // teal shadows
            col = mix(col, col * col * (3.0 - 2.0 * col), 0.3);                      // gentle S-curve
            col *= 1.0 - uVignette * smoothstep(0.1, 0.55, r2 * 2.0);

            col = pow(max(col, 0.0), vec3(1.0 / 2.2));
            col += (hash12(uv * uResolution + fract(uTime * 7.31) * 811.0) - 0.5) * uGrain; // film grain
            FragColor = vec4(col, 1.0);
        }
        """;

    private readonly FullscreenShader _ground;
    private readonly FullscreenShader _bright;
    private readonly FullscreenShader _blur;
    private readonly FullscreenShader _composite;
    private readonly GlVertexArray _emptyVao;

    private RenderTarget? _scene;
    private RenderTarget? _los;
    private RenderTarget? _bloomA;
    private RenderTarget? _bloomB;
    private int _width;
    private int _height;
    private readonly int _samples;

    // Cached uniform locations.
    private readonly int _gWorldMin, _gWorldMax, _gArenaHalf, _gPad;
    private readonly int _bScene, _bTexel, _bThreshold;
    private readonly int _blSource, _blStep;
    private readonly int _cScene, _cBloom, _cLos, _cLosTexel, _cWorldMin, _cWorldMax, _cEye, _cFacing, _cFovCos, _cAwareness, _cLosEnabled;
    private readonly int _cAmbient, _cLightCount, _cLightPos, _cLightColor, _cLightRadius;
    private readonly int _cFlashlight, _cFlashPos, _cFlashDir, _cTime, _cExposure, _cBloomStrength, _cGrain, _cVignette, _cAberration, _cResolution;

    public float2 ArenaHalf = new(24f, 16f);
    public float4 ConcretePad = new(6.2f, 3.2f, 13.8f, 8f);

    public RealismPipeline(int samples = 4)
    {
        _samples = samples;
        _ground = new FullscreenShader(GroundSource);
        _bright = new FullscreenShader(BrightSource);
        _blur = new FullscreenShader(BlurSource);
        _composite = new FullscreenShader(CompositeSource);
        _emptyVao = OpenGl.GenVertexArray();

        _gWorldMin = _ground.Location("uWorldMin");
        _gWorldMax = _ground.Location("uWorldMax");
        _gArenaHalf = _ground.Location("uArenaHalf");
        _gPad = _ground.Location("uPad");

        _bScene = _bright.Location("uScene");
        _bTexel = _bright.Location("uTexel");
        _bThreshold = _bright.Location("uThreshold");

        _blSource = _blur.Location("uSource");
        _blStep = _blur.Location("uStep");

        _cScene = _composite.Location("uScene");
        _cBloom = _composite.Location("uBloom");
        _cLos = _composite.Location("uLos");
        _cLosTexel = _composite.Location("uLosTexel");
        _cWorldMin = _composite.Location("uWorldMin");
        _cWorldMax = _composite.Location("uWorldMax");
        _cEye = _composite.Location("uEye");
        _cFacing = _composite.Location("uFacing");
        _cFovCos = _composite.Location("uFovCos");
        _cAwareness = _composite.Location("uAwareness");
        _cLosEnabled = _composite.Location("uLosEnabled");
        _cAmbient = _composite.Location("uAmbient");
        _cLightCount = _composite.Location("uLightCount");
        _cLightPos = _composite.Location("uLightPos");
        _cLightColor = _composite.Location("uLightColor");
        _cLightRadius = _composite.Location("uLightRadius");
        _cFlashlight = _composite.Location("uFlashlight");
        _cFlashPos = _composite.Location("uFlashPos");
        _cFlashDir = _composite.Location("uFlashDir");
        _cTime = _composite.Location("uTime");
        _cExposure = _composite.Location("uExposure");
        _cBloomStrength = _composite.Location("uBloomStrength");
        _cGrain = _composite.Location("uGrain");
        _cVignette = _composite.Location("uVignette");
        _cAberration = _composite.Location("uAberration");
        _cResolution = _composite.Location("uResolution");

        // Samplers never change units.
        _bright.Program.Uniform(_bScene, 0);
        _blur.Program.Uniform(_blSource, 0);
        _composite.Program.Uniform(_cScene, 0);
        _composite.Program.Uniform(_cBloom, 1);
        _composite.Program.Uniform(_cLos, 2);
    }

    /// <summary>(Re)creates targets when the framebuffer size changes. Not per frame.</summary>
    private void EnsureTargets(int width, int height)
    {
        if (width == _width && height == _height && _scene is not null)
            return;

        _scene?.Dispose();
        _los?.Dispose();
        _bloomA?.Dispose();
        _bloomB?.Dispose();

        _width = width;
        _height = height;
        _scene = new RenderTarget(width, height, OpenGl.GL_RGBA16F, OpenGl.GL_RGBA, OpenGl.GL_HALF_FLOAT, _samples);
        _los = new RenderTarget(width / 2, height / 2, OpenGl.GL_R8, OpenGl.GL_RED, OpenGl.GL_UNSIGNED_BYTE);
        _bloomA = new RenderTarget(width / 2, height / 2, OpenGl.GL_RGBA16F, OpenGl.GL_RGBA, OpenGl.GL_HALF_FLOAT);
        _bloomB = new RenderTarget(width / 2, height / 2, OpenGl.GL_RGBA16F, OpenGl.GL_RGBA, OpenGl.GL_HALF_FLOAT);
    }

    /// <summary>Binds the HDR scene target and paints the ground. Draw the world afterwards.</summary>
    public void BeginScene(int width, int height, float2 worldMin, float2 worldMax)
    {
        EnsureTargets(width, height);
        _scene!.BindForDrawing();
        OpenGl.Disable(GlCapability.Blend);
        _ground.Program.Uniform(_gWorldMin, worldMin);
        _ground.Program.Uniform(_gWorldMax, worldMax);
        _ground.Program.Uniform(_gArenaHalf, ArenaHalf);
        _ground.Program.Uniform(_gPad, ConcretePad);
        _ground.Draw(_emptyVao);
        OpenGl.Enable(GlCapability.Blend);
    }

    /// <summary>Resolves MSAA and binds the line-of-sight mask, cleared to "visible". Draw occluders in black.</summary>
    public void BeginLineOfSight()
    {
        _scene!.Resolve();
        _los!.BindForDrawing();
        OpenGl.ClearColor(new float4(1f, 1f, 1f, 1f));
        OpenGl.Clear(GlClearBit.Color);
        OpenGl.Disable(GlCapability.Blend);
    }

    /// <summary>Bloom plus the final composite into the default framebuffer.</summary>
    public void Composite(in RealismFrame frame, ReadOnlySpan<float2> lightPos, ReadOnlySpan<float3> lightColor, ReadOnlySpan<float> lightRadius, int lightCount)
    {
        OpenGl.Disable(GlCapability.Blend);

        // Bright pass at half resolution, then two separable blur iterations (wider glow).
        _bloomA!.BindForDrawing();
        _scene!.BindTexture(0);
        _bright.Program.Uniform(_bTexel, new float2(1f / _scene.Width, 1f / _scene.Height));
        _bright.Program.Uniform(_bThreshold, 1.0f);
        _bright.Draw(_emptyVao);

        var texel = new float2(1f / _bloomA.Width, 1f / _bloomA.Height);
        for (var pass = 0; pass < 2; pass++)
        {
            var spread = 1f + pass;
            _bloomB!.BindForDrawing();
            _bloomA.BindTexture(0);
            _blur.Program.Uniform(_blStep, new float2(texel.X * spread, 0f));
            _blur.Draw(_emptyVao);

            _bloomA.BindForDrawing();
            _bloomB.BindTexture(0);
            _blur.Program.Uniform(_blStep, new float2(0f, texel.Y * spread));
            _blur.Draw(_emptyVao);
        }

        // Composite to the window.
        OpenGl.BindFramebuffer(OpenGl.GL_FRAMEBUFFER, default);
        OpenGl.Viewport(0, 0, _width, _height);
        _scene.BindTexture(0);
        _bloomA.BindTexture(1);
        _los!.BindTexture(2);

        var p = _composite.Program;
        p.Uniform(_cLosTexel, new float2(1f / _los.Width, 1f / _los.Height));
        p.Uniform(_cWorldMin, frame.WorldMin);
        p.Uniform(_cWorldMax, frame.WorldMax);
        p.Uniform(_cEye, frame.Eye);
        p.Uniform(_cFacing, frame.Facing);
        p.Uniform(_cFovCos, MathF.Cos(60f * MathX.Deg)); // 120 degree field of view
        p.Uniform(_cAwareness, 2.2f);
        p.Uniform(_cLosEnabled, frame.LineOfSight ? 1 : 0);
        p.Uniform(_cAmbient, frame.Night ? new float3(0.05f, 0.065f, 0.11f) : new float3(1f, 0.99f, 0.96f));
        p.Uniform(_cLightCount, lightCount);
        if (lightCount > 0)
        {
            p.UniformArray(_cLightPos, lightPos[..lightCount]);
            p.UniformArray(_cLightColor, lightColor[..lightCount]);
            p.UniformArray(_cLightRadius, lightRadius[..lightCount]);
        }

        p.Uniform(_cFlashlight, frame.Flashlight ? 1 : 0);
        p.Uniform(_cFlashPos, frame.FlashlightPos);
        p.Uniform(_cFlashDir, frame.FlashlightDir);
        p.Uniform(_cTime, frame.Time);
        p.Uniform(_cExposure, frame.Night ? 1.3f : 0.95f);
        p.Uniform(_cBloomStrength, 0.9f);
        p.Uniform(_cGrain, frame.Night ? 0.06f : 0.035f);
        p.Uniform(_cVignette, 0.4f);
        p.Uniform(_cAberration, 0.006f);
        p.Uniform(_cResolution, new float2(_width, _height));
        _composite.Draw(_emptyVao);

        OpenGl.ActiveTexture(OpenGl.GL_TEXTURE0);
        OpenGl.Enable(GlCapability.Blend);
    }

    public void Dispose()
    {
        _scene?.Dispose();
        _los?.Dispose();
        _bloomA?.Dispose();
        _bloomB?.Dispose();
        OpenGl.DeleteVertexArrays([_emptyVao]);
        _ground.Dispose();
        _bright.Dispose();
        _blur.Dispose();
        _composite.Dispose();
    }
}
