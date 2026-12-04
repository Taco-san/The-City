using Content.Shared.Alert;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._City.Sanity;

/// <summary>
/// Tracks an entity's Sanity (SP) from <see cref="MinSanity"/> (-45) to <see cref="MaxSanity"/> (+45)
/// and resets it back to 0 after <see cref="OutOfCombatResetDelay"/> out of combat.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class SanityComponent : Component
{
    public const int DefaultMinSanity = -45;
    public const int DefaultMaxSanity = 45;

    [DataField, AutoNetworkedField]
    public int Sanity;

    [DataField, AutoNetworkedField]
    public int MinSanity = DefaultMinSanity;

    [DataField, AutoNetworkedField]
    public int MaxSanity = DefaultMaxSanity;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan LastCombatTime;

    [DataField]
    public TimeSpan OutOfCombatResetDelay = TimeSpan.FromSeconds(30);

    [DataField]
    public ProtoId<AlertPrototype> SanityAlert = "CitySanity";
}
