using Milsim.Audio;
using Milsim.Core;

namespace Milsim.Weapons;

public enum ActionType : byte
{
    /// <summary>Detachable box magazine, self-loading (rifles, SMGs).</summary>
    BoxMagazine,

    /// <summary>Box magazine pistol: two-handed isosceles hold, slide release on empty.</summary>
    Pistol,

    /// <summary>Tube magazine, manual pump between shots, loaded one shell at a time.</summary>
    PumpShotgun,

    /// <summary>Internal magazine, manual bolt between shots, loaded one round at a time.</summary>
    BoltAction,
}

[Flags]
public enum FireModes : byte
{
    Semi = 1,
    Auto = 2,
}

public enum WeaponLook : byte
{
    Carbine,
    Ak,
    Smg,
    Pistol,
    Shotgun,
    Rifle,
}

/// <summary>
/// Static description of a firearm. Real-world figures are rounded public specifications:
/// capacity, cyclic rate, muzzle velocity, length. Handling values (spread, recoil, reload times)
/// are tuned to match published trained-shooter times and the relative recoil of each cartridge.
/// </summary>
public sealed class WeaponDef
{
    public required string Name { get; init; }
    public required string Caliber { get; init; }
    public required ActionType Action { get; init; }
    public required WeaponLook Look { get; init; }
    public required FireModes Modes { get; init; }

    /// <summary>Rounds per magazine / tube / internal box (not counting the chamber).</summary>
    public required int Capacity { get; init; }

    /// <summary>Box-magazine weapons: number of magazines carried, including the one inserted.</summary>
    public int Magazines { get; init; }

    /// <summary>Tube / internal-box weapons: loose rounds carried.</summary>
    public int LooseRounds { get; init; }

    public required float Rpm { get; init; }
    public required float MuzzleVelocity { get; init; }

    // Geometry along the bore from the butt (metres). Drives the IK rig and wall collision.
    public required float Length { get; init; }
    public required float GripDistance { get; init; }
    public required float GuardDistance { get; init; }
    public float MagwellOffset { get; init; } = 0.07f;
    public float ChargeAlong { get; init; } = -0.05f;
    public float ChargeSide { get; init; }

    /// <summary>Chest blade angle when aiming (rifles ~30 deg; pistols nearly square).</summary>
    public float BladeDegrees { get; init; } = 30f;

    // Accuracy (radians, half-angle) and recoil.
    public required float AimSpread { get; init; }
    public float HipSpreadMultiplier { get; init; } = 3.5f;
    public float BloomPerShot { get; init; } = 0.004f;
    public int Pellets { get; init; } = 1;
    public float PelletSpread { get; init; }
    public required float RecoilKick { get; init; } // stock pushed back, m/s
    public required float RecoilYaw { get; init; } // muzzle jerk, rad/s (random sign)
    public float CameraShake { get; init; } = 0.05f;

    // Manipulation timing (seconds).
    public float TacticalReload { get; init; } = 2.2f;
    public float EmptyReload { get; init; } = 2.9f;
    public float ShellLoadTime { get; init; } = 0.5f;
    public float CycleTime { get; init; }

    /// <summary>Penetration power: 1 = 5.56 rifle. Decides what a round passes through.</summary>
    public float Penetration { get; init; } = 1f;

    public required SoundId ShotSound { get; init; }
    public float ShotGain { get; init; } = 1f;
    public bool EjectsShotgunShells => Action == ActionType.PumpShotgun;

    public bool HasMode(FireModes mode) => (Modes & mode) != 0;

    public float SecondsPerRound => 60f / Rpm;

    /// <summary>The weapons this prototype ships, in hotkey order 1..6.</summary>
    public static readonly WeaponDef[] Catalog =
    [
        new()
        {
            Name = "M4A1",
            Caliber = "5.56x45",
            Action = ActionType.BoxMagazine,
            Look = WeaponLook.Carbine,
            Modes = FireModes.Semi | FireModes.Auto,
            Capacity = 30,
            Magazines = 7,
            Rpm = 800f,
            MuzzleVelocity = 910f,
            Length = 0.84f,
            GripDistance = 0.20f,
            GuardDistance = 0.48f,
            ChargeAlong = -0.06f, // T-handle behind the carry rail
            AimSpread = 0.0025f,
            RecoilKick = 0.9f,
            RecoilYaw = 1.2f,
            TacticalReload = 2.2f,
            EmptyReload = 2.9f,
            Penetration = 1f,
            ShotSound = SoundId.ShotM4,
        },
        new()
        {
            Name = "AK-74M",
            Caliber = "5.45x39",
            Action = ActionType.BoxMagazine,
            Look = WeaponLook.Ak,
            Modes = FireModes.Semi | FireModes.Auto,
            Capacity = 30,
            Magazines = 7,
            Rpm = 650f,
            MuzzleVelocity = 900f,
            Length = 0.94f,
            GripDistance = 0.22f,
            GuardDistance = 0.52f,
            MagwellOffset = 0.06f,
            ChargeAlong = 0.17f, // reciprocating handle on the right of the receiver
            ChargeSide = 0.05f,
            AimSpread = 0.003f,
            BloomPerShot = 0.005f,
            RecoilKick = 1.0f,
            RecoilYaw = 1.5f,
            TacticalReload = 2.5f,
            EmptyReload = 3.2f,
            Penetration = 1.05f,
            ShotSound = SoundId.ShotAk,
        },
        new()
        {
            Name = "MP5A3",
            Caliber = "9x19",
            Action = ActionType.BoxMagazine,
            Look = WeaponLook.Smg,
            Modes = FireModes.Semi | FireModes.Auto,
            Capacity = 30,
            Magazines = 6,
            Rpm = 800f,
            MuzzleVelocity = 400f,
            Length = 0.70f,
            GripDistance = 0.17f,
            GuardDistance = 0.37f,
            MagwellOffset = 0.08f,
            ChargeAlong = 0.30f, // cocking tube over the handguard, left side (the "HK slap")
            ChargeSide = -0.04f,
            AimSpread = 0.004f,
            BloomPerShot = 0.003f,
            RecoilKick = 0.55f,
            RecoilYaw = 0.7f,
            TacticalReload = 2.3f,
            EmptyReload = 3.0f,
            Penetration = 0.5f,
            ShotSound = SoundId.ShotMp5,
            ShotGain = 0.85f,
        },
        new()
        {
            Name = "GLOCK 17",
            Caliber = "9x19",
            Action = ActionType.Pistol,
            Look = WeaponLook.Pistol,
            Modes = FireModes.Semi,
            Capacity = 17,
            Magazines = 4,
            Rpm = 900f, // practical semi-auto ceiling
            MuzzleVelocity = 375f,
            Length = 0.20f,
            GripDistance = 0.03f,
            GuardDistance = 0.03f,
            MagwellOffset = 0.0f,
            ChargeAlong = -0.01f, // slide serrations
            BladeDegrees = 6f,
            AimSpread = 0.006f,
            HipSpreadMultiplier = 2f,
            BloomPerShot = 0.008f,
            RecoilKick = 0.7f,
            RecoilYaw = 1.6f,
            TacticalReload = 1.6f,
            EmptyReload = 2.0f,
            Penetration = 0.35f,
            ShotSound = SoundId.ShotGlock,
            ShotGain = 0.85f,
        },
        new()
        {
            Name = "M870",
            Caliber = "12GA 00BK",
            Action = ActionType.PumpShotgun,
            Look = WeaponLook.Shotgun,
            Modes = FireModes.Semi,
            Capacity = 6,
            LooseRounds = 24,
            Rpm = 300f,
            MuzzleVelocity = 400f,
            Length = 1.00f,
            GripDistance = 0.26f,
            GuardDistance = 0.60f,
            AimSpread = 0.004f,
            HipSpreadMultiplier = 2f,
            Pellets = 9,
            PelletSpread = 0.03f,
            RecoilKick = 1.5f,
            RecoilYaw = 1.0f,
            CameraShake = 0.12f,
            ShellLoadTime = 0.45f,
            CycleTime = 0.42f,
            Penetration = 0.15f,
            ShotSound = SoundId.ShotShotgun,
        },
        new()
        {
            Name = "M24 SWS",
            Caliber = "7.62x51",
            Action = ActionType.BoltAction,
            Look = WeaponLook.Rifle,
            Modes = FireModes.Semi,
            Capacity = 5,
            LooseRounds = 30,
            Rpm = 60f,
            MuzzleVelocity = 790f,
            Length = 1.09f,
            GripDistance = 0.27f,
            GuardDistance = 0.62f,
            AimSpread = 0.0008f,
            HipSpreadMultiplier = 6f,
            BloomPerShot = 0f,
            RecoilKick = 1.4f,
            RecoilYaw = 0.9f,
            CameraShake = 0.1f,
            ShellLoadTime = 0.55f,
            CycleTime = 0.8f,
            Penetration = 1.6f,
            ShotSound = SoundId.ShotDmr,
        },
    ];

    public static float Degrees(float d) => d * MathX.Deg;
}
