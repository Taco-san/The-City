using Content.Shared.Actions;
using Robust.Shared.GameStates;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// Tracks whether a fighter has disabled automatic faction alignment and ally protection in clashes,
/// allowing friendly duels and hits against allied entities, along with the hotbar toggle action entity.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ClashFriendlyDuelComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Enabled;

    [DataField, AutoNetworkedField]
    public EntityUid? ActionEntity;
}

public sealed partial class ToggleFriendlyDuelActionEvent : InstantActionEvent;
