using Content.Shared._City.Combat.StatusEffects;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// Bonuses contributed when assisting an ally's clash with this weapon or stance.
/// Combat roll modifiers add onto the assisted primary fighter's clash stats.
/// </summary>
[DataDefinition]
public sealed partial class ClashAssistStats
{
    [DataField]
    public int BasePower;

    [DataField]
    public int CoinPower;

    [DataField]
    public int CoinCount;

    [DataField]
    public int EnemyPowerPenalty;

    [DataField]
    public int FlankEnemyPowerPenalty;

    [DataField]
    public float WinBonusDamageScale;

    [DataField]
    public int WinEnemySpDrain;

    [DataField]
    public TimeSpan WinExtraStaggerDuration = TimeSpan.Zero;

    [DataField]
    public float? WinStaggerSpeedModifier;

    [DataField]
    public float WinCleaveKnockbackRadius;

    public bool HasAnyStat =>
        BasePower != 0 ||
        CoinPower != 0 ||
        CoinCount != 0 ||
        EnemyPowerPenalty != 0 ||
        FlankEnemyPowerPenalty != 0 ||
        WinBonusDamageScale > 0f ||
        WinEnemySpDrain > 0 ||
        WinExtraStaggerDuration > TimeSpan.Zero ||
        WinCleaveKnockbackRadius > 0f;
}

/// <summary>
/// A single fighting stance on a <see cref="ClashWeaponComponent"/>.
/// Base power always comes from the weapon itself; stances vary coin power, max coins,
/// and optionally override damage, wind-up duration, or sin affinity.
/// </summary>
[DataDefinition]
public sealed partial class ClashStance
{
    [DataField(required: true)]
    public LocId Name = string.Empty;

    [DataField]
    public int CoinPower = 3;

    [DataField]
    public int CoinCount = 2;

    [DataField]
    public DamageSpecifier? MaxDamage;

    [DataField]
    public ProtoId<DamageTypePrototype>? ClashDamageType;

    [DataField]
    public TimeSpan? WindupDuration;

    [DataField]
    public SinAffinity? SinAffinity;

    [DataField]
    public ClashAssistStats? Assist;

    /// <summary>
    /// Optional per-coin status effects override (1-based coin keys: 1, 2, ...).
    /// </summary>
    [DataField]
    public Dictionary<int, List<CityStatusEffectSpec>>? CoinStatusEffects;

    /// <summary>
    /// Optional override for <see cref="ClashWeaponComponent.ImmediateStatusEffects"/>.
    /// </summary>
    [DataField]
    public bool? ImmediateStatusEffects;

    /// <summary>
    /// Optional override for <see cref="ClashWeaponComponent.AttackShape"/>.
    /// </summary>
    [DataField]
    public ClashAttackShape? AttackShape;

    /// <summary>
    /// Optional override for <see cref="ClashWeaponComponent.AttackRange"/>.
    /// </summary>
    [DataField]
    public float? AttackRange;

    /// <summary>
    /// Optional override for <see cref="ClashWeaponComponent.AttackAngle"/>.
    /// </summary>
    [DataField]
    public Angle? AttackAngle;
}

/// <summary>
/// Resolved combat stats for a clash weapon, combining the weapon's fixed base power
/// with the active <see cref="ClashStance"/> (if any).
/// </summary>
public readonly record struct EffectiveClashStats(
    int BasePower,
    int CoinPower,
    int CoinCount,
    TimeSpan WindupDuration,
    SinAffinity SinAffinity,
    DamageSpecifier MaxDamage,
    ProtoId<DamageTypePrototype> ClashDamageType,
    LocId? StanceName,
    int ActiveStanceIndex,
    int StanceCount,
    ClashAssistStats Assist,
    Dictionary<int, List<CityStatusEffectSpec>> CoinStatusEffects,
    bool ImmediateStatusEffects = false,
    ClashAttackShape AttackShape = ClashAttackShape.Cone,
    float AttackRange = SharedClashSystem.ClashRange,
    Angle AttackAngle = default);

/// <summary>
/// Adds switchable fighting stances to a <see cref="ClashWeaponComponent"/> entity.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ClashStancesComponent : Component
{
    [DataField(required: true)]
    public List<ClashStance> Stances = new();

    [DataField, AutoNetworkedField]
    public int ActiveStanceIndex;

    [DataField]
    public SoundSpecifier? SwitchSound = new SoundPathSpecifier(
        "/Audio/Effects/thudswoosh.ogg",
        AudioParams.Default.WithVolume(-6f).WithPitchScale(1.35f));
}
