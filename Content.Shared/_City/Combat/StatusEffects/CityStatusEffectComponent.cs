using Robust.Shared.GameStates;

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
    /// Potency / intensity of the status effect.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Amount;

    /// <summary>
    /// Remaining charges / stacks. When Count reaches 0, the status effect disappears completely.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Count;
}
