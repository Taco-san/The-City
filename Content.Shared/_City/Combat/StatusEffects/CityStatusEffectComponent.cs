using Robust.Shared.GameStates;
using Robust.Shared.Utility;

namespace Content.Shared._City.Combat.StatusEffects;

/// <summary>
/// Central state component attached to every _City status effect entity.
/// Tracks Amount (potency) and Count (remaining charges); when Count reaches 0, the effect is removed.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedCityStatusEffectSystem))]
public sealed partial class CityStatusEffectComponent : Component
{
    /// <summary>
    /// Optional icon displayed under the affected entity by the client status effect overlay.
    /// </summary>
    [DataField]
    public SpriteSpecifier? Icon;

    /// <summary>
    /// Optional transparent/pending icon displayed while stacks are queued for the next clash.
    /// </summary>
    [DataField]
    public SpriteSpecifier? PendingIcon;

    /// <summary>
    /// Potency / intensity of the status effect.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Amount;

    /// <summary>
    /// Remaining charges / stacks. When Count reaches 0 (and PendingCount is 0), the status effect disappears.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Count;

    /// <summary>
    /// Potency queued during the current clash to be promoted after the clash ends.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int PendingAmount;

    /// <summary>
    /// Count queued during the current clash to be promoted after the clash ends.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int PendingCount;
}
