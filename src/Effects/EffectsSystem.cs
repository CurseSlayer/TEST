using Brutal.Numerics;
using Milsim.Audio;
using Milsim.Core;
using Milsim.Rendering;

namespace Milsim.Effects;

public enum ParticleKind : byte
{
    Spark, // emissive, fast, short
    Dust, // grows, fades
    Splinter,
    Smoke,
    Flash, // muzzle flash, a few frames
}

public struct Particle
{
    public float2 Pos;
    public float2 Vel;
    public float Age;
    public float Life;
    public float Size;
    public float Drag;
    public float4 Color;
    public float2 Dir;
    public ParticleKind Kind;
}

public struct Tracer
{
    public float2 A;
    public float2 B;
    public float Age;
    public float Life;
    public bool Bright;
}

public struct Decal
{
    public float2 Pos;
    public float Size;
    public float4 Color;
}

/// <summary>A falling object with height: ejected brass, shotgun hulls, dropped magazines.</summary>
public struct Debris
{
    public float2 Pos;
    public float2 Vel;
    public float Z;
    public float Vz;
    public float Rot;
    public float Spin;
    public float Age;
    public int Bounces;
    public DebrisKind Kind;
}

public enum DebrisKind : byte
{
    Brass,
    PistolBrass,
    ShotgunHull,
    RifleMagazine,
    AkMagazine,
    PistolMagazine,
}

public struct Light
{
    public float2 Pos;
    public float3 Color;
    public float Radius;
    public float Age;
    public float Life;
}

/// <summary>
/// All short-lived visual effects in fixed ring buffers. Spawning overwrites the oldest entry,
/// so no effect ever allocates. Brass and magazines fall with real gravity, bounce, and play a
/// sound on their first impacts.
/// </summary>
public sealed class EffectsSystem
{
    public const int MaxLights = 8;

    private const float Gravity = 9.81f;
    private const float DebrisLifetime = 60f;

    private readonly Particle[] _particles = new Particle[1024];
    private readonly Tracer[] _tracers = new Tracer[64];
    private readonly Decal[] _decals = new Decal[512];
    private readonly Debris[] _debris = new Debris[256];
    private readonly Light[] _lights = new Light[16];
    private readonly Random _random = new(4242);
    private readonly AudioSystem _audio;

    private int _nextParticle, _nextTracer, _nextDecal, _nextDebris, _nextLight;
    private int _decalCount;

    // Output for the post-processor (filled by CollectLights).
    public readonly float2[] LightPositions = new float2[MaxLights];
    public readonly float3[] LightColors = new float3[MaxLights];
    public readonly float[] LightRadii = new float[MaxLights];
    public int LightCount;

    public EffectsSystem(AudioSystem audio) => _audio = audio;

    private float Rand(float min, float max) => min + _random.NextSingle() * (max - min);

    private float2 RandDir(float2 dir, float spread)
    {
        var angle = MathX.Angle(dir) + Rand(-spread, spread);
        return MathX.Dir(angle);
    }

    // ---------------------------------------------------------------- spawning

    public void Spawn(in Particle p)
    {
        _particles[_nextParticle] = p;
        _nextParticle = (_nextParticle + 1) % _particles.Length;
    }

    public void AddLight(float2 pos, float3 color, float radius, float life)
    {
        _lights[_nextLight] = new Light { Pos = pos, Color = color, Radius = radius, Life = life };
        _nextLight = (_nextLight + 1) % _lights.Length;
    }

    public void AddTracer(float2 a, float2 b, bool bright)
    {
        _tracers[_nextTracer] = new Tracer { A = a, B = b, Life = bright ? 0.09f : 0.04f, Bright = bright };
        _nextTracer = (_nextTracer + 1) % _tracers.Length;
    }

    public void MuzzleFlash(float2 muzzle, float2 dir, float size)
    {
        Spawn(new Particle { Pos = muzzle, Dir = dir, Life = 0.045f, Size = size, Kind = ParticleKind.Flash, Color = new float4(3f, 2.3f, 1.2f, 1f) });
        AddLight(muzzle + dir * 0.2f, new float3(4.5f, 3.2f, 1.6f) * size * 4f, 5f * size * 4f, 0.06f);

        // A little propellant smoke that lingers and drifts.
        for (var i = 0; i < 3; i++)
        {
            Spawn(new Particle
            {
                Pos = muzzle + dir * Rand(0.05f, 0.25f),
                Vel = RandDir(dir, 0.6f) * Rand(0.3f, 1.2f),
                Life = Rand(0.8f, 1.6f),
                Size = Rand(0.08f, 0.14f),
                Drag = 2.5f,
                Kind = ParticleKind.Smoke,
                Color = new float4(0.75f, 0.75f, 0.72f, 0.22f),
            });
        }
    }

    public void Impact(float2 point, float2 normal, float2 incoming, ImpactMaterial material)
    {
        var reflect = incoming - normal * (2f * float2.Dot(incoming, normal));
        switch (material)
        {
            case ImpactMaterial.Concrete:
                for (var i = 0; i < 5; i++)
                {
                    Spawn(new Particle
                    {
                        Pos = point,
                        Vel = RandDir(MathX.Lerp(0.5f, 1f, _random.NextSingle()) > 0.5f ? reflect : normal, 0.8f) * Rand(4f, 9f),
                        Life = Rand(0.08f, 0.2f),
                        Size = 0.015f,
                        Drag = 4f,
                        Kind = ParticleKind.Spark,
                        Color = new float4(3.2f, 2.0f, 0.8f, 1f),
                    });
                }

                Dust(point, normal, new float4(0.62f, 0.61f, 0.57f, 0.55f), 5);
                AddDecal(point - normal * 0.01f, Rand(0.025f, 0.04f), new float4(0.33f, 0.33f, 0.31f, 1f));
                AddLight(point + normal * 0.1f, new float3(2.5f, 1.6f, 0.7f), 1.3f, 0.05f);
                break;

            case ImpactMaterial.Wood:
                for (var i = 0; i < 4; i++)
                {
                    Spawn(new Particle
                    {
                        Pos = point,
                        Vel = RandDir(normal, 0.9f) * Rand(2f, 5f),
                        Life = Rand(0.3f, 0.6f),
                        Size = Rand(0.02f, 0.04f),
                        Drag = 5f,
                        Kind = ParticleKind.Splinter,
                        Color = new float4(0.62f, 0.5f, 0.32f, 1f),
                    });
                }

                Dust(point, normal, new float4(0.55f, 0.46f, 0.32f, 0.45f), 3);
                AddDecal(point - normal * 0.01f, Rand(0.03f, 0.045f), new float4(0.22f, 0.18f, 0.12f, 1f));
                break;

            case ImpactMaterial.Sand:
                Dust(point, normal, new float4(0.72f, 0.63f, 0.46f, 0.6f), 7);
                AddDecal(point - normal * 0.01f, Rand(0.035f, 0.05f), new float4(0.47f, 0.4f, 0.28f, 1f));
                break;

            case ImpactMaterial.Ground:
                Dust(point, -incoming, new float4(0.5f, 0.44f, 0.35f, 0.5f), 4);
                break;
        }
    }

    private void Dust(float2 point, float2 normal, float4 color, int count)
    {
        for (var i = 0; i < count; i++)
        {
            Spawn(new Particle
            {
                Pos = point + normal * 0.03f,
                Vel = RandDir(normal, 1.1f) * Rand(0.6f, 2.5f),
                Life = Rand(0.5f, 1.2f),
                Size = Rand(0.05f, 0.1f),
                Drag = 4f,
                Kind = ParticleKind.Dust,
                Color = color,
            });
        }
    }

    private void AddDecal(float2 pos, float size, float4 color)
    {
        _decals[_nextDecal] = new Decal { Pos = pos, Size = size, Color = color };
        _nextDecal = (_nextDecal + 1) % _decals.Length;
        _decalCount = Math.Min(_decalCount + 1, _decals.Length);
    }

    /// <summary>Ejects a case from the port: to the right of the weapon, slightly back, spinning.</summary>
    public void EjectCasing(float2 port, float2 weaponDir, float height, DebrisKind kind)
    {
        var right = MathX.Right(weaponDir);
        var speed = kind == DebrisKind.ShotgunHull ? Rand(1.6f, 2.4f) : Rand(2.4f, 3.6f);
        SpawnDebris(new Debris
        {
            Pos = port,
            Vel = (right * 0.9f - weaponDir * 0.25f + MathX.Dir(Rand(0f, MathF.Tau)) * 0.15f) * speed,
            Z = height,
            Vz = Rand(1.2f, 2.2f),
            Rot = Rand(0f, MathF.Tau),
            Spin = Rand(-25f, 25f),
            Kind = kind,
        });
    }

    public void DropMagazine(float2 pos, float2 weaponDir, float height, DebrisKind kind)
    {
        SpawnDebris(new Debris
        {
            Pos = pos,
            Vel = weaponDir * Rand(0.1f, 0.4f),
            Z = height,
            Vz = -0.3f,
            Rot = MathX.Angle(weaponDir),
            Spin = Rand(-4f, 4f),
            Kind = kind,
        });
    }

    private void SpawnDebris(in Debris d)
    {
        _debris[_nextDebris] = d;
        _debris[_nextDebris].Age = 1e-4f;
        _nextDebris = (_nextDebris + 1) % _debris.Length;
    }

    // ---------------------------------------------------------------- simulation

    public void Update(float dt)
    {
        for (var i = 0; i < _particles.Length; i++)
        {
            ref var p = ref _particles[i];
            if (p.Life <= 0f)
                continue;
            p.Age += dt;
            if (p.Age >= p.Life)
            {
                p.Life = 0f;
                continue;
            }

            p.Pos += p.Vel * dt;
            p.Vel *= MathF.Exp(-p.Drag * dt);
            if (p.Kind is ParticleKind.Dust or ParticleKind.Smoke)
                p.Size += dt * (p.Kind == ParticleKind.Smoke ? 0.25f : 0.12f);
        }

        for (var i = 0; i < _tracers.Length; i++)
        {
            ref var t = ref _tracers[i];
            if (t.Life > 0f)
            {
                t.Age += dt;
                if (t.Age >= t.Life)
                    t.Life = 0f;
            }
        }

        for (var i = 0; i < _lights.Length; i++)
        {
            ref var l = ref _lights[i];
            if (l.Life > 0f)
            {
                l.Age += dt;
                if (l.Age >= l.Life)
                    l.Life = 0f;
            }
        }

        for (var i = 0; i < _debris.Length; i++)
        {
            ref var d = ref _debris[i];
            if (d.Age <= 0f)
                continue; // empty slot (live debris always has Age > 0)

            d.Age += dt;
            if (d.Age > DebrisLifetime)
            {
                d = default;
                continue;
            }

            if (d.Z > 0f || d.Vz > 0f)
            {
                d.Vz -= Gravity * dt;
                d.Z += d.Vz * dt;
                d.Pos += d.Vel * dt;
                d.Rot += d.Spin * dt;
                if (d.Z <= 0f)
                {
                    d.Z = 0f;
                    var hitSpeed = -d.Vz;
                    if (d.Bounces < 2 && hitSpeed > 0.8f)
                    {
                        PlayLanding(d, hitSpeed);
                        d.Vz = hitSpeed * (IsMagazine(d.Kind) ? 0.15f : 0.35f);
                        d.Vel *= 0.45f;
                        d.Spin *= 0.5f;
                        d.Bounces++;
                    }
                    else
                    {
                        if (d.Bounces == 0)
                            PlayLanding(d, hitSpeed);
                        d.Vz = 0f;
                        d.Bounces = 3;
                    }
                }
            }
            else if (d.Vel.LengthSquared() > 1e-4f)
            {
                // Sliding / rolling on the ground.
                d.Pos += d.Vel * dt;
                d.Vel *= MathF.Exp(-6f * dt);
                d.Rot += d.Spin * dt;
                d.Spin *= MathF.Exp(-6f * dt);
            }
        }
    }

    private static bool IsMagazine(DebrisKind kind) =>
        kind is DebrisKind.RifleMagazine or DebrisKind.AkMagazine or DebrisKind.PistolMagazine;

    private void PlayLanding(in Debris d, float speed)
    {
        var gain = MathF.Min(1f, speed / 4f) * (d.Bounces == 0 ? 0.55f : 0.3f);
        var id = d.Kind switch
        {
            DebrisKind.ShotgunHull => SoundId.CasingShell,
            DebrisKind.RifleMagazine or DebrisKind.AkMagazine or DebrisKind.PistolMagazine => SoundId.ImpactSand,
            _ => SoundId.CasingBrass,
        };
        _audio.Play(id, d.Pos, gain, IsMagazine(d.Kind) ? 1.6f : 1f, 0.1f);
    }

    /// <summary>The brightest live lights, for the lighting pass.</summary>
    public void CollectLights()
    {
        LightCount = 0;
        for (var i = 0; i < _lights.Length && LightCount < MaxLights; i++)
        {
            ref var l = ref _lights[i];
            if (l.Life <= 0f)
                continue;
            var fade = 1f - l.Age / l.Life;
            LightPositions[LightCount] = l.Pos;
            LightColors[LightCount] = l.Color * (fade * fade);
            LightRadii[LightCount] = l.Radius;
            LightCount++;
        }
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Brass and magazines on the ground (drawn under characters).</summary>
    public void DrawDebris(PrimitiveRenderer r, float2 shadowOffset)
    {
        for (var i = 0; i < _debris.Length; i++)
        {
            ref var d = ref _debris[i];
            if (d.Age <= 0f)
                continue;

            var fade = d.Age > DebrisLifetime - 3f ? (DebrisLifetime - d.Age) / 3f : 1f;
            var dir = MathX.Dir(d.Rot);
            var lift = 1f + d.Z * 0.25f; // closer to the camera = drawn a touch larger
            if (d.Z > 0.02f)
                r.Rect(d.Pos + shadowOffset * d.Z, 0.02f, 0.008f, dir, new float4(0f, 0f, 0f, 0.25f * fade));

            switch (d.Kind)
            {
                case DebrisKind.Brass:
                    r.Rect(d.Pos, 0.024f * lift, 0.0055f * lift, dir, new float4(0.86f, 0.66f, 0.3f, fade));
                    break;
                case DebrisKind.PistolBrass:
                    r.Rect(d.Pos, 0.011f * lift, 0.0055f * lift, dir, new float4(0.86f, 0.66f, 0.3f, fade));
                    break;
                case DebrisKind.ShotgunHull:
                    r.Rect(d.Pos, 0.034f * lift, 0.011f * lift, dir, new float4(0.66f, 0.13f, 0.1f, fade));
                    r.Rect(d.Pos - dir * 0.026f * lift, 0.009f * lift, 0.0115f * lift, dir, new float4(0.78f, 0.62f, 0.32f, fade));
                    break;
                case DebrisKind.RifleMagazine:
                    r.Rect(d.Pos, 0.09f * lift, 0.017f * lift, dir, new float4(0.16f, 0.16f, 0.15f, fade));
                    break;
                case DebrisKind.AkMagazine:
                    r.Rect(d.Pos, 0.1f * lift, 0.017f * lift, dir, new float4(0.42f, 0.24f, 0.14f, fade));
                    break;
                case DebrisKind.PistolMagazine:
                    r.Rect(d.Pos, 0.055f * lift, 0.012f * lift, dir, new float4(0.12f, 0.12f, 0.12f, fade));
                    break;
            }
        }
    }

    /// <summary>Bullet chips on cover (drawn on top of cover).</summary>
    public void DrawDecals(PrimitiveRenderer r)
    {
        for (var i = 0; i < _decalCount; i++)
        {
            ref var d = ref _decals[i];
            r.Circle(d.Pos, d.Size * 1.6f, new float4(d.Color.X * 1.4f, d.Color.Y * 1.4f, d.Color.Z * 1.4f, 0.35f));
            r.Circle(d.Pos, d.Size, d.Color);
        }
    }

    /// <summary>Particles, smoke and tracers (drawn over the scene; sparks and flashes are HDR for bloom).</summary>
    public void DrawAir(PrimitiveRenderer r)
    {
        for (var i = 0; i < _particles.Length; i++)
        {
            ref var p = ref _particles[i];
            if (p.Life <= 0f)
                continue;
            var t = p.Age / p.Life;
            var color = p.Color;
            switch (p.Kind)
            {
                case ParticleKind.Spark:
                {
                    var tail = p.Vel * 0.012f;
                    color.W = 1f - t;
                    r.Line(p.Pos - tail, p.Pos, p.Size, color);
                    break;
                }

                case ParticleKind.Splinter:
                    color.W = 1f - t * t;
                    r.Rect(p.Pos, p.Size, p.Size * 0.3f, float2.NormalizeOrZero(p.Vel + new float2(1e-4f, 0f)), color);
                    break;

                case ParticleKind.Dust:
                case ParticleKind.Smoke:
                    color.W *= (1f - t) * (1f - t);
                    r.Circle(p.Pos, p.Size, color);
                    break;

                case ParticleKind.Flash:
                {
                    var a = 1f - t;
                    color.W = a;
                    var side = MathX.Left(p.Dir);
                    r.Ellipse(p.Pos + p.Dir * (p.Size * 0.9f), p.Size * 1.1f, p.Size * 0.35f, p.Dir, color);
                    r.Triangle(p.Pos + side * (p.Size * 0.15f), p.Pos - side * (p.Size * 0.15f), p.Pos + side * (p.Size * 0.6f) + p.Dir * (p.Size * 0.4f), color);
                    r.Triangle(p.Pos + side * (p.Size * 0.15f), p.Pos - side * (p.Size * 0.15f), p.Pos - side * (p.Size * 0.6f) + p.Dir * (p.Size * 0.4f), color);
                    r.Circle(p.Pos + p.Dir * (p.Size * 0.4f), p.Size * 0.45f, new float4(4f, 3.6f, 2.6f, a));
                    break;
                }
            }
        }

        for (var i = 0; i < _tracers.Length; i++)
        {
            ref var tr = ref _tracers[i];
            if (tr.Life <= 0f)
                continue;
            var fade = 1f - tr.Age / tr.Life;
            if (tr.Bright)
            {
                r.Line(tr.A, tr.B, 0.035f, new float4(2.8f, 1.6f, 0.6f, fade));
            }
            else
            {
                // Untraced rounds: a faint heat-shimmer streak for feedback.
                r.Line(tr.A, tr.B, 0.012f, new float4(1.6f, 1.4f, 1.0f, 0.35f * fade));
            }
        }
    }
}

public enum ImpactMaterial : byte
{
    Concrete,
    Wood,
    Sand,
    Ground,
}
