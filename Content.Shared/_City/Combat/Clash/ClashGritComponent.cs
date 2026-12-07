using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// Granted to a fighter after winning an outnumbered clash. Adds bonus base power to subsequent clashes
/// until it expires out of combat.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ClashGritComponent : Component
{
    [DataField, AutoNetworkedField]
    public int BonusBasePower;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan ExpiresAt;
}
