using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// Added to an attacker while a clash weapon swing is winding up.
/// Removed once the swing lands, misses, or is resolved by a clash.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ActiveSwingComponent : Component
{
    /// <summary>
    /// The weapon (with <see cref="ClashWeaponComponent"/>) being swung.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Weapon;

    /// <summary>
    /// When the wind-up started. Used by the client telegraph to show progress.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan StartTime;

    /// <summary>
    /// When the wind-up finishes and the swing lands uncontested.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan EndTime;

    /// <summary>
    /// World-space facing angle of the attacker when the swing started.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle Direction;

    /// <summary>
    /// Set once this swing has been consumed by a clash.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Clashed;

    /// <summary>
    /// Shape of the attack area for this swing.
    /// </summary>
    [DataField, AutoNetworkedField]
    public ClashAttackShape AttackShape = ClashAttackShape.Cone;

    /// <summary>
    /// Reach of the attack area in tiles.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float AttackRange = SharedClashSystem.ClashRange;

    /// <summary>
    /// Full angular width of the cone when <see cref="AttackShape"/> is <see cref="ClashAttackShape.Cone"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle AttackAngle = SharedClashSystem.ClashArc;
}
