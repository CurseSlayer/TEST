using Brutal.Box2DApi;
using Brutal.Numerics;
using Milsim.Core;
using Milsim.Physics;

namespace Milsim.Entities;

/// <summary>
/// The controllable soldier. Physics is a single rotation-locked Box2D circle driven by velocity
/// at the fixed tick; the visible body is a <see cref="ProceduralBody"/> updated every rendered
/// frame from the interpolated physics state.
/// </summary>
public sealed class Player
{
    public const float Radius = 0.3f;

    // Speeds in m/s.
    public float WalkSpeed = 1.4f;
    public float MoveSpeed = 2.8f;
    public float AimMoveSpeed = 1.6f;
    public float SprintSpeed = 5.2f;
    public float BackwardMultiplier = 0.7f;
    public float Acceleration = 12f; // exponential response rate, 1/s

    public readonly B2Body Body;
    public readonly ProceduralBody Rig = new();

    private float2 _previousPosition;
    private float2 _currentPosition;
    private float2 _velocity;

    /// <summary>Interpolated position for this rendered frame.</summary>
    public float2 Position { get; private set; }

    public float2 Velocity => _velocity;

    public bool IsSprinting { get; private set; }

    public Player(PhysicsWorld physics, float2 spawn, float spawnYaw)
    {
        Body = physics.CreateCharacterCircle(spawn, Radius, CollisionLayers.Player);
        _previousPosition = _currentPosition = Position = spawn;
        Rig.SprintSpeed = SprintSpeed;
        Rig.Reset(spawn, spawnYaw);
    }

    /// <summary>Fixed-tick movement: steer the body's velocity toward the WASD intent.</summary>
    public void FixedUpdate(InputState input, float2 aimDirection, float dt)
    {
        _previousPosition = _currentPosition;

        var move = input.Move;
        var moving = move.LengthSquared() > 0f;

        // Milsim rules: no sprinting while aiming or moving away from the aim, slower backpedal.
        var facing = moving ? float2.Dot(move, aimDirection) : 0f;
        IsSprinting = moving && input.Sprint && !input.Aim && facing > 0.3f;

        var speed = IsSprinting ? SprintSpeed
            : input.Walk ? WalkSpeed
            : input.Aim ? AimMoveSpeed
            : MoveSpeed;
        if (!IsSprinting && facing < -0.3f)
            speed *= BackwardMultiplier;

        var target = move * speed;
        var current = Body.GetLinearVelocity();
        Body.SetLinearVelocity(current + (target - current) * MathX.ExpDecay(Acceleration, dt));
    }

    /// <summary>Call after the physics step to latch the new simulated state.</summary>
    public void PostPhysics()
    {
        _currentPosition = Body.GetPosition();
        _velocity = Body.GetLinearVelocity();
    }

    /// <summary>Per-frame: blend the last two physics states (alpha = accumulator / TimeStep).</summary>
    public void Interpolate(float alpha) => Position = float2.Lerp(_previousPosition, _currentPosition, alpha);

    /// <summary>Per-frame: animate the body at the interpolated position.</summary>
    public void Animate(float frameDt, float2 aimPoint) => Rig.Update(frameDt, Position, _velocity, aimPoint);
}
