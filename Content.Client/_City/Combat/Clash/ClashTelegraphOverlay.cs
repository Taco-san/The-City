using System.Numerics;
using Content.Shared._City.Combat.Clash;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Draws the wind-up telegraph for every entity with <see cref="ActiveSwingComponent"/>:
/// a faint cone showing where the strike will land, filling outward as the wind-up progresses.
/// </summary>
public sealed partial class ClashTelegraphOverlay : Overlay
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    private readonly SharedTransformSystem _transform;

    private static readonly Color ConeColor = Color.Red.WithAlpha(0.15f);
    private static readonly Color EdgeColor = Color.Red.WithAlpha(0.8f);
    private static readonly Color FillStart = Color.Orange.WithAlpha(0.3f);
    private static readonly Color FillEnd = Color.Red.WithAlpha(0.55f);
    private static readonly Color ClashedColor = Color.Yellow.WithAlpha(0.6f);

    private const int Segments = 16;
    private readonly Vector2[] _fan = new Vector2[Segments + 1];
    private readonly Vector2[] _edge = new Vector2[Segments + 2];

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public ClashTelegraphOverlay()
    {
        IoCManager.InjectDependencies(this);
        _transform = _entManager.System<SharedTransformSystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var curTime = _timing.CurTime;
        var query = _entManager.EntityQueryEnumerator<ActiveSwingComponent, TransformComponent>();

        while (query.MoveNext(out _, out var swing, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var position = _transform.GetWorldPosition(xform);
            if (!args.WorldBounds.Contains(position))
                continue;

            var range = SharedClashSystem.ClashRange;

            if (swing.Clashed)
            {
                DrawCone(handle, position, swing.Direction, range, ClashedColor);
                continue;
            }

            var total = (swing.EndTime - swing.StartTime).TotalSeconds;
            var progress = total <= 0
                ? 1f
                : (float) Math.Clamp((curTime - swing.StartTime).TotalSeconds / total, 0, 1);

            // Full reach of the strike.
            DrawCone(handle, position, swing.Direction, range, ConeColor);
            DrawEdge(handle, position, swing.Direction, range, EdgeColor);

            // Wind-up progress, growing outward and shifting orange -> red.
            DrawCone(handle, position, swing.Direction, range * progress, Color.InterpolateBetween(FillStart, FillEnd, progress));
        }
    }

    private void FillArc(Vector2 position, Angle direction, float radius, Vector2[] verts, int offset)
    {
        var arc = SharedClashSystem.ClashArc.Theta;
        var step = arc / (Segments - 1);

        for (var i = 0; i < Segments; i++)
        {
            var angle = new Angle(direction.Theta - arc / 2 + i * step);
            verts[i + offset] = position + angle.ToWorldVec() * radius;
        }
    }

    private void DrawCone(DrawingHandleWorld handle, Vector2 position, Angle direction, float radius, Color color)
    {
        if (radius <= 0.01f)
            return;

        _fan[0] = position;
        FillArc(position, direction, radius, _fan, 1);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _fan, color);
    }

    private void DrawEdge(DrawingHandleWorld handle, Vector2 position, Angle direction, float radius, Color color)
    {
        _edge[0] = position;
        FillArc(position, direction, radius, _edge, 1);
        _edge[^1] = position;
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, _edge, color);
    }
}
