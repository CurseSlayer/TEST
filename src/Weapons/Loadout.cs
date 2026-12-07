using Milsim.Audio;
using Milsim.Core;
using Milsim.Entities;

namespace Milsim.Weapons;

/// <summary>
/// The weapons a soldier carries and which one is in hand. Switching drops the current weapon to
/// low ready, swaps it at the bottom of the motion, and raises the new one. Each frame
/// <see cref="ApplyPose"/> copies the active weapon's geometry and manipulation pose onto the rig.
/// </summary>
public sealed class Loadout
{
    private const float SwitchDuration = 0.7f;

    public readonly Weapon[] Weapons;

    public int Current { get; private set; }
    public Weapon Active => Weapons[Current];
    public bool IsSwitching => _switchTarget >= 0;

    private int _switchTarget = -1;
    private float _switchTime;
    private bool _swapped;

    public Loadout(WeaponDef[] defs)
    {
        Weapons = new Weapon[defs.Length];
        for (var i = 0; i < defs.Length; i++)
            Weapons[i] = new Weapon(defs[i]);
    }

    public void RequestSwitch(int index, IWeaponEvents events)
    {
        if (index < 0 || index >= Weapons.Length || index == Current || IsSwitching)
            return;

        Active.Interrupt();
        _switchTarget = index;
        _switchTime = 0f;
        _swapped = false;
        events.PlayWeaponSound(SoundId.Foley, 0.6f);
    }

    /// <summary>Advances switching and the active weapon. Returns rounds fired this frame.</summary>
    public int Update(float dt, in WeaponInput input, bool triggerBlocked, IWeaponEvents events)
    {
        if (IsSwitching)
        {
            _switchTime += dt;
            if (!_swapped && _switchTime >= SwitchDuration * 0.45f)
            {
                _swapped = true;
                Current = _switchTarget;
                events.PlayWeaponSound(SoundId.Foley, 0.5f);
            }

            if (_switchTime >= SwitchDuration)
                _switchTarget = -1;

            // Keep the new weapon's timers ticking, but no trigger while it comes up.
            return Active.Update(dt, default, true, events);
        }

        return Active.Update(dt, input, triggerBlocked, events);
    }

    /// <summary>0..1 low-ready weight from switching (down, swap, back up).</summary>
    public float SwitchLowReady
    {
        get
        {
            if (!IsSwitching)
                return 0f;
            var t = _switchTime / SwitchDuration;
            return t < 0.45f ? MathX.SmoothStep(t / 0.45f) : 1f - MathX.SmoothStep((t - 0.45f) / 0.55f);
        }
    }

    public void ApplyPose(ProceduralBody rig)
    {
        var w = Active;
        var d = w.Def;
        rig.RifleLength = d.Length;
        rig.GripDistance = d.GripDistance;
        rig.GuardDistance = d.GuardDistance;
        rig.MagwellOffset = d.MagwellOffset;
        rig.ChargeAlong = d.ChargeAlong;
        rig.ChargeSide = d.ChargeSide;
        rig.PistolHold = d.Action == ActionType.Pistol;
        rig.Blade = d.BladeDegrees * MathX.Deg;
        rig.ForcedLowReady = SwitchLowReady;
        rig.ReloadPose = w.ReloadPose;
        rig.PumpTravel = w.PumpTravel;
        rig.BoltTravel = w.BoltTravel;
        rig.SupportFrom = w.SupportFrom;
        rig.SupportTo = w.SupportTo;
        rig.SupportT = w.SupportT;
        rig.RightFrom = w.RightFrom;
        rig.RightTo = w.RightTo;
        rig.RightT = w.RightT;
    }
}
