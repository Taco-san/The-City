using System.Diagnostics.CodeAnalysis;
using Content.Shared.Examine;
using Content.Shared.Inventory;
using Content.Shared.NPC.Systems;
using Content.Shared.PDA;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Factions;

/// <summary>
/// Shared queries and badge/examine display for <see cref="CityFactionPrototype"/> membership.
/// Diplomatic relations (friendly/hostile) delegate directly to upstream <see cref="NpcFactionSystem"/>.
/// </summary>
public abstract partial class SharedCityFactionSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] protected NpcFactionSystem NpcFaction = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CityFactionBadgeComponent, ExaminedEvent>(OnBadgeExamined);
        SubscribeLocalEvent<InventoryComponent, ExaminedEvent>(OnInventoryExamined);
        SubscribeLocalEvent<CityFactionMemberComponent, ExaminedEvent>(OnMemberExamined);
    }

    private void OnBadgeExamined(Entity<CityFactionBadgeComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange ||
            string.IsNullOrEmpty(ent.Comp.Faction.Id) ||
            !ProtoMan.TryIndex(ent.Comp.Faction, out var faction))
        {
            return;
        }

        PushAffiliationMarkup(ref args, faction, ent.Comp.Rank);
    }

    private void OnInventoryExamined(Entity<InventoryComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        if (!TryGetWornBadge(ent.Owner, out var badge) ||
            string.IsNullOrEmpty(badge.Faction.Id) ||
            !ProtoMan.TryIndex(badge.Faction, out var faction))
        {
            return;
        }

        PushAffiliationMarkup(ref args, faction, badge.Rank);
    }

    private void OnMemberExamined(Entity<CityFactionMemberComponent> ent, ref ExaminedEvent args)
    {
        // Mobs with an inventory display affiliation via worn badges so disguises/undercover work naturally.
        if (!args.IsInDetailsRange ||
            HasComp<InventoryComponent>(ent.Owner) ||
            string.IsNullOrEmpty(ent.Comp.Faction.Id) ||
            !ProtoMan.TryIndex(ent.Comp.Faction, out var faction))
        {
            return;
        }

        PushAffiliationMarkup(ref args, faction, ent.Comp.Rank);
    }

    private void PushAffiliationMarkup(
        ref ExaminedEvent args,
        CityFactionPrototype faction,
        LocId? rank)
    {
        var colorHex = faction.Color.ToHex();
        var factionName = Loc.GetString(faction.Name);

        if (rank is { } rankLoc)
        {
            args.PushMarkup(Loc.GetString(
                "city-faction-examine-rank",
                ("color", colorHex),
                ("faction", factionName),
                ("rank", Loc.GetString(rankLoc))));
        }
        else
        {
            args.PushMarkup(Loc.GetString(
                "city-faction-examine",
                ("color", colorHex),
                ("faction", factionName)));
        }
    }

    public bool TryGetWornBadge(
        EntityUid uid,
        [NotNullWhen(true)] out CityFactionBadgeComponent? bestBadge)
    {
        bestBadge = null;

        var enumerator = _inventory.GetSlotEnumerator(uid, SlotFlags.WITHOUT_POCKET);
        while (enumerator.NextItem(out var item))
        {
            if (TryComp<CityFactionBadgeComponent>(item, out var itemBadge) &&
                (bestBadge == null || itemBadge.Priority > bestBadge.Priority))
            {
                bestBadge = itemBadge;
            }

            if (TryComp<PdaComponent>(item, out var pda) &&
                pda.ContainedId is { } containedId &&
                TryComp<CityFactionBadgeComponent>(containedId, out var idBadge) &&
                (bestBadge == null || idBadge.Priority > bestBadge.Priority))
            {
                bestBadge = idBadge;
            }
        }

        return bestBadge != null;
    }

    public bool TryGetDisplayedFaction(
        EntityUid uid,
        [NotNullWhen(true)] out CityFactionPrototype? faction,
        out LocId? rank)
    {
        if (TryComp<CityFactionBadgeComponent>(uid, out var selfBadge))
        {
            rank = selfBadge.Rank;
            if (!string.IsNullOrEmpty(selfBadge.Faction.Id) && ProtoMan.TryIndex(selfBadge.Faction, out faction))
                return true;

            faction = null;
            return false;
        }

        if (HasComp<InventoryComponent>(uid))
        {
            if (TryGetWornBadge(uid, out var wornBadge) &&
                !string.IsNullOrEmpty(wornBadge.Faction.Id) &&
                ProtoMan.TryIndex(wornBadge.Faction, out faction))
            {
                rank = wornBadge.Rank;
                return true;
            }

            faction = null;
            rank = null;
            return false;
        }

        if (TryComp<CityFactionMemberComponent>(uid, out var member) &&
            !string.IsNullOrEmpty(member.Faction.Id) &&
            ProtoMan.TryIndex(member.Faction, out faction))
        {
            rank = member.Rank;
            return true;
        }

        faction = null;
        rank = null;
        return false;
    }

    public bool TryGetFaction(
        EntityUid uid,
        [NotNullWhen(true)] out CityFactionPrototype? faction,
        CityFactionMemberComponent? comp = null)
    {
        faction = null;
        if (!Resolve(uid, ref comp, false) || string.IsNullOrEmpty(comp.Faction.Id))
            return false;

        return ProtoMan.TryIndex(comp.Faction, out faction);
    }

    public bool IsInFaction(
        EntityUid uid,
        ProtoId<CityFactionPrototype> factionId,
        CityFactionMemberComponent? comp = null)
    {
        return Resolve(uid, ref comp, false) && comp.Faction == factionId;
    }

    public bool AreSameFaction(EntityUid a, EntityUid b)
    {
        return TryComp<CityFactionMemberComponent>(a, out var compA) &&
               TryComp<CityFactionMemberComponent>(b, out var compB) &&
               compA.Faction == compB.Faction;
    }

    public bool AreAllied(EntityUid a, EntityUid b)
    {
        return AreSameFaction(a, b) || NpcFaction.IsEntityFriendly(a, b);
    }

    public bool AreHostile(EntityUid a, EntityUid b)
    {
        if (AreSameFaction(a, b))
            return false;

        return NpcFaction.IsEntityHostile(a, b);
    }

    public bool TryGetFactionForDepartment(
        ProtoId<DepartmentPrototype> departmentId,
        [NotNullWhen(true)] out CityFactionPrototype? faction)
    {
        foreach (var candidate in ProtoMan.EnumeratePrototypes<CityFactionPrototype>())
        {
            if (candidate.Department == departmentId)
            {
                faction = candidate;
                return true;
            }
        }

        faction = null;
        return false;
    }

    public bool TryGetFactionForJob(
        ProtoId<JobPrototype> jobId,
        [NotNullWhen(true)] out CityFactionPrototype? faction)
    {
        foreach (var candidate in ProtoMan.EnumeratePrototypes<CityFactionPrototype>())
        {
            if (candidate.Department is not { } deptId ||
                !ProtoMan.TryIndex(deptId, out var dept))
            {
                continue;
            }

            if (dept.Roles.Contains(jobId))
            {
                faction = candidate;
                return true;
            }
        }

        faction = null;
        return false;
    }
}
