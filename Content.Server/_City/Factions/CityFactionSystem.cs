using Content.Shared._City.Factions;
using Robust.Shared.Prototypes;

namespace Content.Server._City.Factions;

/// <summary>
/// Server-side lifecycle and assignment for <see cref="CityFactionMemberComponent"/>,
/// synchronizing membership with vanilla <see cref="Content.Shared.NPC.Systems.NpcFactionSystem"/>.
/// </summary>
public sealed partial class CityFactionSystem : SharedCityFactionSystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CityFactionMemberComponent, ComponentStartup>(OnMemberStartup);
    }

    private void OnMemberStartup(Entity<CityFactionMemberComponent> ent, ref ComponentStartup args)
    {
        SyncNpcFaction(ent.Owner, ent.Comp);
    }

    public void AssignFaction(
        EntityUid entity,
        ProtoId<CityFactionPrototype> factionId,
        LocId? rank = null,
        bool replaceNpcFactions = true)
    {
        if (!ProtoMan.HasIndex(factionId))
        {
            Log.Error($"Unable to find CityFactionPrototype {factionId}");
            return;
        }

        var comp = EnsureComp<CityFactionMemberComponent>(entity);
        comp.Faction = factionId;
        comp.Rank = rank;
        comp.ReplaceNpcFactions = replaceNpcFactions;
        Dirty(entity, comp);

        SyncNpcFaction(entity, comp);
    }

    public void RemoveFaction(EntityUid entity)
    {
        if (!TryComp<CityFactionMemberComponent>(entity, out var comp))
            return;

        if (!string.IsNullOrEmpty(comp.Faction.Id) &&
            ProtoMan.TryIndex(comp.Faction, out var faction) &&
            faction.NpcFaction is { } npcFaction)
        {
            NpcFaction.RemoveFaction(entity, npcFaction);
        }

        RemComp<CityFactionMemberComponent>(entity);
    }

    private void SyncNpcFaction(EntityUid entity, CityFactionMemberComponent comp)
    {
        if (string.IsNullOrEmpty(comp.Faction.Id) ||
            !ProtoMan.TryIndex(comp.Faction, out var faction) ||
            faction.NpcFaction is not { } npcFaction)
        {
            return;
        }

        if (comp.ReplaceNpcFactions)
            NpcFaction.ClearFactions(entity, dirty: false);

        NpcFaction.AddFaction(entity, npcFaction, dirty: true);
    }
}
