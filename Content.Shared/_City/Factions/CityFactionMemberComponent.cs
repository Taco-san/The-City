using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Factions;

/// <summary>
/// Marks a player or NPC entity as belonging to a <see cref="CityFactionPrototype"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CityFactionMemberComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public ProtoId<CityFactionPrototype> Faction;

    /// <summary>
    /// Optional LocId for rank/title displayed on examine (e.g., <c>city-zwei-rank-fixer</c>).
    /// </summary>
    [DataField, AutoNetworkedField]
    public LocId? Rank;

    /// <summary>
    /// When true, replaces existing <see cref="Content.Shared.NPC.Components.NpcFactionMemberComponent"/> entries
    /// (such as default NanoTrasen) with this faction's <see cref="CityFactionPrototype.NpcFaction"/> on startup.
    /// </summary>
    [DataField]
    public bool ReplaceNpcFactions = true;
}
