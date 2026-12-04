using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Factions;

/// <summary>
/// Attached to wearable items (ID cards, coats, pins) to publicly display a faction affiliation
/// and optional rank when worn or examined. Unequipping or pocketing the item hides the badge.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CityFactionBadgeComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public ProtoId<CityFactionPrototype> Faction;

    /// <summary>
    /// Optional LocId for rank/title displayed on examine (e.g., <c>city-zwei-rank-fixer</c>).
    /// </summary>
    [DataField, AutoNetworkedField]
    public LocId? Rank;

    /// <summary>
    /// Priority used when multiple faction badges are equipped (highest wins; e.g. ID card 10 over coat 0).
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Priority;
}
