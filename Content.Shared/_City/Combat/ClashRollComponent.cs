using Content.Shared.Damage;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._City.Combat;

[Serializable, NetSerializable]
public enum ClashOutcome : byte
{
    Tie,
    Win,
    Lose,
}

/// <summary>
/// One round of a clash from one fighter's point of view: every remaining coin is flipped,
/// and whoever has the lower power loses a coin.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class ClashRound
{
    /// <summary>
    /// Coin results this round, one per remaining coin. True = heads.
    /// </summary>
    [DataField]
    public List<bool> Coins = new();

    [DataField]
    public int Power;

    [DataField]
    public ClashOutcome Outcome;

    /// <summary>
    /// Larger of both fighters' remaining coin counts in this round. Identical on both components so rounds stay in sync.
    /// </summary>
    [DataField]
    public int RoundMaxCoins;

    /// <summary>
    /// Effective base power for this round (snapshotted so mid-clash joining doesn't alter earlier rounds).
    /// </summary>
    [DataField]
    public int RoundBasePower;

    /// <summary>
    /// Effective coin power for this round (snapshotted so mid-clash joining doesn't alter earlier rounds).
    /// </summary>
    [DataField]
    public int RoundCoinPower;
}

/// <summary>
/// Added to both fighters while a clash plays out. The server rolls every round up front, then the rounds play
/// back on a fixed schedule (see <see cref="SharedClashSystem"/> timing helpers) so the client can animate them.
/// Each round, the loser loses a coin. A fighter who loses with no coins to spare loses the clash outright.
/// Fighters are rooted until <see cref="ResolveTime"/>, when the server applies the final result.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ClashRollComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Opponent;

    /// <summary>
    /// Assisters fighting alongside this primary clasher.
    /// </summary>
    [DataField, AutoNetworkedField]
    public List<EntityUid> Assisters = new();

    /// <summary>
    /// Outnumbered Grit base power bonus active on this side.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int OutnumberedGritBonus;

    /// <summary>
    /// Total base power penalty applied to this side by enemy Pierce assisters.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int EnemyPowerPenalty;

    /// <summary>
    /// The weapon used by this fighter when the clash began.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid Weapon;

    [DataField, AutoNetworkedField]
    public int BasePower;

    [DataField, AutoNetworkedField]
    public int CoinPower;

    /// <summary>
    /// Coins this fighter entered the clash with.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int StartCoins;

    [DataField, AutoNetworkedField]
    public List<ClashRound> Rounds = new();

    /// <summary>
    /// Overall clash result from this fighter's point of view.
    /// </summary>
    [DataField, AutoNetworkedField]
    public ClashOutcome FinalOutcome;

    /// <summary>
    /// Leftover coin flips rolled during the post-clash damage phase for the winner. True = heads.
    /// Empty for the loser and on ties.
    /// </summary>
    [DataField, AutoNetworkedField]
    public List<bool> DamageCoins = new();

    /// <summary>
    /// Number of leftover coins rolled in the post-clash damage phase. Identical on both fighters' components
    /// so phase timing stays in lockstep; 0 on ties.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int DamageRollCount;

    /// <summary>
    /// Total guaranteed base damage dealt at the start of the damage phase, for overlay display.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float DamageBaseAmount;

    /// <summary>
    /// Total damage added per heads coin during the damage phase, for overlay display.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float DamagePerCoinAmount;

    /// <summary>
    /// When the first round starts.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan StartTime;

    /// <summary>
    /// When the server applies the final result.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan ResolveTime;

    /// <summary>
    /// The fighter whose swing triggered the clash. Only the initiator's component drives round and final
    /// resolution. Server-only.
    /// </summary>
    [ViewVariables]
    public bool Initiator;

    /// <summary>
    /// Guaranteed base damage dealt when entering the post-clash damage phase. Server-only.
    /// </summary>
    [ViewVariables]
    public DamageSpecifier DamageBase = new();

    /// <summary>
    /// Damage dealt per heads coin landed during the post-clash damage phase. Server-only.
    /// </summary>
    [ViewVariables]
    public DamageSpecifier DamagePerCoin = new();

    /// <summary>
    /// Whether the opening guaranteed base hit has been applied. Server-only.
    /// </summary>
    [ViewVariables]
    public bool DamageBaseApplied;

    /// <summary>
    /// Number of post-clash damage coins whose hit/glance has been applied. Server-only.
    /// </summary>
    [ViewVariables]
    public int ProcessedDamageCoins;

    /// <summary>
    /// Rounds whose result (push/step) the server has applied. Server-only.
    /// </summary>
    [ViewVariables]
    public int ProcessedRounds;

    /// <summary>
    /// Coin-land sound cursor (round, coin). Server-only.
    /// </summary>
    [ViewVariables]
    public int SoundRound;

    [ViewVariables]
    public int SoundCoin;

    /// <summary>
    /// Coin-land sound cursor for the post-clash damage phase. Server-only.
    /// </summary>
    [ViewVariables]
    public int SoundDamageCoin;

    /// <summary>
    /// Base effective stats of the primary clasher before team modifiers. Server-only.
    /// </summary>
    [ViewVariables]
    public EffectiveClashStats PrimaryStats;

    /// <summary>
    /// Coin owners this fighter started round 0 with (before round 0 resolved). Server-only.
    /// </summary>
    [ViewVariables]
    public List<EntityUid> InitialCoinOwners = new();

    /// <summary>
    /// Bonus coin owners added by assisters who joined during the currently undecided round. Server-only.
    /// </summary>
    [ViewVariables]
    public List<EntityUid> PendingBonusCoinOwners = new();

    /// <summary>
    /// Surviving coin owners after each simulated round index, for mid-clash re-simulation. Server-only.
    /// </summary>
    [ViewVariables]
    public List<List<EntityUid>> CoinOwnersAfterRound = new();
}
