using Brutal.Numerics;
using Milsim.Audio;
using Milsim.Core;
using Milsim.Effects;
using Milsim.Entities;
using Milsim.Physics;

namespace Milsim.Weapons;

/// <summary>
/// Hitscan ballistics: at 375-910 m/s a round crosses this arena in well under a frame, so each
/// shot is resolved instantly as a chain of up to four ray segments:
/// <list type="bullet">
/// <item>Wood (crates) is penetrated by rifle and SMG rounds; the round continues from the exit.</item>
/// <item>Concrete and walls stop everything, but a grazing hit (over ~70 degrees from the normal)
/// can ricochet off with a random scatter.</item>
/// <item>Sandbags stop everything.</item>
/// </list>
/// Every impact spawns material-specific effects and a positional sound.
/// </summary>
public sealed class Ballistics
{
    private const float MaxRange = 250f;

    private readonly PhysicsWorld _physics;
    private readonly Arena _arena;
    private readonly EffectsSystem _effects;
    private readonly AudioSystem _audio;
    private readonly Random _random = new(9001);

    private int _roundsFired;

    public Ballistics(PhysicsWorld physics, Arena arena, EffectsSystem effects, AudioSystem audio)
    {
        _physics = physics;
        _arena = arena;
        _effects = effects;
        _audio = audio;
    }

    private float Rand(float min, float max) => min + _random.NextSingle() * (max - min);

    /// <summary>Fires one shot (all pellets) from the muzzle along <paramref name="direction"/>.</summary>
    /// <param name="spread">Half-angle cone (radians) for this shot: base, movement and bloom.</param>
    public void Fire(float2 muzzle, float2 direction, WeaponDef def, float spread)
    {
        _roundsFired++;
        var baseAngle = MathX.Angle(direction);
        var shotAngle = baseAngle + Gaussian() * spread;
        for (var p = 0; p < def.Pellets; p++)
        {
            var angle = def.Pellets > 1 ? shotAngle + Gaussian() * def.PelletSpread : shotAngle;
            // Every 4th rifle round is a tracer, as in a standard 4:1 belt/magazine mix.
            var bright = def.Pellets == 1 && (_roundsFired % 4 == 0 || def.Action == ActionType.BoltAction);
            TraceRound(muzzle, MathX.Dir(angle), def.Penetration * (def.Pellets > 1 ? 0.15f : 1f), bright && p == 0);
        }
    }

    private void TraceRound(float2 origin, float2 dir, float power, bool tracer)
    {
        var remaining = MaxRange;
        var start = origin;
        for (var segment = 0; segment < 4 && remaining > 0.5f; segment++)
        {
            var translation = dir * remaining;
            if (!_physics.RayCast(start, translation, CollisionLayers.BulletMask, out var point, out var normal, out var fraction, out var shape))
            {
                _effects.AddTracer(start, start + translation, tracer);
                return;
            }

            _effects.AddTracer(start, point, tracer);
            remaining -= remaining * fraction;
            _arena.TryFindObstacle(shape, out var kind);

            switch (kind)
            {
                case CoverKind.Crate:
                {
                    _effects.Impact(point, normal, dir, ImpactMaterial.Wood);
                    _audio.Play(SoundId.ImpactWood, point, 0.9f);
                    if (power < 0.45f)
                        return;

                    // Through the boards: find the far face by casting back from beyond the crate.
                    const float probe = 1.8f;
                    if (_physics.RayCast(point + dir * probe, -dir * probe, CollisionLayers.BulletMask, out var exit, out var exitNormal, out _, out _))
                    {
                        _effects.Impact(exit, exitNormal, -dir, ImpactMaterial.Wood);
                        start = exit + dir * 0.01f;
                    }
                    else
                    {
                        start = point + dir * 0.05f;
                    }

                    power -= 0.4f;
                    dir = MathX.Dir(MathX.Angle(dir) + Rand(-0.03f, 0.03f)); // deflected slightly
                    break;
                }

                case CoverKind.Sandbags:
                    _effects.Impact(point, normal, dir, ImpactMaterial.Sand);
                    _audio.Play(SoundId.ImpactSand, point, 0.9f);
                    return;

                default: // concrete, walls
                {
                    _effects.Impact(point, normal, dir, ImpactMaterial.Concrete);
                    _audio.Play(SoundId.ImpactConcrete, point, 0.9f);

                    var cosIncidence = -float2.Dot(dir, normal);
                    if (cosIncidence < 0.34f && _random.NextSingle() < 0.65f)
                    {
                        var reflected = dir - normal * (2f * float2.Dot(dir, normal));
                        dir = MathX.Dir(MathX.Angle(reflected) + Rand(-0.12f, 0.12f));
                        start = point + normal * 0.01f;
                        remaining *= 0.4f;
                        power *= 0.5f;
                        _audio.Play(SoundId.Ricochet, point, 0.8f, 1f, 0.15f);
                        tracer = false;
                        break;
                    }

                    return;
                }
            }
        }
    }

    /// <summary>Approximately normal deviate (sum of uniforms), clipped to +/-2.5 sigma.</summary>
    private float Gaussian()
    {
        var sum = _random.NextSingle() + _random.NextSingle() + _random.NextSingle() - 1.5f;
        return Math.Clamp(sum * 2f, -2.5f, 2.5f) * 0.5f;
    }
}
