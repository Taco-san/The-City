using Content.Shared._City.Factions;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._City.Factions;

/// <summary>
/// <see cref="JobSpecial"/> that assigns a <see cref="CityFactionPrototype"/> (and optional rank)
/// to a player when spawned into a job.
/// </summary>
public sealed partial class CityFactionSpecial : JobSpecial
{
    [DataField(required: true)]
    public ProtoId<CityFactionPrototype> Faction;

    [DataField]
    public LocId? Rank;

    [DataField]
    public bool ReplaceNpcFactions = true;

    public override void AfterEquip(EntityUid mob)
    {
        var entMan = IoCManager.Resolve<IEntityManager>();
        var factions = entMan.System<CityFactionSystem>();
        factions.AssignFaction(mob, Faction, Rank, ReplaceNpcFactions);
    }
}
