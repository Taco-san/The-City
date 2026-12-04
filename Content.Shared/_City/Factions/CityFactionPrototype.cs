using Content.Shared.NPC.Prototypes;
using Content.Shared.Radio;
using Content.Shared.Roles;
using Content.Shared.StatusIcon;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Factions;

/// <summary>
/// Defines a playable or NPC faction in The-City, linking its lobby department,
/// vanilla <see cref="NpcFactionPrototype"/> (which owns friendly/hostile relations),
/// radio channel, and status icon.
/// </summary>
[Prototype]
public sealed partial class CityFactionPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = string.Empty;

    [DataField(required: true)]
    public LocId Name = string.Empty;

    [DataField]
    public LocId? Description;

    [DataField]
    public Color Color = Color.White;

    /// <summary>
    /// Lobby department representing this faction.
    /// </summary>
    [DataField]
    public ProtoId<DepartmentPrototype>? Department;

    /// <summary>
    /// Vanilla NPC faction assigned to members on spawn (replaces NanoTrasen).
    /// </summary>
    [DataField]
    public ProtoId<NpcFactionPrototype>? NpcFaction;

    /// <summary>
    /// Primary faction radio channel (informational/queryable).
    /// </summary>
    [DataField]
    public ProtoId<RadioChannelPrototype>? RadioChannel;

    /// <summary>
    /// Optional HUD status icon shown over faction members.
    /// </summary>
    [DataField]
    public ProtoId<StatusIconPrototype>? StatusIcon;

    /// <summary>
    /// If true, anyone can see this faction's HUD badge (e.g., Fixer Associations).
    /// If false, only fellow faction members and ghosts see it (e.g., secretive Syndicates).
    /// </summary>
    [DataField]
    public bool PublicIcon = true;
}
