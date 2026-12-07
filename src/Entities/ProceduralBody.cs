using Brutal.Numerics;
using Milsim.Core;

namespace Milsim.Entities;

/// <summary>Places on the weapon or kit a hand can be driven to by IK.</summary>
public enum HandAnchor : byte
{
    Grip,
    Guard,
    PistolSupport,
    Magwell,
    ChargingHandle,
    BoltHandle,
    LoadingPort,
    Pouch,
    Belt,
}

/// <summary>A foot locked in world space while planted; it only moves during a swing.</summary>
public struct Foot
{
    public float2 Plant;
    public float2 From;
    public float2 Pos;
    public float Yaw;
    public float FromYaw;
    public float Lift;
    public float LiftHeight;
    public float T;
    public float Duration;
    public float PlantedTime;
    public bool Swinging;
}

/// <summary>
/// Procedural, IK-driven soldier body seen from above: the opposite of a sliding sprite puppet.
///
/// <list type="bullet">
/// <item>Yaw chain pelvis → chest → head, each a critically damped spring with twist limits:
/// hips follow travel (or backpedal), the chest blades toward the aim, the head leads.</item>
/// <item>Feet are planted in world space. While moving, a gait clock lifts each foot at a fixed
/// phase, half a cycle apart. The duty factor (stance fraction) falls from 0.62 walking to 0.35
/// sprinting, so running gets a real flight phase. Step length is capped by leg reach, so cadence
/// rises with speed (2 steps/s walking, 5 sprinting). Landing spots are velocity-predicted and
/// re-aimed every frame. Standing and turning in place use threshold stepping instead.</item>
/// <item>The pelvis drops just enough for both legs to reach their feet, which gives a real
/// vertical bob and a running crouch.</item>
/// <item>Legs and arms are two-bone IK solved in 2.5D (joints have heights), so limbs
/// foreshorten correctly instead of sticking out like a flat 2D rig.</item>
/// <item>The rifle is a 3D frame shouldered in the right shoulder pocket; the right hand takes the
/// grip and the left hand the handguard via IK. Sprinting drops to low ready.</item>
/// </list>
///
/// The body is purely visual: it reads the physics root (position/velocity) and never writes back.
/// All state is in fields/structs; <see cref="Update"/> performs no heap allocations.
/// Right-handed shooter.
/// </summary>
public sealed class ProceduralBody
{
    private const float Deg = MathX.Deg;

    /// <summary>Above this speed (m/s) feet are driven by the gait clock; below it by threshold stepping.</summary>
    private const float LocomotionSpeed = 0.3f;

    // ------------------------------------------------------------------ skeleton (metres, adult ~1.78 m)
    public float HipHalfWidth = 0.09f;
    public float ShoulderHalfWidth = 0.19f;
    public float Thigh = 0.45f;
    public float Shin = 0.44f;
    public float UpperArm = 0.30f;
    public float Forearm = 0.27f;
    public float HipHeight = 0.93f;
    public float ShoulderHeight = 1.44f;
    public float AnkleHeight = 0.08f;

    public float MaxChestTwist = 60f * Deg;
    public float MaxNeckTwist = 70f * Deg;
    public float MaxPelvisToAim = 70f * Deg;
    public float Blade = 30f * Deg; // chest rotation clockwise of the aim, left shoulder forward
    public float ToeOut = 8f * Deg;
    public float StanceAimHalfWidth = 0.13f;
    public float StanceRunHalfWidth = 0.06f;

    /// <summary>Speed at which the body counts as sprinting (low ready). Set by the controller.</summary>
    public float SprintSpeed = 5.2f;

    // ------------------------------------------------------------------ weapon geometry + pose (set by the weapon system)
    // Distances from the butt along the bore (M4 defaults).
    public float RifleLength = 0.84f;
    public float GripDistance = 0.20f;
    public float GuardDistance = 0.48f;
    public float StockHeightAim = 1.42f;
    public float StockHeightLow = 1.30f;

    /// <summary>Magwell position past the grip, along the bore.</summary>
    public float MagwellOffset = 0.07f;

    /// <summary>Charging handle / cocking lever position relative to the grip (along bore, to the right).</summary>
    public float ChargeAlong = -0.05f;
    public float ChargeSide;

    /// <summary>How far the shotgun fore-end slides back when racked.</summary>
    public float PumpStroke = 0.09f;

    /// <summary>Two-handed pistol (isosceles) instead of a shouldered long gun.</summary>
    public bool PistolHold;

    /// <summary>0..1 extra low ready (weapon switching). Sprinting adds its own.</summary>
    public float ForcedLowReady;

    /// <summary>0..1 reload/manipulation posture: weapon off the shoulder, canted in.</summary>
    public float ReloadPose;

    /// <summary>Metres the weapon is pulled back along the bore because the muzzle is against a wall.</summary>
    public float Retract;

    /// <summary>0..1 muzzle raised (high ready) because the barrel is jammed against cover.</summary>
    public float HighReady;

    /// <summary>0..1 fore-end travel (pump) and bolt handle travel (bolt action).</summary>
    public float PumpTravel;
    public float BoltTravel;

    /// <summary>Support (left) hand target: a blend from one anchor to another, T in 0..1.</summary>
    public HandAnchor SupportFrom = HandAnchor.Guard;
    public HandAnchor SupportTo = HandAnchor.Guard;
    public float SupportT = 1f;

    /// <summary>Firing (right) hand target.</summary>
    public HandAnchor RightFrom = HandAnchor.Grip;
    public HandAnchor RightTo = HandAnchor.Grip;
    public float RightT = 1f;

    // ------------------------------------------------------------------ state
    private bool _initialized;
    private float _time;
    private float _idleTime;
    private Spring2 _velocity;
    private float2 _acceleration;
    private Spring _pelvisYaw;
    private Spring _chestYaw;
    private Spring _headYaw;
    private Spring _ready;
    private Spring _recoil;
    private Spring _recoilYaw;
    private Spring _pelvisHeight;
    private float2 _chestDir = new(1f, 0f);
    private float2 _chestRight = new(0f, -1f);
    private float _drop;
    private float _gaitPhase;
    private bool _gaitClockRunning;
    private float _pelvisGoal;
    private bool _backpedal;
    private int _lastSwing = 1; // 0 = left, 1 = right
    private int _phaseFoot = -1;

    public Foot FootL;
    public Foot FootR;

    // ------------------------------------------------------------------ outputs (world space, read by SoldierRenderer)
    public float2 Root;
    public float2 Pelvis;
    public float2 Chest;
    public float2 Head;
    public float2 HipL, HipR;
    public float2 KneeL, KneeR;
    public float2 AnkleL, AnkleR;
    public float2 ShoulderL, ShoulderR;
    public float2 ElbowL, ElbowR;
    public float2 HandL, HandR;

    /// <summary>Rifle points: XY is the ground position, Z the height above ground.</summary>
    public float3 Stock, Grip, Guard, Muzzle;

    /// <summary>Unit horizontal direction of the bore.</summary>
    public float2 WeaponDirection;

    /// <summary>Unit 3D bore axis (Z up).</summary>
    public float3 WeaponAxis = new(1f, 0f, 0f);

    /// <summary>Where the stock meets the shoulder, and the yaw the bore wants (no recoil or ready pose).
    /// The weapon system raycasts along this to detect the barrel running into walls.</summary>
    public float2 ShoulderPocket;
    public float AimBoreYaw;

    /// <summary>Current support-hand target (3D) and the solved left hand height.</summary>
    public float3 SupportTarget;
    public float HandLHeight;

    public float PelvisYaw;
    public float ChestYaw;
    public float HeadYaw;

    /// <summary>0 = shouldered and aiming, 1 = low ready (sprinting).</summary>
    public float Ready;

    /// <summary>Current hip-joint height in metres (drops during wide strides and when running).</summary>
    public float PelvisHeight;

    /// <summary>Vertical bob / breathing shown as a draw scale on chest and head.</summary>
    public float BodyScale = 1f;

    /// <summary>Total footfalls (step sounds key off changes) and where the last foot landed.</summary>
    public int Footfalls;
    public float2 LastFootfall;

    public float2 MuzzlePoint => MathX.Xy(Muzzle);

    /// <summary>Snaps the body to a pose standing at <paramref name="root"/> facing <paramref name="yaw"/>.</summary>
    public void Reset(float2 root, float yaw)
    {
        _initialized = true;
        _velocity = default;
        _acceleration = float2.Zero;
        _idleTime = 1f;
        _pelvisGoal = yaw - Blade * 0.5f;
        _pelvisYaw = new Spring { X = MathX.WrapPi(_pelvisGoal) };
        _chestYaw = new Spring { X = MathX.WrapPi(yaw - Blade) };
        _headYaw = new Spring { X = MathX.WrapPi(yaw) };
        _ready = default;
        _recoil = default;
        _recoilYaw = default;
        _pelvisHeight = new Spring { X = HipHeight };
        PelvisHeight = HipHeight;

        var pf = MathX.Dir(_pelvisYaw.X);
        var pr = MathX.Right(pf);
        PlantFoot(ref FootL, root - pr * StanceAimHalfWidth + pf * 0.12f, _pelvisYaw.X + ToeOut);
        PlantFoot(ref FootR, root + pr * StanceAimHalfWidth - pf * 0.08f, _pelvisYaw.X - ToeOut);
        _phaseFoot = -1;
    }

    /// <summary>Adds recoil: <paramref name="kick"/> pushes the rifle back (m/s), <paramref name="yawKick"/> jerks the muzzle (rad/s).</summary>
    public void Fire(float kick, float yawKick)
    {
        _recoil.V += kick;
        _recoilYaw.V += yawKick;
    }

    /// <summary>Advances the body one rendered frame.</summary>
    /// <param name="dt">Frame time in seconds.</param>
    /// <param name="root">Physics root position (interpolated).</param>
    /// <param name="velocity">Physics root linear velocity.</param>
    /// <param name="aimPoint">World point the soldier aims at (mouse).</param>
    public void Update(float dt, float2 root, float2 velocity, float2 aimPoint)
    {
        if (!_initialized)
            Reset(root, MathX.Angle(aimPoint - root));

        dt = MathF.Min(dt, 0.05f);
        if (dt <= 0f)
            return;

        _time += dt;
        Root = root;

        // ---------------------------------------------------------------- 1. signals
        var previousVelocity = _velocity.X;
        _velocity.CriticallyDamped(velocity, 2f / 0.08f, dt); // filters contact jitter
        var rawAcceleration = (_velocity.X - previousVelocity) * (1f / dt);
        _acceleration = float2.Lerp(_acceleration, rawAcceleration, MathX.ExpDecay(10f, dt));
        var speed = _velocity.X.Length();
        _idleTime = speed < 0.05f ? _idleTime + dt : 0f;

        var sway = 0.004f * MathF.Sin(1.3f * _time) + 0.002f * MathF.Sin(3.7f * _time + 1f);
        var toAim = aimPoint - root;
        var aimYaw = (toAim.LengthSquared() > 1e-6f ? MathX.Angle(toAim) : _headYaw.X) + sway;

        var sprinting = speed > 0.85f * SprintSpeed;
        _ready.CriticallyDamped(sprinting ? 1f : 0f, 2f / 0.12f, dt);
        var ready = MathX.Saturate(_ready.X);
        Ready = ready;

        var moveYaw = speed > 0.3f ? MathX.Angle(_velocity.X) : aimYaw;
        var bodyAim = MathX.LerpAngle(aimYaw, moveYaw, ready); // sprinting: body follows travel

        // ---------------------------------------------------------------- 2. yaw chain: pelvis → chest → head
        _pelvisYaw.CriticallyDampedAngle(ChoosePelvisGoal(bodyAim, speed, ready), 2f / 0.15f, dt);

        var chestWant = bodyAim - Blade * (1f - ready) + 0.3f * _recoilYaw.X;
        var chestGoal = _pelvisYaw.X + Math.Clamp(MathX.WrapPi(chestWant - _pelvisYaw.X), -MaxChestTwist, MaxChestTwist);
        _chestYaw.CriticallyDampedAngle(chestGoal, 2f / 0.08f, dt);

        var headGoal = _chestYaw.X + Math.Clamp(MathX.WrapPi(bodyAim - _chestYaw.X), -MaxNeckTwist, MaxNeckTwist);
        _headYaw.CriticallyDampedAngle(headGoal, 2f / 0.04f, dt);

        // ---------------------------------------------------------------- 3. gait
        var run = MathX.Saturate(speed / 3.5f);

        // Step length is bounded by what a 0.89 m leg can reach from the hip; faster gaits raise the
        // cadence instead (walk ~2 steps/s, sprint ~5 steps/s, like real runners).
        var stepLength = Math.Clamp(0.5f + 0.13f * speed, 0.55f, 1.05f);
        var period = speed > 0.3f ? MathF.Min(stepLength / speed, 0.6f) : 0.6f; // seconds per step
        var pf = MathX.Dir(_pelvisYaw.X);
        var pr = MathX.Right(pf);
        var halfStance = MathX.Lerp(StanceAimHalfWidth, StanceRunHalfWidth, run);
        var stagger = (1f - MathX.Saturate(speed * 2f)) * (1f - ready); // bladed stance only when standing
        // Duty factor = fraction of a foot's cycle (two steps) spent on the ground. Walking > 0.5
        // (double support); running < 0.5 (a flight phase with both feet up), as in real gait.
        var duty = MathX.Lerp(0.62f, 0.40f, MathX.Saturate((speed - 1.6f) / 1.2f)) - 0.05f * MathX.Saturate((speed - 2.8f) / 2.4f);
        var cycle = 2f * period;

        // Land half the ground-contact distance ahead, so the foot passes under the hip mid-stance.
        var lead = _velocity.X * (duty * period);

        var homeL = root - pr * halfStance + pf * (0.12f * stagger) + lead; // support foot forward
        var homeR = root + pr * halfStance - pf * (0.08f * stagger) + lead;
        var yawL = _pelvisYaw.X + ToeOut;
        var yawR = _pelvisYaw.X - ToeOut;

        var settling = _idleTime > 0.2f;
        var liftHeight = settling ? 0.03f : MathF.Min(0.06f + 0.03f * speed, 0.20f);

        if (!FootL.Swinging)
        {
            FootL.PlantedTime += dt;
            FootL.Pos = FootL.Plant;
        }

        if (!FootR.Swinging)
        {
            FootR.PlantedTime += dt;
            FootR.Pos = FootR.Plant;
        }

        if (speed > LocomotionSpeed)
        {
            // Locomotion: a shared gait clock keeps the feet exactly half a cycle apart. The left foot
            // lifts at phase = duty and lands at 0; the right foot does the same half a cycle later.
            // Each swing lasts the rest of that foot's cycle, so the timing is exact, while landing
            // spots are still re-aimed every frame (turns, strafes, speed changes).
            var swingDuration = (1f - duty) * cycle;
            var liftL = duty;
            var liftR = duty + 0.5f - MathF.Floor(duty + 0.5f);

            if (!_gaitClockRunning)
            {
                _gaitClockRunning = true;
                if (FootL.Swinging)
                {
                    // Adopt the swing already in the air: it lands at the left landing phase (0).
                    _gaitPhase = 1f - (1f - FootL.T) * FootL.Duration / cycle;
                }
                else if (FootR.Swinging)
                {
                    _gaitPhase = 0.5f - (1f - FootR.T) * FootR.Duration / cycle;
                }
                else
                {
                    // Starting off: the foot that is further behind lifts first, almost at once.
                    var errorL0 = float2.Distance(FootL.Plant, homeL);
                    var errorR0 = float2.Distance(FootR.Plant, homeR);
                    _gaitPhase = (errorL0 >= errorR0 ? liftL : liftR) - 0.01f;
                }

                _gaitPhase -= MathF.Floor(_gaitPhase);
            }

            var previousPhase = _gaitPhase;
            _gaitPhase += dt / cycle;
            _gaitPhase -= MathF.Floor(_gaitPhase);

            if (!FootL.Swinging && PhaseCrossed(previousPhase, _gaitPhase, liftL))
                StartSwing(0, swingDuration, liftHeight);
            if (!FootR.Swinging && PhaseCrossed(previousPhase, _gaitPhase, liftR))
                StartSwing(1, swingDuration, liftHeight);

            // Safety net: a planted foot left far behind (hard turn, knockback) steps right away, and
            // lands on its scheduled phase so the rhythm re-locks instead of drifting.
            var overdue = MathF.Max(0.3f, 2.6f * duty * speed * period); // 1.3 × the contact distance
            if (!FootL.Swinging && float2.Distance(FootL.Plant, homeL) > overdue)
                StartSwing(0, PhaseAlignedDuration(0f, swingDuration, cycle), liftHeight);
            if (!FootR.Swinging && float2.Distance(FootR.Plant, homeR) > overdue)
                StartSwing(1, PhaseAlignedDuration(0.5f, swingDuration, cycle), liftHeight);
        }
        else
        {
            // Standing, shuffling and turning in place: step only when a foot strays from home.
            _gaitClockRunning = false;
            TryStartStep(homeL, homeR, yawL, yawR, threshold: settling ? 0.04f : 0.10f, duration: 0.28f, liftHeight);
        }

        if (FootL.Swinging)
            AdvanceSwing(ref FootL, homeL, yawL, dt);
        if (FootR.Swinging)
            AdvanceSwing(ref FootR, homeR, yawR, dt);

        // ---------------------------------------------------------------- 4. secondary motion
        var phase = 0f;
        var side = 0f;
        if (_phaseFoot == 0 && FootL.Swinging)
        {
            phase = FootL.T;
            side = -1f;
        }
        else if (_phaseFoot == 1 && FootR.Swinging)
        {
            phase = FootR.T;
            side = 1f;
        }

        var moving = MathX.Saturate(speed / 0.5f);
        var halfWave = MathF.Sin(MathF.PI * phase);

        // Hips sway over the stance foot and rotate toward the swinging leg.
        Pelvis = root + pr * (-side * MathX.Lerp(0.025f, 0.012f, run) * halfWave * moving);
        PelvisYaw = _pelvisYaw.X + side * 4f * Deg * halfWave * moving;

        var lean = MathX.ClampLength(_acceleration * 0.012f, 0.06f); // lean into starts, settle on stops

        ChestYaw = _chestYaw.X;
        HeadYaw = _headYaw.X;

        var hipForward = MathX.Dir(PelvisYaw);
        var hipRight = MathX.Right(hipForward);
        HipL = Pelvis - hipRight * HipHalfWidth;
        HipR = Pelvis + hipRight * HipHalfWidth;

        // Pelvis height: drop the hips just enough for both legs to reach their feet. A wide stride
        // lowers the body (the real vertical bob of walking), and running adds a slight crouch.
        // Drops apply at once so legs never overstretch; rising eases back on a spring.
        var legReach = (Thigh + Shin) * 0.995f;
        var hipGoal = HipHeight - 0.05f * run;
        hipGoal = MathF.Min(hipGoal, ReachableHipHeight(HipL, FootL, legReach));
        hipGoal = MathF.Min(hipGoal, ReachableHipHeight(HipR, FootR, legReach));
        hipGoal = MathF.Max(hipGoal, 0.65f);
        _pelvisHeight.CriticallyDamped(hipGoal, 2f / 0.06f, dt);
        PelvisHeight = MathF.Min(_pelvisHeight.X, hipGoal);
        var drop = HipHeight - PelvisHeight;

        // Ortho camera has no perspective, so a lower torso is sold with a slightly smaller draw scale.
        BodyScale = 1f - drop * 0.35f + 0.008f * MathF.Sin(MathF.Tau * 0.25f * _time);

        var cf = MathX.Dir(ChestYaw);
        var cr = MathX.Right(cf);
        Chest = Pelvis + lean;
        ShoulderL = Chest - cr * ShoulderHalfWidth;
        ShoulderR = Chest + cr * ShoulderHalfWidth;
        Head = Chest + lean * 0.3f + MathX.Dir(HeadYaw) * 0.04f;

        // ---------------------------------------------------------------- 5. legs (2.5D IK)
        SolveLeg(HipL, ref FootL, -1f, out KneeL, out AnkleL);
        SolveLeg(HipR, ref FootR, 1f, out KneeR, out AnkleR);

        // ---------------------------------------------------------------- 6. rifle frame + recoil
        _recoil.Underdamped(0f, 28f, 0.55f, dt);
        _recoilYaw.Underdamped(0f, 28f, 0.55f, dt);

        var pocket = ShoulderR - cr * 0.06f + cf * 0.05f;
        ShoulderPocket = pocket;
        var toTarget = aimPoint - pocket;
        // Converge the bore on the cursor; blend back to the body aim for cursors very close to the
        // shoulder (a hard switch there made the rifle snap ~13 degrees).
        var converge = MathX.SmoothStep(MathX.Saturate((toTarget.Length() - 0.45f) / 0.3f));
        var aimBore = MathX.LerpAngle(aimYaw, MathX.Angle(toTarget) + sway, converge);
        AimBoreYaw = aimBore;
        var boreYaw = aimBore + _recoilYaw.X;

        // Low ready from sprinting or a weapon switch; reload cants the weapon in toward the chest;
        // high ready raises the muzzle when the barrel is jammed against a wall.
        var lowReady = MathF.Max(ready, MathX.Saturate(ForcedLowReady));
        var reload = MathX.Saturate(ReloadPose);
        var high = MathX.Saturate(HighReady) * (1f - lowReady);
        var weaponYaw = MathX.LerpAngle(boreYaw, ChestYaw + (PistolHold ? 10f : 40f) * Deg, lowReady);
        weaponYaw += reload * (PistolHold ? 10f : 24f) * Deg;
        var pitch = lowReady * (PistolHold ? 55f : 40f) * Deg - high * 60f * Deg - reload * 12f * Deg;
        var horizontal = MathX.Dir(weaponYaw);
        WeaponDirection = horizontal;
        var axis = new float3(horizontal * MathF.Cos(pitch), -MathF.Sin(pitch));

        float3 stock;
        if (PistolHold)
        {
            // Isosceles: both arms pushed out, the pistol at arm's length on the centre line.
            var aimDir = MathX.Dir(aimBore);
            var stockAim = new float3(Chest + aimDir * 0.42f + cr * 0.02f, 1.40f - drop);
            var stockLow = new float3(Chest + cf * 0.20f + cr * 0.05f, 1.15f - drop); // compressed ready
            var stockReload = new float3(Chest + cf * 0.30f, 1.25f - drop);
            stock = MathX.Lerp(MathX.Lerp(stockAim, stockLow, lowReady), stockReload, reload);
        }
        else
        {
            var stockAim = new float3(pocket, StockHeightAim - drop);
            var stockLow = new float3(Chest + cr * 0.08f, StockHeightLow - drop);
            var stockReload = new float3(Chest + cr * 0.10f + cf * 0.10f, 1.30f - drop); // off the shoulder, tucked in
            stock = MathX.Lerp(MathX.Lerp(stockAim, stockLow, lowReady), stockReload, reload);
        }

        stock -= axis * (_recoil.X + MathF.Max(0f, Retract));

        // ---------------------------------------------------------------- 7. arms (2.5D IK, the hands win)
        var down = new float3(0f, 0f, -1f);
        var cf3 = new float3(cf, 0f);
        var cr3 = new float3(cr, 0f);
        var lowPole = down + cf3 * 0.2f;
        float3 poleR, poleL;
        if (PistolHold)
        {
            poleR = MathX.Lerp(cr3 * 0.5f + down, lowPole, lowReady);
            poleL = MathX.Lerp(cr3 * -0.5f + down, lowPole, lowReady);
        }
        else
        {
            poleR = MathX.Lerp(cr3 * 0.6f - cf3 * 0.2f + down * 0.8f, lowPole, lowReady); // firing elbow out and down
            poleL = MathX.Lerp(cr3 * -0.3f + down, lowPole, lowReady); // support elbow under the handguard
        }

        // During manipulations the support elbow drops and tucks.
        poleL = MathX.Lerp(poleL, down - cr3 * 0.2f, reload);

        var shoulderL3 = new float3(ShoulderL, ShoulderHeight - drop);
        var shoulderR3 = new float3(ShoulderR, ShoulderHeight - drop);
        _chestDir = cf;
        _chestRight = cr;
        _drop = drop;

        SolveArms(stock, axis, shoulderL3, shoulderR3, poleL, poleR, out var handL3, out var handR3, out var elbowL3, out var elbowR3);

        // Support hand out of reach of the handguard: slide the weapon back toward the body, re-solve.
        if (SupportTo == HandAnchor.Guard && SupportT >= 1f)
        {
            var error = (SupportTarget - handL3).Length();
            if (error > 1e-3f)
            {
                stock -= axis * error;
                SolveArms(stock, axis, shoulderL3, shoulderR3, poleL, poleR, out handL3, out handR3, out elbowL3, out elbowR3);
            }
        }

        ElbowL = MathX.Xy(elbowL3);
        ElbowR = MathX.Xy(elbowR3);
        HandL = MathX.Xy(handL3);
        HandR = MathX.Xy(handR3);
        HandLHeight = handL3.Z;

        // Cheek weld: the head tucks toward the stock line while aiming a long gun.
        if (!PistolHold)
        {
            var toStock = MathX.Xy(Stock) - Head;
            Head += MathX.Reject(toStock, horizontal) * (0.35f * (1f - lowReady) * (1f - reload));
        }
    }

    private void SolveArms(
        float3 stock,
        float3 axis,
        float3 shoulderL,
        float3 shoulderR,
        float3 poleL,
        float3 poleR,
        out float3 handL,
        out float3 handR,
        out float3 elbowL,
        out float3 elbowR
    )
    {
        Stock = stock;
        WeaponAxis = axis;
        Grip = stock + axis * GripDistance;
        Guard = stock + axis * (GuardDistance - MathX.Saturate(PumpTravel) * PumpStroke);
        Muzzle = stock + axis * RifleLength;

        SupportTarget = BlendAnchors(SupportFrom, SupportTo, SupportT);
        var rightTarget = BlendAnchors(RightFrom, RightTo, RightT);

        elbowR = TwoBoneIk.Solve(shoulderR, rightTarget, UpperArm, Forearm, poleR, out handR);
        elbowL = TwoBoneIk.Solve(shoulderL, SupportTarget, UpperArm, Forearm, poleL, out handL);
    }

    /// <summary>Moves a hand between two anchors along a slight arc (hands lift as they travel).</summary>
    private float3 BlendAnchors(HandAnchor from, HandAnchor to, float t)
    {
        if (from == to || t >= 1f)
            return AnchorPosition(to);

        var s = MathX.SmoothStep(MathX.Saturate(t));
        var a = AnchorPosition(from);
        var b = AnchorPosition(to);
        var arc = MathF.Sin(MathF.PI * s) * MathF.Min(0.08f, (b - a).Length() * 0.3f);
        return MathX.Lerp(a, b, s) + new float3(0f, 0f, arc);
    }

    /// <summary>World position (Z = height) of a hand anchor on the weapon or the soldier's kit.</summary>
    public float3 AnchorPosition(HandAnchor anchor)
    {
        var axis = WeaponAxis;
        var up = new float3(0f, 0f, 1f);
        var weaponRight = new float3(axis.Y, -axis.X, 0f);
        var weaponRightLength = weaponRight.Length();
        weaponRight = weaponRightLength > 1e-5f ? weaponRight * (1f / weaponRightLength) : new float3(_chestRight, 0f);
        var chestLeft = new float3(-_chestRight, 0f);
        var chestFwd = new float3(_chestDir, 0f);

        return anchor switch
        {
            HandAnchor.Grip => Grip,
            HandAnchor.Guard => Guard,
            HandAnchor.PistolSupport => Grip - weaponRight * 0.035f - axis * 0.005f - up * 0.01f,
            HandAnchor.Magwell => Stock + axis * (GripDistance + MagwellOffset) - up * 0.07f,
            HandAnchor.ChargingHandle => Stock + axis * (GripDistance + ChargeAlong) + weaponRight * ChargeSide + up * 0.05f,
            HandAnchor.BoltHandle => Stock + axis * (GripDistance + 0.05f - MathX.Saturate(BoltTravel) * 0.09f) + weaponRight * 0.07f + up * 0.02f,
            HandAnchor.LoadingPort => Stock + axis * (GripDistance + 0.12f) - up * 0.06f,
            HandAnchor.Pouch => new float3(Chest, 1.22f - _drop) + chestFwd * 0.15f + chestLeft * 0.07f,
            HandAnchor.Belt => new float3(Pelvis, 1.0f - _drop) + chestLeft * 0.17f + chestFwd * 0.04f,
            _ => Grip,
        };
    }

    private void SolveLeg(float2 hip, ref Foot foot, float side, out float2 knee, out float2 ankle)
    {
        // Knee projects forward over the toes and slightly outward.
        var footForward = MathX.Dir(foot.Yaw);
        var footRight = MathX.Right(footForward);
        var pole = new float3(footForward + footRight * (0.15f * side), -0.2f);

        var knee3 = TwoBoneIk.Solve(
            new float3(hip, PelvisHeight),
            new float3(foot.Pos, AnkleHeight + foot.Lift),
            Thigh,
            Shin,
            pole,
            out var reached
        );
        knee = MathX.Xy(knee3);
        ankle = MathX.Xy(reached);
    }

    /// <summary>Highest hip height (Z) from which a leg of length <paramref name="reach"/> still touches the foot.</summary>
    private float ReachableHipHeight(float2 hip, in Foot foot, float reach)
    {
        var horizontal = float2.Distance(hip, foot.Pos);
        var ankle = AnkleHeight + foot.Lift;
        return horizontal >= reach ? ankle : ankle + MathF.Sqrt(reach * reach - horizontal * horizontal);
    }

    private float ChoosePelvisGoal(float bodyAim, float speed, float ready)
    {
        if (speed > 0.3f)
        {
            var moveYaw = MathX.Angle(_velocity.X);
            if (ready > 0.5f)
            {
                // Sprinting: hips square to the direction of travel.
                _backpedal = false;
                _pelvisGoal = moveYaw;
                return _pelvisGoal;
            }

            // Face travel or its opposite (backpedal), whichever is closer to the aim, with hysteresis.
            const float hysteresis = 15f * Deg;
            var forwardError = MathF.Abs(MathX.WrapPi(moveYaw - bodyAim));
            var backwardError = MathF.Abs(MathX.WrapPi(moveYaw + MathF.PI - bodyAim));
            if (_backpedal)
            {
                if (forwardError + hysteresis < backwardError)
                    _backpedal = false;
            }
            else if (backwardError + hysteresis < forwardError)
            {
                _backpedal = true;
            }

            var candidate = _backpedal ? moveYaw + MathF.PI : moveYaw;
            _pelvisGoal = bodyAim + Math.Clamp(MathX.WrapPi(candidate - bodyAim), -MaxPelvisToAim, MaxPelvisToAim);
        }
        else
        {
            // Idle: keep the hips until the aim drifts too far, then turn in place (feet follow).
            var ideal = bodyAim - Blade * 0.5f;
            if (MathF.Abs(MathX.WrapPi(ideal - _pelvisGoal)) > 45f * Deg)
                _pelvisGoal = ideal;
        }

        return _pelvisGoal;
    }

    /// <summary>
    /// Threshold stepping for standing / shuffling / turning in place: a foot lifts when it strays
    /// from home or is twisted too far, alternating feet, never both in the air.
    /// </summary>
    private void TryStartStep(float2 homeL, float2 homeR, float yawL, float yawR, float threshold, float duration, float lift)
    {
        const float yawThreshold = 35f * Deg;
        const float minPlantedTime = 0.08f;
        const float emergencyDistance = 0.6f;

        var errorL = float2.Distance(FootL.Plant, homeL);
        var errorR = float2.Distance(FootR.Plant, homeR);
        var wantL = !FootL.Swinging && (errorL > threshold || MathF.Abs(MathX.WrapPi(FootL.Yaw - yawL)) > yawThreshold);
        var wantR = !FootR.Swinging && (errorR > threshold || MathF.Abs(MathX.WrapPi(FootR.Yaw - yawR)) > yawThreshold);
        if (!wantL && !wantR)
            return;

        int pick;
        if (wantL && wantR)
        {
            // Alternate, unless the other foot is clearly worse off.
            pick = _lastSwing == 0 ? 1 : 0;
            var pickError = pick == 0 ? errorL : errorR;
            var otherError = pick == 0 ? errorR : errorL;
            if (otherError > pickError * 1.5f)
                pick = 1 - pick;
        }
        else
        {
            pick = wantL ? 0 : 1;
        }

        ref var foot = ref pick == 0 ? ref FootL : ref FootR;
        ref var other = ref pick == 0 ? ref FootR : ref FootL;
        var emergency = (pick == 0 ? errorL : errorR) > emergencyDistance;

        // The other foot must be settled first, unless this one is badly overdue.
        if (!emergency && (other.Swinging || other.PlantedTime < minPlantedTime))
            return;

        StartSwing(pick, emergency ? duration * 0.75f : duration, lift);
    }

    private void StartSwing(int pick, float duration, float lift)
    {
        ref var foot = ref pick == 0 ? ref FootL : ref FootR;
        foot.Swinging = true;
        foot.T = 0f;
        foot.From = foot.Pos;
        foot.FromYaw = foot.Yaw;
        foot.Duration = MathF.Max(duration, 0.05f);
        foot.LiftHeight = lift;
        _lastSwing = pick;
        _phaseFoot = pick;
    }

    /// <summary>Swing time until the gait clock reaches <paramref name="landPhase"/>, kept within [0.4, 1] × nominal.</summary>
    private float PhaseAlignedDuration(float landPhase, float nominal, float cycle)
    {
        var remaining = landPhase - _gaitPhase;
        remaining -= MathF.Floor(remaining);
        return Math.Clamp(remaining * cycle, 0.4f * nominal, nominal);
    }

    /// <summary>True if a phase moving forward from <paramref name="from"/> to <paramref name="to"/> (in [0, 1), possibly wrapping) passed <paramref name="mark"/>.</summary>
    private static bool PhaseCrossed(float from, float to, float mark) =>
        from <= to ? from < mark && mark <= to : mark > from || mark <= to;

    private void AdvanceSwing(ref Foot foot, float2 home, float yaw, float dt)
    {
        foot.T = MathF.Min(1f, foot.T + dt / foot.Duration);
        var u = MathX.SmoothStep(foot.T);
        foot.Pos = float2.Lerp(foot.From, home, u); // re-aimed every frame so the foot tracks turns
        foot.Lift = 4f * foot.T * (1f - foot.T) * foot.LiftHeight;
        foot.Yaw = MathX.LerpAngle(foot.FromYaw, yaw, u);

        if (foot.T >= 1f)
        {
            foot.Plant = foot.Pos;
            foot.Lift = 0f;
            foot.Swinging = false;
            foot.PlantedTime = 0f;
            Footfalls++;
            LastFootfall = foot.Pos;
        }
    }

    private static void PlantFoot(ref Foot foot, float2 position, float yaw)
    {
        foot = new Foot
        {
            Plant = position,
            From = position,
            Pos = position,
            Yaw = MathX.WrapPi(yaw),
            FromYaw = MathX.WrapPi(yaw),
            PlantedTime = 1f,
        };
    }
}
