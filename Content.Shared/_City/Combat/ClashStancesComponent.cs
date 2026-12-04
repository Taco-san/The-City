using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Combat;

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
    int StanceCount)
{
    public int MinPower => BasePower;
    public int MaxPower => BasePower + CoinCount * CoinPower;
}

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
