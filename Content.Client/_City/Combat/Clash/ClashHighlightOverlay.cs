using System.Numerics;
using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Factions;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Draws world-space clash tether and assist link lines between participating fighters,
/// colored green for yourself, blue for allies, and red for enemies.
/// Character sprite outlines are handled by <see cref="ClashOutlineSystem"/>.
/// </summary>
public sealed partial class ClashHighlightOverlay : Overlay
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    private readonly SharedTransformSystem _transform;

    private const float PrimaryEdgeOffset = 0.38f;
    private const float AssistEdgeOffset = 0.34f;
    private const float SparkRadius = 0.08f;

    private readonly Vector2[] _diamond = new Vector2[4];

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public ClashHighlightOverlay()
    {
        IoCManager.InjectDependencies(this);
        _transform = _entManager.System<SharedTransformSystem>();
        ZIndex = (int) DrawDepth.BelowMobs;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var bounds = args.WorldAABB.Enlarged(2f);
        var viewer = _player.LocalSession?.AttachedEntity;
        ClashVisualHelper.LocalClashContext? localClash = ClashVisualHelper.TryGetLocalClash(_entManager, viewer, out var ctx)
            ? ctx
            : null;
        _entManager.TrySystem<SharedCityFactionSystem>(out var factions);

        // Clash tether lines between primary clashers.
        var rollQuery = _entManager.EntityQueryEnumerator<ClashRollComponent, TransformComponent>();
        while (rollQuery.MoveNext(out var uid, out var roll, out var xform))
        {
            if (xform.MapID != args.MapId ||
                !roll.Opponent.IsValid() ||
                uid.Id >= roll.Opponent.Id ||
                !_entManager.TryGetComponent<TransformComponent>(roll.Opponent, out var oppXform) ||
                oppXform.MapID != args.MapId)
            {
                continue;
            }

            var posA = _transform.GetWorldPosition(xform);
            var posB = _transform.GetWorldPosition(oppXform);
            if (!bounds.Contains(posA) && !bounds.Contains(posB))
                continue;

            var delta = posB - posA;
            var dist = delta.Length();
            if (dist <= PrimaryEdgeOffset * 2f + 0.05f)
                continue;

            var dir = delta / dist;
            var edgeA = posA + dir * PrimaryEdgeOffset;
            var edgeB = posB - dir * PrimaryEdgeOffset;
            var mid = (edgeA + edgeB) * 0.5f;

            var relA = ClashVisualHelper.GetClashRelation(_entManager, factions, viewer, uid, localClash);
            var relB = ClashVisualHelper.GetClashRelation(_entManager, factions, viewer, roll.Opponent, localClash);
            var isLocal = localClash is { } local &&
                          (uid == local.FriendlyPrimary || uid == local.EnemyPrimary);
            var alpha = isLocal ? 0.72f : 0.42f;

            handle.DrawLine(edgeA, mid, ClashVisualHelper.GetRelationColor(relA).WithAlpha(alpha));
            handle.DrawLine(mid, edgeB, ClashVisualHelper.GetRelationColor(relB).WithAlpha(alpha));

            if (isLocal)
                DrawDiamond(handle, mid, SparkRadius, ClashCoinDrawer.HeadsColor.WithAlpha(0.85f));
        }

        // Subtle link lines from assisters to their primary ally.
        var assistQuery = _entManager.EntityQueryEnumerator<ClashAssistComponent, TransformComponent>();
        while (assistQuery.MoveNext(out var uid, out var assist, out var xform))
        {
            if (xform.MapID != args.MapId ||
                !assist.PrimaryAlly.IsValid() ||
                !_entManager.TryGetComponent<TransformComponent>(assist.PrimaryAlly, out var allyXform) ||
                allyXform.MapID != args.MapId)
            {
                continue;
            }

            var pos = _transform.GetWorldPosition(xform);
            var allyPos = _transform.GetWorldPosition(allyXform);
            if (!bounds.Contains(pos) && !bounds.Contains(allyPos))
                continue;

            var delta = allyPos - pos;
            var dist = delta.Length();
            if (dist <= AssistEdgeOffset + PrimaryEdgeOffset + 0.04f)
                continue;

            var dir = delta / dist;
            var rel = ClashVisualHelper.GetClashRelation(_entManager, factions, viewer, uid, localClash);
            var color = ClashVisualHelper.GetRelationColor(rel).WithAlpha(0.42f);
            handle.DrawLine(pos + dir * AssistEdgeOffset, allyPos - dir * PrimaryEdgeOffset, color);
        }
    }

    private void DrawDiamond(DrawingHandleWorld handle, Vector2 center, float radius, Color color)
    {
        _diamond[0] = center + new Vector2(0f, -radius);
        _diamond[1] = center + new Vector2(radius, 0f);
        _diamond[2] = center + new Vector2(0f, radius);
        _diamond[3] = center + new Vector2(-radius, 0f);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _diamond, color);
    }
}
