using Godot;
using System.Collections.Generic;

namespace Pepperoni;

/// <summary>
/// A real rigid body (Jolt) with a few "feel" layers on top:
///  * sauce is viscous: on wet spots sliding and spinning die quickly, so
///    toppings stay where you drop them; on bare dough they skid a bit more
///  * a gentle torque rolls it onto its flat side
///  * a squash-and-stretch pop on first impact
///  * once at rest it freezes (kinematic) so piles stay put and cost nothing
///  * in the oven it shrinks, browns, rides up with the dough and (pepperoni) cups
/// </summary>
public partial class Topping : RigidBody3D
{
    [Signal] public delegate void LandedEventHandler(Topping topping, float impactSpeed);
    [Signal] public delegate void SettledEventHandler(Topping topping);

    public ToppingDefinition Def { get; set; }
    public Pizza Pizza { get; set; }
    public bool IsSettled { get; private set; }

    private Node3D _pivot;
    private Vector3 _pivotScale = Vector3.One;
    private readonly List<GeometryInstance3D> _geoms = new();
    private float _restTime, _age, _settleY, _settleH;
    private bool _landed, _settlePending;
    private readonly RandomNumberGenerator _rng = new();

    public void Setup(Node3D pivot, IEnumerable<GeometryInstance3D> geoms)
    {
        _pivot = pivot;
        _pivotScale = pivot.Scale;
        _geoms.AddRange(geoms);
    }

    public override void _Ready()
    {
        _rng.Randomize();
        BodyEntered += OnBodyEntered;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!IsSettled && GlobalPosition.Y < -2f) QueueFree(); // fell off the counter
    }

    public override void _IntegrateForces(PhysicsDirectBodyState3D state)
    {
        if (IsSettled) return;
        float dt = state.Step;
        _age += dt;

        int contacts = state.GetContactCount();
        if (contacts == 0)
        {
            _restTime = 0f;
            if (Def.Flutter > 0f) // leaves drift and wobble as they fall
            {
                state.ApplyCentralForce(new Vector3(_rng.Randfn(), 0f, _rng.Randfn()) * (Def.Flutter * Mass * 9.8f));
                state.ApplyTorque(new Vector3(_rng.Randfn(), 0f, _rng.Randfn()) * (Def.Flutter * Mass * 1e-3f));
            }
            return;
        }

        bool onPizza = false;
        Vector3 normal = Vector3.Zero;
        for (int i = 0; i < contacts; i++)
        {
            if (state.GetContactColliderObject(i) is Node n && n.IsInGroup(DoughSim.SurfaceGroup))
            {
                onPizza = true;
                normal += state.GetContactLocalNormal(i);
            }
        }

        if (onPizza)
        {
            normal = normal.LengthSquared() > 1e-8f ? normal.Normalized() : Vector3.Up;
            float grip = Mathf.Lerp(Def.DryGrip, 1f, Pizza.WetnessAt(state.Transform.Origin));

            Vector3 v = state.LinearVelocity;
            Vector3 vn = normal * v.Dot(normal);
            Vector3 vt = v - vn;
            float k = Mathf.Clamp(grip * 14f * dt, 0f, 0.95f);
            state.LinearVelocity = vn * (1f - k * 0.5f) + vt * (1f - k);
            state.AngularVelocity *= 1f - Mathf.Clamp(grip * 10f * dt, 0f, 0.9f);

            Vector3 up = state.Transform.Basis.Y.Normalized();
            if (up.Dot(normal) < 0f) up = -up; // either face down is fine
            state.AngularVelocity += up.Cross(normal) * (Def.Flatten * dt);
            state.ApplyCentralForce(-normal * (Mass * 9.8f * grip * 0.5f)); // sauce suction
        }

        bool still = state.LinearVelocity.Length() < 0.025f && state.AngularVelocity.Length() < 1.2f;
        _restTime = still ? _restTime + dt : 0f;
        if (!_settlePending && ((onPizza && _restTime > 0.18f) || _restTime > 0.6f || _age > 5f))
        {
            _settlePending = true;
            Callable.From(Settle).CallDeferred();
        }
    }

    private void OnBodyEntered(Node body)
    {
        if (_landed) return;
        _landed = true;
        float speed = LinearVelocity.Length();
        Squash(Mathf.Clamp(speed / 1.5f, 0.06f, 0.35f));
        EmitSignal(SignalName.Landed, this, speed);
    }

    private void Squash(float amount)
    {
        if (_pivot == null) return;
        var squashed = _pivotScale * new Vector3(1f + amount * 0.6f, 1f - amount, 1f + amount * 0.6f);
        var tw = CreateTween();
        tw.TweenProperty(_pivot, "scale", squashed, 0.05f).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(_pivot, "scale", _pivotScale, 0.35f)
            .SetTrans(Tween.TransitionType.Elastic).SetEase(Tween.EaseType.Out);
    }

    private void Settle()
    {
        if (IsSettled || !IsInsideTree()) return;
        IsSettled = true;
        Freeze = true; // FreezeMode is Kinematic (set by ToppingFactory)
        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
        AddToGroup(DoughSim.SurfaceGroup); // later toppings may stack on this one
        _settleY = Position.Y;
        _settleH = Pizza.DoughHeightAt(new Vector2(Position.X, Position.Z));
        Squash(0.08f);
        EmitSignal(SignalName.Settled, this);
    }

    /// <summary>Pop out of existence (right-click to remove).</summary>
    public void Remove()
    {
        Freeze = true;
        CollisionLayer = 0;
        var tw = CreateTween();
        tw.TweenProperty(_pivot, "scale", _pivotScale * 1.25f, 0.06f);
        tw.TweenProperty(_pivot, "scale", Vector3.One * 0.001f, 0.12f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(QueueFree));
    }

    public void ApplyBake(float bake)
    {
        foreach (var g in _geoms) g.SetInstanceShaderParameter("bake", bake);
        if (_pivot != null) _pivot.Scale = _pivotScale * (1f - Def.BakeShrink * bake);
        if (IsSettled) // ride up as the crust puffs
        {
            float h = Pizza.DoughHeightAt(new Vector2(Position.X, Position.Z));
            Position = new Vector3(Position.X, _settleY + (h - _settleH), Position.Z);
        }
    }
}
