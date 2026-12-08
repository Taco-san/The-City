using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._City.Combat.StatusEffects;

/// <summary>
/// Raised on each active <see cref="CityStatusEffectComponent"/> entity on <see cref="Target"/>
/// when <see cref="Target"/> is struck during a clash.
/// </summary>
[ByRefEvent]
public readonly record struct CityStatusEffectClashHitEvent(
    EntityUid Target,
    EntityUid Attacker,
    bool IsClashLoss);

/// <summary>
/// Raised once on each active <see cref="CityStatusEffectComponent"/> entity on <see cref="Target"/>
/// when <see cref="Target"/> loses a clash (once per lost clash, not per coin).
/// </summary>
[ByRefEvent]
public readonly record struct CityStatusEffectClashLossEvent(
    EntityUid Target,
    EntityUid Winner);

/// <summary>
/// Optional Amount/Count override for a heads or tails coin roll.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class CityStatusEffectCoinOverride
{
    [DataField]
    public int Amount;

    [DataField]
    public int Count;
}

/// <summary>
/// Data-driven specification for applying a _City status effect on hit.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class CityStatusEffectSpec
{
    [DataField(required: true)]
    public EntProtoId Effect;

    [DataField]
    public int Amount;

    [DataField]
    public int Count;

    /// <summary>
    /// Optional override applied when the coin rolls heads (replaces base Amount/Count).
    /// Leave base Amount/Count at 0 to apply only on heads.
    /// </summary>
    [DataField]
    public CityStatusEffectCoinOverride? OnHeads;

    /// <summary>
    /// Optional override applied when the coin rolls tails (replaces base Amount/Count).
    /// Leave base Amount/Count at 0 to apply only on tails.
    /// </summary>
    [DataField]
    public CityStatusEffectCoinOverride? OnTails;

    /// <summary>
    /// If true, this status effect can trigger during the same clash instead of waiting for the next clash loss.
    /// </summary>
    [DataField]
    public bool Immediate;

    public (int Amount, int Count) ResolveForCoin(bool isHeads)
    {
        var coinOverride = isHeads ? OnHeads : OnTails;
        return coinOverride != null
            ? (coinOverride.Amount, coinOverride.Count)
            : (Amount, Count);
    }
}
