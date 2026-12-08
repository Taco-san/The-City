using System.Globalization;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared._City.Combat.StatusEffects;
using Content.Shared.StatusEffectNew;
using Content.Shared.StatusEffectNew.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Utility;

namespace Content.Client._City.Combat.StatusEffects;

/// <summary>
/// Draws active and pending <see cref="CityStatusEffectComponent"/> icons with their Amount (left) and Count (right)
/// anchored at the bottom-left under each affected entity's feet, scaled with camera zoom.
/// </summary>
public sealed partial class CityStatusEffectOverlay : Overlay
{
    [Dependency] private IEntityManager _entManager = default!;

    private readonly SharedTransformSystem _transform;
    private readonly StatusEffectsSystem _statusEffects;
    private readonly SpriteSystem _sprite;
    private readonly Font _countFont;

    // Screen-space offset from entity center in world pixels (32 world px = 1 tile),
    // so rows stay centered under the feet in all camera/grid orientations.
    private const float WorldFootOffsetX = 0f;
    private const float WorldFootOffsetY = 17f;

    // Sizes in world pixels (32 world px = 1 tile), scaled by camera zoom so size stays locked to the sprite.
    private const float WorldIconSize = 8f;
    private const float WorldIconSpacing = 14f;
    private const float WorldRowSpacing = 10f;
    private const float WorldOverlap = 1f;
    private const float FontWorldScale = 0.22f;
    private const int MaxPerRow = 4;

    private static readonly Color AmountColor = Color.White;
    private static readonly Color CountColor = Color.FromHex("#7fc8ff");
    private static readonly Color ShadowColor = Color.Black.WithAlpha(0.85f);

    private readonly record struct StatusEntry(SpriteSpecifier Icon, int Amount, int Count, float Alpha);

    private readonly List<StatusEntry> _visible = new();

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public CityStatusEffectOverlay()
    {
        IoCManager.InjectDependencies(this);
        _transform = _entManager.System<SharedTransformSystem>();
        _statusEffects = _entManager.System<StatusEffectsSystem>();
        _sprite = _entManager.System<SpriteSystem>();

        var cache = IoCManager.Resolve<IResourceCache>();
        _countFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 16);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl == null)
            return;

        var handle = args.ScreenHandle;
        var bounds = args.WorldBounds.Enlarged(1f);
        var query = _entManager.EntityQueryEnumerator<StatusEffectContainerComponent, SpriteComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out _, out var sprite, out var xform))
        {
            if (xform.MapID != args.MapId || !sprite.Visible)
                continue;

            var worldPos = _transform.GetWorldPosition(xform);
            if (!bounds.Contains(worldPos))
                continue;

            if (!_statusEffects.TryEffectsWithComp<CityStatusEffectComponent>(uid, out var effects) ||
                effects.Count == 0)
            {
                continue;
            }

            _visible.Clear();
            foreach (var effect in effects)
            {
                var comp = effect.Comp1;
                var icon = comp.Icon;
                var pendingIcon = comp.PendingIcon;
                var count = comp.Count;
                var amount = comp.Amount;
                var pendingCount = comp.PendingCount;
                var pendingAmount = comp.PendingAmount;

                if (count > 0 && icon != null)
                    _visible.Add(new StatusEntry(icon, amount, count, 1f));

                if (pendingCount > 0 && (pendingIcon ?? icon) is { } nextIcon)
                {
                    var alpha = pendingIcon != null ? 1f : 0.45f;
                    _visible.Add(new StatusEntry(nextIcon, pendingAmount, pendingCount, alpha));
                }
            }

            if (_visible.Count == 0)
                continue;

            var centerScreen = args.ViewportControl.WorldToScreen(worldPos);
            var unitRightScreen = args.ViewportControl.WorldToScreen(worldPos + new Vector2(1f, 0f));
            var worldScale = (unitRightScreen - centerScreen).Length() / EyeManager.PixelsPerMeter;
            if (worldScale <= 0.01f)
                continue;

            var anchorScreen = centerScreen + new Vector2(WorldFootOffsetX * worldScale, WorldFootOffsetY * worldScale);
            DrawEffectRows(handle, anchorScreen, worldScale);
        }
    }

    private void DrawEffectRows(DrawingHandleScreen handle, Vector2 anchor, float worldScale)
    {
        var iconSize = WorldIconSize * worldScale;
        var iconSpacing = WorldIconSpacing * worldScale;
        var rowSpacing = WorldRowSpacing * worldScale;
        var overlap = WorldOverlap * worldScale;
        var fontScale = FontWorldScale * worldScale;
        var shadowOffset = Math.Max(1f, 0.35f * worldScale);

        var total = _visible.Count;
        for (var i = 0; i < total; i++)
        {
            var row = i / MaxPerRow;
            var col = i % MaxPerRow;
            var rowCount = Math.Min(MaxPerRow, total - row * MaxPerRow);
            var rowWidth = (rowCount - 1) * iconSpacing + iconSize;

            var x = anchor.X - rowWidth / 2f + col * iconSpacing;
            var y = anchor.Y + row * rowSpacing;
            var topLeft = new Vector2(x, y);

            var entry = _visible[i];
            var texture = _sprite.Frame0(entry.Icon);
            handle.DrawTextureRect(
                texture,
                UIBox2.FromDimensions(topLeft, new Vector2(iconSize, iconSize)),
                Color.White.WithAlpha(entry.Alpha));

            if (entry.Amount > 0)
            {
                var amountText = entry.Amount.ToString(CultureInfo.InvariantCulture);
                var amountDims = handle.GetDimensions(_countFont, amountText, fontScale);
                var amountPos = topLeft + new Vector2(-amountDims.X + overlap, iconSize - amountDims.Y + overlap);
                DrawShadowedText(handle, amountPos, amountText, fontScale, shadowOffset, AmountColor.WithAlpha(entry.Alpha));
            }

            var countText = entry.Count.ToString(CultureInfo.InvariantCulture);
            var countDims = handle.GetDimensions(_countFont, countText, fontScale);
            var countPos = topLeft + new Vector2(iconSize - overlap, iconSize - countDims.Y + overlap);
            DrawShadowedText(handle, countPos, countText, fontScale, shadowOffset, CountColor.WithAlpha(entry.Alpha));
        }
    }

    private void DrawShadowedText(
        DrawingHandleScreen handle,
        Vector2 pos,
        string text,
        float scale,
        float shadowOffset,
        Color color)
    {
        handle.DrawString(_countFont, pos + new Vector2(shadowOffset, shadowOffset), text, scale, ShadowColor);
        handle.DrawString(_countFont, pos, text, scale, color);
    }
}
