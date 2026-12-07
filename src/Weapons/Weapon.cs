using Milsim.Audio;
using Milsim.Core;
using Milsim.Entities;

namespace Milsim.Weapons;

/// <summary>Side effects a weapon asks the world for (sounds at the weapon, brass, dropped mags).</summary>
public interface IWeaponEvents
{
    void PlayWeaponSound(SoundId id, float gain = 1f);
    void EjectCasing(WeaponDef def);
    void DropMagazine(WeaponDef def);
}

public enum WeaponActivity : byte
{
    Idle,
    Reload, // box magazine change
    LoadOpen, // bolt action: open the bolt before loading rounds
    LoadShell, // one shell / round into the tube or internal box
    LoadReturn, // pump: support hand back to the fore-end
    LoadClose, // bolt action: close the bolt, chambering a round
    Cycle, // pump or bolt worked after a shot
}

/// <summary>Per-frame trigger and handling intent for the active weapon.</summary>
public struct WeaponInput
{
    public bool FireHeld;
    public bool FirePressed;
    public bool ReloadPressed;
    public bool ModePressed;
}

/// <summary>
/// One carried firearm: its rounds, chamber, fire mode and manipulation state. Manipulations
/// run on a timeline that drives the hand anchors of the IK rig (support hand to the magwell, the
/// pouch, the charging handle...) and fires the matching sound and ammo events at the moment the
/// hand gets there. Milsim rules: partially used magazines are kept and reused, a tactical reload
/// keeps the round in the chamber (capacity + 1), and empty magazines are dropped.
/// </summary>
public sealed class Weapon
{
    private readonly struct HandPhase(float start, float end, HandAnchor from, HandAnchor to)
    {
        public readonly float Start = start;
        public readonly float End = end;
        public readonly HandAnchor From = from;
        public readonly HandAnchor To = to;
    }

    // Box-magazine timelines (fractions of the reload duration). Guard stands for the support
    // hand's rest position (the handguard, or the grip for a pistol).
    private static readonly HandPhase[] TacticalPhases =
    [
        new(0.00f, 0.16f, HandAnchor.Guard, HandAnchor.Magwell),
        new(0.16f, 0.40f, HandAnchor.Magwell, HandAnchor.Pouch),
        new(0.40f, 0.52f, HandAnchor.Pouch, HandAnchor.Pouch),
        new(0.52f, 0.76f, HandAnchor.Pouch, HandAnchor.Magwell),
        new(0.76f, 0.80f, HandAnchor.Magwell, HandAnchor.Magwell),
        new(0.80f, 1.00f, HandAnchor.Magwell, HandAnchor.Guard),
    ];

    private static readonly HandPhase[] EmptyPhases =
    [
        new(0.00f, 0.12f, HandAnchor.Guard, HandAnchor.Magwell),
        new(0.12f, 0.32f, HandAnchor.Magwell, HandAnchor.Pouch),
        new(0.32f, 0.42f, HandAnchor.Pouch, HandAnchor.Pouch),
        new(0.42f, 0.62f, HandAnchor.Pouch, HandAnchor.Magwell),
        new(0.62f, 0.66f, HandAnchor.Magwell, HandAnchor.Magwell),
        new(0.66f, 0.76f, HandAnchor.Magwell, HandAnchor.ChargingHandle),
        new(0.76f, 0.84f, HandAnchor.ChargingHandle, HandAnchor.ChargingHandle),
        new(0.84f, 1.00f, HandAnchor.ChargingHandle, HandAnchor.Guard),
    ];

    // Explicit static constructor: the timeline tables are built when the first weapon is created
    // (startup) instead of lazily on the first reload, which would allocate mid-game.
    static Weapon()
    {
    }

    public readonly WeaponDef Def;

    /// <summary>Rounds in each carried magazine; -1 marks a magazine that was dropped.</summary>
    public readonly int[] Magazines;

    public int Inserted;
    public int Tube;
    public int Loose;
    public bool Chambered;
    public FireModes Mode = FireModes.Semi;
    public float Bloom;

    public WeaponActivity Activity { get; private set; }
    public float ActivityProgress => _duration > 0f ? MathX.Saturate(_time / _duration) : 0f;

    public bool MagAttached { get; private set; } = true;
    public bool MagInHand { get; private set; }

    // Pose for the rig.
    public HandAnchor SupportFrom = HandAnchor.Guard;
    public HandAnchor SupportTo = HandAnchor.Guard;
    public float SupportT = 1f;
    public HandAnchor RightFrom = HandAnchor.Grip;
    public HandAnchor RightTo = HandAnchor.Grip;
    public float RightT = 1f;
    public float ReloadPose;
    public float PumpTravel;
    public float BoltTravel;

    private float _cooldown;
    private float _time;
    private float _duration;
    private int _events; // bit i set = timeline event i already fired
    private bool _emptyReload;
    private int _incoming = -1; // magazine being inserted
    private bool _stopLoading;
    private HandAnchor _shellFrom;

    public Weapon(WeaponDef def)
    {
        Def = def;
        Magazines = new int[Math.Max(1, def.Magazines)];
        for (var i = 0; i < Magazines.Length; i++)
            Magazines[i] = def.Capacity;

        if (def.Action is ActionType.PumpShotgun or ActionType.BoltAction)
        {
            Tube = def.Capacity;
            Loose = def.LooseRounds;
        }
        else
        {
            Inserted = 0;
            Magazines[0] = def.Capacity - 1; // one round already chambered
        }

        Chambered = true;
        if (def.Action is ActionType.PumpShotgun or ActionType.BoltAction)
            Tube--; // the chambered round came from the tube
    }

    public bool IsBoxFed => Def.Action is ActionType.BoxMagazine or ActionType.Pistol;

    public bool IsBusy => Activity != WeaponActivity.Idle;

    /// <summary>Rounds ready to fire without a reload (chamber + magazine/tube).</summary>
    public int RoundsInGun =>
        (Chambered ? 1 : 0) + (IsBoxFed ? (Inserted >= 0 && MagAttached ? Math.Max(0, Magazines[Inserted]) : 0) : Tube);

    /// <summary>Advances the weapon. Returns the number of rounds fired this frame.</summary>
    public int Update(float dt, in WeaponInput input, bool triggerBlocked, IWeaponEvents events)
    {
        Bloom *= MathF.Exp(-dt / 0.25f);
        _cooldown -= dt;

        if (input.ModePressed && Activity == WeaponActivity.Idle && Def.HasMode(FireModes.Semi) && Def.HasMode(FireModes.Auto))
        {
            Mode = Mode == FireModes.Semi ? FireModes.Auto : FireModes.Semi;
            events.PlayWeaponSound(SoundId.Selector, 0.6f);
        }

        if (input.ReloadPressed)
            TryStartReload(events);

        // Firing interrupts shell-by-shell loading once the shell in hand is in.
        if (input.FirePressed && Chambered && Activity == WeaponActivity.LoadShell)
            _stopLoading = true;

        UpdateActivity(dt, events);

        var shots = 0;
        if (Activity == WeaponActivity.Idle && !triggerBlocked)
        {
            var trigger = Mode == FireModes.Auto ? input.FireHeld : input.FirePressed;
            if (!input.FireHeld && _cooldown < 0f)
                _cooldown = 0f; // no stored-up shots while the trigger is released

            while (trigger && _cooldown <= 0f && shots < 4)
            {
                if (!Chambered)
                {
                    if (input.FirePressed)
                        OnDryFire(events);
                    break;
                }

                Shoot(events);
                shots++;
                _cooldown += Def.SecondsPerRound;
                if (Mode != FireModes.Auto || Activity != WeaponActivity.Idle)
                    break;
            }
        }

        return shots;
    }

    /// <summary>Cancels any manipulation (weapon switched away). Rounds already moved stay moved.</summary>
    public void Interrupt()
    {
        if (Activity == WeaponActivity.Reload && !MagAttached)
        {
            // Fumbled mid-change: the new magazine goes in on the next draw.
            MagAttached = true;
            MagInHand = false;
            if (_incoming >= 0)
                Inserted = _incoming;
        }

        if (Activity == WeaponActivity.Cycle && !Chambered)
        {
            // The action closes on whatever is left when the weapon is stowed.
            if (Tube > 0)
            {
                Tube--;
                Chambered = true;
            }
        }

        Activity = WeaponActivity.Idle;
        ResetPose();
    }

    private void Shoot(IWeaponEvents events)
    {
        Chambered = false;
        Bloom += Def.BloomPerShot;

        switch (Def.Action)
        {
            case ActionType.BoxMagazine:
            case ActionType.Pistol:
                events.EjectCasing(Def);
                if (Inserted >= 0 && Magazines[Inserted] > 0)
                {
                    Magazines[Inserted]--;
                    Chambered = true;
                }

                break;

            case ActionType.PumpShotgun:
            case ActionType.BoltAction:
                Begin(WeaponActivity.Cycle, Def.CycleTime);
                break;
        }
    }

    private void OnDryFire(IWeaponEvents events)
    {
        events.PlayWeaponSound(SoundId.DryFire, 0.8f);
        _cooldown = 0.25f;

        // Manual actions: pressing the trigger on an empty chamber works the action if rounds remain.
        if (!IsBoxFed && Tube > 0)
            Begin(WeaponActivity.Cycle, Def.CycleTime);
    }

    private void TryStartReload(IWeaponEvents events)
    {
        if (Activity != WeaponActivity.Idle)
            return;

        if (IsBoxFed)
        {
            var best = BestSpareMagazine();
            if (best < 0)
                return; // nothing to load
            if (Inserted >= 0 && Magazines[Inserted] >= Def.Capacity)
                return; // already full

            _incoming = best;
            _emptyReload = !Chambered;
            Begin(WeaponActivity.Reload, _emptyReload ? Def.EmptyReload : Def.TacticalReload);
            events.PlayWeaponSound(SoundId.Foley, 0.5f);
            return;
        }

        if (Tube >= Def.Capacity || Loose <= 0)
            return;

        _stopLoading = false;
        if (Def.Action == ActionType.BoltAction)
        {
            Begin(WeaponActivity.LoadOpen, 0.4f);
        }
        else
        {
            _shellFrom = HandAnchor.Guard;
            Begin(WeaponActivity.LoadShell, Def.ShellLoadTime);
        }
    }

    private int BestSpareMagazine()
    {
        var best = -1;
        for (var i = 0; i < Magazines.Length; i++)
        {
            if (i == Inserted || Magazines[i] <= 0)
                continue;
            if (best < 0 || Magazines[i] > Magazines[best])
                best = i;
        }

        return best;
    }

    private void Begin(WeaponActivity activity, float duration)
    {
        Activity = activity;
        _time = 0f;
        _duration = MathF.Max(0.05f, duration);
        _events = 0;
    }

    /// <summary>True exactly once, when the timeline first passes <paramref name="at"/>.</summary>
    private bool Event(int index, float t, float at)
    {
        if (t < at || (_events & (1 << index)) != 0)
            return false;
        _events |= 1 << index;
        return true;
    }

    private void UpdateActivity(float dt, IWeaponEvents events)
    {
        if (Activity == WeaponActivity.Idle)
        {
            ResetPose();
            return;
        }

        _time += dt;
        var t = MathX.Saturate(_time / _duration);
        var rest = Def.Action == ActionType.Pistol ? HandAnchor.PistolSupport : HandAnchor.Guard;

        switch (Activity)
        {
            case WeaponActivity.Reload:
                UpdateMagazineChange(t, rest, events);
                break;

            case WeaponActivity.Cycle:
                if (Def.Action == ActionType.PumpShotgun)
                    UpdatePump(t, events);
                else
                    UpdateBolt(t, events);
                break;

            case WeaponActivity.LoadOpen:
                ReloadPose = 0.5f * MathX.SmoothStep(t);
                SetRight(HandAnchor.Grip, HandAnchor.BoltHandle, t / 0.35f);
                BoltTravel = MathX.SmoothStep(MathX.Saturate((t - 0.35f) / 0.45f));
                if (Event(0, t, 0.4f))
                {
                    events.PlayWeaponSound(SoundId.BoltOpen);
                    if (Chambered)
                    {
                        // The unfired round goes back on top of the stack.
                        Chambered = false;
                        Tube++;
                    }
                }

                if (t >= 1f)
                {
                    _shellFrom = HandAnchor.Guard;
                    Begin(WeaponActivity.LoadShell, Def.ShellLoadTime);
                }

                break;

            case WeaponActivity.LoadShell:
                ReloadPose = Def.Action == ActionType.BoltAction ? 0.5f : 0.6f;
                if (Def.Action == ActionType.BoltAction)
                {
                    RightFrom = RightTo = HandAnchor.BoltHandle;
                    RightT = 1f;
                    BoltTravel = 1f;
                }

                if (t < 0.45f)
                    SetSupport(_shellFrom, HandAnchor.Belt, t / 0.45f);
                else
                    SetSupport(HandAnchor.Belt, HandAnchor.LoadingPort, (t - 0.45f) / 0.4f);

                if (Event(0, t, 0.85f) && Tube < Def.Capacity && Loose > 0)
                {
                    Tube++;
                    Loose--;
                    events.PlayWeaponSound(Def.Action == ActionType.BoltAction ? SoundId.RoundInsert : SoundId.ShellInsert, 0.8f);
                }

                if (t >= 1f)
                {
                    if (!_stopLoading && Tube < Def.Capacity && Loose > 0)
                    {
                        _shellFrom = HandAnchor.LoadingPort;
                        Begin(WeaponActivity.LoadShell, Def.ShellLoadTime);
                    }
                    else if (Def.Action == ActionType.BoltAction)
                    {
                        Begin(WeaponActivity.LoadClose, 0.5f);
                    }
                    else
                    {
                        Begin(WeaponActivity.LoadReturn, 0.25f);
                    }
                }

                break;

            case WeaponActivity.LoadReturn:
                ReloadPose = 0.6f * (1f - MathX.SmoothStep(t));
                SetSupport(HandAnchor.LoadingPort, HandAnchor.Guard, t);
                if (t >= 1f)
                {
                    if (!Chambered && Tube > 0)
                        Begin(WeaponActivity.Cycle, Def.CycleTime);
                    else
                        Begin(WeaponActivity.Idle, 0f);
                }

                break;

            case WeaponActivity.LoadClose:
                ReloadPose = 0.5f * (1f - MathX.SmoothStep(t));
                BoltTravel = 1f - MathX.SmoothStep(MathX.Saturate(t / 0.4f));
                SetSupport(HandAnchor.LoadingPort, HandAnchor.Guard, t / 0.6f);
                SetRight(HandAnchor.BoltHandle, HandAnchor.Grip, (t - 0.5f) / 0.5f);
                if (Event(0, t, 0.3f))
                    events.PlayWeaponSound(SoundId.BoltClose);
                if (Event(1, t, 0.4f) && !Chambered && Tube > 0)
                {
                    Tube--;
                    Chambered = true;
                }

                if (t >= 1f)
                    Begin(WeaponActivity.Idle, 0f);
                break;
        }
    }

    private void UpdateMagazineChange(float t, HandAnchor rest, IWeaponEvents events)
    {
        ReloadPose = MathF.Min(1f, t / 0.12f) * MathF.Min(1f, (1f - t) / 0.12f);
        var phases = _emptyReload ? EmptyPhases : TacticalPhases;
        EvaluateSupport(phases, t, rest);

        var magOut = _emptyReload ? 0.12f : 0.14f;
        var stow = _emptyReload ? 0.36f : 0.45f;
        var magIn = _emptyReload ? 0.62f : 0.76f;

        if (Event(0, t, magOut))
        {
            events.PlayWeaponSound(SoundId.MagOut, 0.9f);
            MagAttached = false;
            var old = Inserted;
            if (old >= 0 && Magazines[old] <= 0)
            {
                // Empty magazine: let it fall.
                Magazines[old] = -1;
                events.DropMagazine(Def);
                MagInHand = false;
            }
            else
            {
                MagInHand = true; // partial magazine goes back into the pouch
            }
        }

        if (Event(1, t, stow))
        {
            events.PlayWeaponSound(SoundId.Foley, 0.45f);
            MagInHand = true; // the fresh magazine
        }

        if (Event(2, t, magIn))
        {
            events.PlayWeaponSound(SoundId.MagIn);
            Inserted = _incoming;
            MagAttached = true;
            MagInHand = false;
        }

        if (_emptyReload && Event(3, t, 0.80f))
        {
            events.PlayWeaponSound(Def.Action == ActionType.Pistol ? SoundId.SlideRelease : SoundId.ChargingHandle);
            if (Inserted >= 0 && Magazines[Inserted] > 0)
            {
                Magazines[Inserted]--;
                Chambered = true;
            }
        }

        if (t >= 1f)
            Begin(WeaponActivity.Idle, 0f);
    }

    private void UpdatePump(float t, IWeaponEvents events)
    {
        PumpTravel = t < 0.45f ? MathX.SmoothStep(t / 0.45f) : t < 0.55f ? 1f : 1f - MathX.SmoothStep((t - 0.55f) / 0.4f);
        if (Event(0, t, 0.02f))
            events.PlayWeaponSound(SoundId.PumpBack);
        if (Event(1, t, 0.35f) && !Chambered)
            events.EjectCasing(Def);
        if (Event(2, t, 0.55f))
            events.PlayWeaponSound(SoundId.PumpForward);
        if (Event(3, t, 0.9f) && !Chambered && Tube > 0)
        {
            Tube--;
            Chambered = true;
        }

        if (t >= 1f)
        {
            PumpTravel = 0f;
            Begin(WeaponActivity.Idle, 0f);
        }
    }

    private void UpdateBolt(float t, IWeaponEvents events)
    {
        ReloadPose = 0.2f * MathF.Sin(MathF.PI * t);
        if (t < 0.2f)
            SetRight(HandAnchor.Grip, HandAnchor.BoltHandle, t / 0.2f);
        else if (t < 0.8f)
            SetRight(HandAnchor.BoltHandle, HandAnchor.BoltHandle, 1f);
        else
            SetRight(HandAnchor.BoltHandle, HandAnchor.Grip, (t - 0.8f) / 0.2f);

        BoltTravel = t < 0.25f ? 0f
            : t < 0.45f ? MathX.SmoothStep((t - 0.25f) / 0.2f)
            : t < 0.5f ? 1f
            : t < 0.72f ? 1f - MathX.SmoothStep((t - 0.5f) / 0.22f)
            : 0f;

        if (Event(0, t, 0.25f))
            events.PlayWeaponSound(SoundId.BoltOpen);
        if (Event(1, t, 0.42f))
            events.EjectCasing(Def);
        if (Event(2, t, 0.55f))
            events.PlayWeaponSound(SoundId.BoltClose);
        if (Event(3, t, 0.72f) && !Chambered && Tube > 0)
        {
            Tube--;
            Chambered = true;
        }

        if (t >= 1f)
            Begin(WeaponActivity.Idle, 0f);
    }

    private void EvaluateSupport(HandPhase[] phases, float t, HandAnchor rest)
    {
        var phase = phases[^1];
        foreach (var p in phases)
        {
            if (t <= p.End)
            {
                phase = p;
                break;
            }
        }

        var from = phase.From == HandAnchor.Guard ? rest : phase.From;
        var to = phase.To == HandAnchor.Guard ? rest : phase.To;
        SetSupport(from, to, (t - phase.Start) / MathF.Max(1e-4f, phase.End - phase.Start));
    }

    private void SetSupport(HandAnchor from, HandAnchor to, float t)
    {
        var rest = Def.Action == ActionType.Pistol ? HandAnchor.PistolSupport : HandAnchor.Guard;
        SupportFrom = from == HandAnchor.Guard ? rest : from;
        SupportTo = to == HandAnchor.Guard ? rest : to;
        SupportT = MathX.Saturate(t);
    }

    private void SetRight(HandAnchor from, HandAnchor to, float t)
    {
        RightFrom = from;
        RightTo = to;
        RightT = MathX.Saturate(t);
    }

    private void ResetPose()
    {
        var rest = Def.Action == ActionType.Pistol ? HandAnchor.PistolSupport : HandAnchor.Guard;
        SupportFrom = SupportTo = rest;
        SupportT = 1f;
        RightFrom = RightTo = HandAnchor.Grip;
        RightT = 1f;
        ReloadPose = 0f;
        PumpTravel = 0f;
        BoltTravel = 0f;
    }
}
