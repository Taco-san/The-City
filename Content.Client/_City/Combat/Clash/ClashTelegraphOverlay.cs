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
    private readonly Vector2[] _quad = new Vector2[4];
    private readonly Vector2[] _quadEdge = new Vector2[5];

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

            var range = swing.AttackRange;
            var angle = swing.AttackAngle;

            if (swing.Clashed)
            {
                DrawShape(handle, position, swing.Direction, swing.AttackShape, range, angle, ClashedColor);
                continue;
            }

            var total = (swing.EndTime - swing.StartTime).TotalSeconds;
            var progress = total <= 0
                ? 1f
                : (float) Math.Clamp((curTime - swing.StartTime).TotalSeconds / total, 0, 1);

            // Full reach of the strike.
            DrawShape(handle, position, swing.Direction, swing.AttackShape, range, angle, ConeColor);
            DrawShapeEdge(handle, position, swing.Direction, swing.AttackShape, range, angle, EdgeColor);

            // Wind-up progress, growing outward and shifting orange -> red.
            DrawShape(
                handle,
                position,
                swing.Direction,
                swing.AttackShape,
                range * progress,
                angle,
                Color.InterpolateBetween(FillStart, FillEnd, progress));
        }
    }

    private void DrawShape(
        DrawingHandleWorld handle,
        Vector2 position,
        Angle direction,
        ClashAttackShape shape,
        float range,
        Angle angle,
        Color color)
    {
        if (shape == ClashAttackShape.Square)
            DrawSquare(handle, position, direction, range, color);
        else
            DrawCone(handle, position, direction, range, angle, color);
    }

    private void DrawShapeEdge(
        DrawingHandleWorld handle,
        Vector2 position,
        Angle direction,
        ClashAttackShape shape,
        float range,
        Angle angle,
        Color color)
    {
        if (shape == ClashAttackShape.Square)
            DrawSquareEdge(handle, position, direction, range, color);
        else
            DrawEdge(handle, position, direction, range, angle, color);
    }

    private void FillArc(Vector2 position, Angle direction, float radius, Angle arcAngle, Vector2[] verts, int offset)
    {
        var arc = arcAngle.Theta;
        var step = arc / (Segments - 1);

        for (var i = 0; i < Segments; i++)
        {
            var angle = new Angle(direction.Theta - arc / 2 + i * step);
            verts[i + offset] = position + angle.ToWorldVec() * radius;
        }
    }

    private void DrawCone(DrawingHandleWorld handle, Vector2 position, Angle direction, float radius, Angle arcAngle, Color color)
    {
        if (radius <= 0.01f)
            return;

        _fan[0] = position;
        FillArc(position, direction, radius, arcAngle, _fan, 1);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _fan, color);
    }

    private void DrawEdge(DrawingHandleWorld handle, Vector2 position, Angle direction, float radius, Angle arcAngle, Color color)
    {
        if (radius <= 0.01f)
            return;

        _edge[0] = position;
        FillArc(position, direction, radius, arcAngle, _edge, 1);
        _edge[^1] = position;
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, _edge, color);
    }

    private void FillSquare(Vector2 position, Angle direction, float size, Vector2[] verts)
    {
        var forward = direction.ToWorldVec();
        var right = new Vector2(-forward.Y, forward.X);
        var halfWidth = size * 0.5f;

        verts[0] = position - right * halfWidth;
        verts[1] = position + right * halfWidth;
        verts[2] = position + forward * size + right * halfWidth;
        verts[3] = position + forward * size - right * halfWidth;
    }

    private void DrawSquare(DrawingHandleWorld handle, Vector2 position, Angle direction, float size, Color color)
    {
        if (size <= 0.01f)
            return;

        FillSquare(position, direction, size, _quad);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _quad, color);
    }

    private void DrawSquareEdge(DrawingHandleWorld handle, Vector2 position, Angle direction, float size, Color color)
    {
        if (size <= 0.01f)
            return;

        FillSquare(position, direction, size, _quadEdge);
        _quadEdge[4] = _quadEdge[0];
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, _quadEdge, color);
    }
}
