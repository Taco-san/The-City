using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Factions;
using Robust.Shared.Maths;

namespace Content.Client._City.Combat.Clash;

public enum ClashRelation : byte
{
    Self,
    Ally,
    Enemy,
    Neutral,
}

/// <summary>
/// Resolves local-player clash participation and Self/Ally/Enemy color coding across HUD and world overlays.
/// </summary>
public static class ClashVisualHelper
{
    public static readonly Color SelfColor = Color.FromHex("#3dd66e");
    public static readonly Color AllyColor = Color.FromHex("#4da3ff");
    public static readonly Color EnemyColor = Color.FromHex("#ef4444");
    public static readonly Color NeutralColor = Color.FromHex("#f2c14e");

    public readonly record struct LocalClashContext(
        EntityUid Viewer,
        EntityUid FriendlyPrimary,
        ClashRollComponent FriendlyRoll,
        EntityUid EnemyPrimary,
        ClashRollComponent? EnemyRoll,
        bool ViewerIsPrimary);

    public static Color GetRelationColor(ClashRelation relation)
    {
        return relation switch
        {
            ClashRelation.Self => SelfColor,
            ClashRelation.Ally => AllyColor,
            ClashRelation.Enemy => EnemyColor,
            _ => NeutralColor,
        };
    }

    public static bool TryGetLocalClash(
        IEntityManager entManager,
        EntityUid? viewer,
        out LocalClashContext context)
    {
        if (viewer is not { } uid || entManager.Deleted(uid))
        {
            context = default;
            return false;
        }

        if (entManager.TryGetComponent<ClashRollComponent>(uid, out var ownRoll))
        {
            entManager.TryGetComponent<ClashRollComponent>(ownRoll.Opponent, out var oppRoll);
            context = new LocalClashContext(uid, uid, ownRoll, ownRoll.Opponent, oppRoll, ViewerIsPrimary: true);
            return true;
        }

        if (entManager.TryGetComponent<ClashAssistComponent>(uid, out var assist) &&
            entManager.TryGetComponent<ClashRollComponent>(assist.PrimaryAlly, out var allyRoll))
        {
            entManager.TryGetComponent<ClashRollComponent>(allyRoll.Opponent, out var oppRoll);
            context = new LocalClashContext(uid, assist.PrimaryAlly, allyRoll, allyRoll.Opponent, oppRoll, ViewerIsPrimary: false);
            return true;
        }

        context = default;
        return false;
    }

    public static ClashRelation GetClashRelation(
        IEntityManager entManager,
        SharedCityFactionSystem? factions,
        EntityUid? viewer,
        EntityUid fighter,
        in LocalClashContext? localClash)
    {
        if (viewer is not { } viewerUid || entManager.Deleted(viewerUid))
            return ClashRelation.Neutral;

        if (fighter == viewerUid)
            return ClashRelation.Self;

        if (localClash is { } local)
        {
            if (fighter == local.FriendlyPrimary || local.FriendlyRoll.Assisters.Contains(fighter))
                return ClashRelation.Ally;

            if (fighter == local.EnemyPrimary || (local.EnemyRoll != null && local.EnemyRoll.Assisters.Contains(fighter)))
                return ClashRelation.Enemy;
        }

        if (factions == null)
            return ClashRelation.Neutral;

        var primary = entManager.TryGetComponent<ClashAssistComponent>(fighter, out var assist)
            ? assist.PrimaryAlly
            : fighter;

        if (factions.AreAllied(viewerUid, fighter))
            return ClashRelation.Ally;

        if (factions.AreHostile(viewerUid, fighter))
            return ClashRelation.Enemy;

        if (primary != fighter && primary.IsValid())
        {
            if (factions.AreAllied(viewerUid, primary))
                return ClashRelation.Ally;

            if (factions.AreHostile(viewerUid, primary))
                return ClashRelation.Enemy;
        }

        if (entManager.TryGetComponent<ClashRollComponent>(primary, out var primaryRoll) &&
            primaryRoll.Opponent.IsValid())
        {
            if (factions.AreAllied(viewerUid, primaryRoll.Opponent))
                return ClashRelation.Enemy;

            if (factions.AreHostile(viewerUid, primaryRoll.Opponent))
                return ClashRelation.Ally;
        }

        return ClashRelation.Neutral;
    }
}
