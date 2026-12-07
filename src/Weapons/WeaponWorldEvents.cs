using Milsim.Audio;
using Milsim.Core;
using Milsim.Effects;
using Milsim.Entities;

namespace Milsim.Weapons;

/// <summary>
/// Connects weapon timeline events to the world: sounds come from the weapon's current position,
/// brass flies out of the ejection port, and empty magazines fall from the magwell.
/// </summary>
public sealed class WeaponWorldEvents : IWeaponEvents
{
    private readonly AudioSystem _audio;
    private readonly EffectsSystem _effects;
    private readonly ProceduralBody _rig;

    public WeaponWorldEvents(AudioSystem audio, EffectsSystem effects, ProceduralBody rig)
    {
        _audio = audio;
        _effects = effects;
        _rig = rig;
    }

    public void PlayWeaponSound(SoundId id, float gain = 1f) => _audio.Play(id, MathX.Xy(_rig.Grip), gain, 1f, 0.05f);

    public void EjectCasing(WeaponDef def)
    {
        var port = _rig.Stock + _rig.WeaponAxis * (def.GripDistance + (def.Action == ActionType.Pistol ? 0.08f : 0.1f));
        var kind = def.Action switch
        {
            ActionType.PumpShotgun => DebrisKind.ShotgunHull,
            ActionType.Pistol => DebrisKind.PistolBrass,
            _ => def.Caliber.StartsWith("9x19", StringComparison.Ordinal) ? DebrisKind.PistolBrass : DebrisKind.Brass,
        };
        _effects.EjectCasing(MathX.Xy(port), _rig.WeaponDirection, port.Z, kind);
    }

    public void DropMagazine(WeaponDef def)
    {
        var magwell = _rig.AnchorPosition(HandAnchor.Magwell);
        var kind = def.Look switch
        {
            WeaponLook.Ak => DebrisKind.AkMagazine,
            WeaponLook.Pistol => DebrisKind.PistolMagazine,
            _ => DebrisKind.RifleMagazine,
        };
        _effects.DropMagazine(MathX.Xy(magwell), _rig.WeaponDirection, magwell.Z, kind);
    }
}
