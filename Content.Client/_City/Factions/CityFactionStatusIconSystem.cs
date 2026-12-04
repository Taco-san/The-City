using Content.Shared._City.Factions;
using Content.Shared.Ghost.Components;
using Content.Shared.Inventory;
using Content.Shared.StatusIcon.Components;
using Robust.Client.Player;

namespace Content.Client._City.Factions;

/// <summary>
/// Displays a faction's <see cref="CityFactionPrototype.StatusIcon"/> over entities based on
/// worn public badges (<see cref="CityFactionBadgeComponent"/>) or true membership
/// (<see cref="CityFactionMemberComponent"/>).
/// </summary>
public sealed partial class CityFactionStatusIconSystem : SharedCityFactionSystem
{
    [Dependency] private IPlayerManager _player = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<InventoryComponent, GetStatusIconsEvent>(OnInventoryStatusIcons);
        SubscribeLocalEvent<CityFactionMemberComponent, GetStatusIconsEvent>(OnMemberStatusIcons);
    }

    private void OnInventoryStatusIcons(Entity<InventoryComponent> ent, ref GetStatusIconsEvent args)
    {
        if (!TryGetDisplayedFaction(ent.Owner, out var displayedFaction, out _) ||
            !displayedFaction.PublicIcon ||
            displayedFaction.StatusIcon is not { } publicIconId ||
            !ProtoMan.TryIndex(publicIconId, out var publicIcon))
        {
            return;
        }

        args.StatusIcons.Add(publicIcon);
    }

    private void OnMemberStatusIcons(Entity<CityFactionMemberComponent> ent, ref GetStatusIconsEvent args)
    {
        if (string.IsNullOrEmpty(ent.Comp.Faction.Id) ||
            !ProtoMan.TryIndex(ent.Comp.Faction, out var trueFaction) ||
            trueFaction.StatusIcon is not { } iconId ||
            !ProtoMan.TryIndex(iconId, out var iconProto))
        {
            return;
        }

        if (trueFaction.PublicIcon)
        {
            // Mobs with an inventory display public affiliation via worn badges above.
            if (!HasComp<InventoryComponent>(ent.Owner))
                args.StatusIcons.Add(iconProto);

            return;
        }

        var viewer = _player.LocalSession?.AttachedEntity;
        if (viewer != null &&
            (viewer.Value == ent.Owner ||
             HasComp<GhostComponent>(viewer.Value) ||
             AreSameFaction(viewer.Value, ent.Owner)))
        {
            args.StatusIcons.Add(iconProto);
        }
    }
}
