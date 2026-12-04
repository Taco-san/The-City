using Robust.Shared.GameStates;

namespace Content.Shared._City.Combat;

/// <summary>
/// Attached to a fighter who joined an ongoing clash as an assister.
/// Roots the assister until the clash resolves and stores the resolved assist bonuses from their weapon/stance.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ClashAssistComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid PrimaryAlly;

    [DataField, AutoNetworkedField]
    public EntityUid Target;

    [DataField, AutoNetworkedField]
    public EntityUid Weapon;

    [DataField, AutoNetworkedField]
    public int BasePower;

    [DataField, AutoNetworkedField]
    public int CoinPower;

    [DataField, AutoNetworkedField]
    public int CoinCount;

    [DataField, AutoNetworkedField]
    public int EnemyPowerPenalty;

    [DataField, AutoNetworkedField]
    public bool IsFlanking;

    /// <summary>
    /// Server-only on-win assist effects resolved from the assister's weapon/stance on join.
    /// </summary>
    [ViewVariables]
    public float WinBonusDamageScale;

    [ViewVariables]
    public int WinEnemySpDrain;

    [ViewVariables]
    public TimeSpan WinExtraStaggerDuration;

    [ViewVariables]
    public float? WinStaggerSpeedModifier;

    [ViewVariables]
    public float WinCleaveKnockbackRadius;
}
