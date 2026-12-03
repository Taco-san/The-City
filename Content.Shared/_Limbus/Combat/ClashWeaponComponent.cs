using Content.Shared.Damage.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Limbus.Combat;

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
    /// Damage type dealt to the loser of a clash.
    /// </summary>
    [DataField, AutoNetworkedField]
    public ProtoId<DamageTypePrototype> ClashDamageType = "Slash";
}
