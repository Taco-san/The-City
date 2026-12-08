using Content.Shared._City.Combat.StatusEffects;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// The seven sins used for weapon affinity. Currently informational only.
/// </summary>
public enum SinAffinity : byte
{
    None,
    Wrath,
    Lust,
    Sloth,
    Gluttony,
    Gloom,
    Pride,
    Envy,
}

/// <summary>
/// Geometric shape of a clash weapon's attack/telegraph area.
/// </summary>
public enum ClashAttackShape : byte
{
    Cone,
    Square,
}

/// <summary>
/// Marks a melee weapon as using the real-time clash system instead of instant melee hits.
/// Clash Power = BasePower + (number of heads among CoinCount flips) * CoinPower.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ClashWeaponComponent : Component
{
    [DataField, AutoNetworkedField]
    public int BasePower = 4;

    [DataField, AutoNetworkedField]
    public int CoinPower = 3;

    [DataField, AutoNetworkedField]
    public int CoinCount = 2;

    /// <summary>
    /// How long the swing winds up before it lands uncontested.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan WindupDuration = TimeSpan.FromSeconds(0.45);

    [DataField, AutoNetworkedField]
    public SinAffinity SinAffinity = SinAffinity.None;

    /// <summary>
    /// Determines the damage type proportions for post-clash damage (scaled to <see cref="BasePower"/> and
    /// <see cref="CoinPower"/>). Falls back to <see cref="Content.Shared.Weapons.Melee.MeleeWeaponComponent.Damage"/> if empty.
    /// </summary>
    [DataField, AutoNetworkedField]
    public DamageSpecifier MaxDamage = new();

    /// <summary>
    /// Fallback damage type dealt if both <see cref="MaxDamage"/> and melee damage are empty.
    /// </summary>
    [DataField, AutoNetworkedField]
    public ProtoId<DamageTypePrototype> ClashDamageType = "Slash";

    /// <summary>
    /// Default assist bonuses added to an ally's clash when assisting with this weapon
    /// (overridden per-stance by <see cref="ClashStance.Assist"/> when specified).
    /// </summary>
    [DataField]
    public ClashAssistStats Assist = new();

    /// <summary>
    /// Per-coin status effects inflicted on hit (1-based coin keys: 1, 2, ...).
    /// Overridden per-stance by <see cref="ClashStance.CoinStatusEffects"/> when specified.
    /// </summary>
    [DataField]
    public Dictionary<int, List<CityStatusEffectSpec>> CoinStatusEffects = new();

    /// <summary>
    /// If true, status effects inflicted by this weapon can trigger immediately during the same clash
    /// instead of waiting for the next clash loss.
    /// </summary>
    [DataField]
    public bool ImmediateStatusEffects;

    /// <summary>
    /// Shape of the attack area for this weapon (overridden per-stance by <see cref="ClashStance.AttackShape"/>).
    /// </summary>
    [DataField, AutoNetworkedField]
    public ClashAttackShape AttackShape = ClashAttackShape.Cone;

    /// <summary>
    /// Reach of the attack area in tiles (overridden per-stance by <see cref="ClashStance.AttackRange"/>).
    /// </summary>
    [DataField, AutoNetworkedField]
    public float AttackRange = SharedClashSystem.ClashRange;

    /// <summary>
    /// Full angular width of the cone when <see cref="AttackShape"/> is <see cref="ClashAttackShape.Cone"/>
    /// (overridden per-stance by <see cref="ClashStance.AttackAngle"/>).
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle AttackAngle = SharedClashSystem.ClashArc;
}
