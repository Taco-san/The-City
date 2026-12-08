using System.Numerics;
using Content.Shared._City.Sanity;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Utility;

namespace Content.Client._City.Sanity;

/// <summary>
/// Draws a small 8x8 world-pixel Sanity (SP) indicator at the top-right of each entity with
/// <see cref="SanityComponent"/>, tinted according to their current sanity.
/// </summary>
public sealed partial class SanityOverlay : Overlay
{
    [Dependency] private IEntityManager _entManager = default!;

    private readonly SharedTransformSystem _transform;
    private readonly SharedContainerSystem _container;
    private readonly SpriteSystem _sprite;
    private readonly SanitySystem _sanity;

    // Sizes and offsets in world pixels (32 world px = 1 tile), scaled by camera zoom.
    private const float WorldHudSize = 8f;
    private const float WorldOffsetX = 8f;
    private const float WorldOffsetY = -16f;

    private static readonly SpriteSpecifier OrbIcon =
        new SpriteSpecifier.Rsi(new ResPath("/Textures/_City/Interface/Alerts/sanity.rsi"), "bg");

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public SanityOverlay()
    {
        IoCManager.InjectDependencies(this);
        _transform = _entManager.System<SharedTransformSystem>();
        _container = _entManager.System<SharedContainerSystem>();
        _sprite = _entManager.System<SpriteSystem>();
        _sanity = _entManager.System<SanitySystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl == null)
            return;

        var handle = args.ScreenHandle;
        var bounds = args.WorldBounds.Enlarged(1f);
        var texture = _sprite.Frame0(OrbIcon);
        var query = _entManager.EntityQueryEnumerator<SanityComponent, SpriteComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var sanity, out var sprite, out var xform))
        {
            if (xform.MapID != args.MapId ||
                !sprite.Visible ||
                _container.IsEntityInContainer(uid) ||
                !_sanity.IsInActiveCombat(uid, sanity))
            {
                continue;
            }

            var worldPos = _transform.GetWorldPosition(xform);
            if (!bounds.Contains(worldPos))
                continue;

            var centerScreen = args.ViewportControl.WorldToScreen(worldPos);
            var unitRightScreen = args.ViewportControl.WorldToScreen(worldPos + new Vector2(1f, 0f));
            var worldScale = (unitRightScreen - centerScreen).Length() / EyeManager.PixelsPerMeter;
            if (worldScale <= 0.01f)
                continue;

            var hudSize = WorldHudSize * worldScale;
            var topLeft = centerScreen + new Vector2(WorldOffsetX * worldScale, WorldOffsetY * worldScale);
            var color = SanitySystem.GetSanityColor(sanity.Sanity, sanity.MinSanity, sanity.MaxSanity);

            handle.DrawTextureRect(texture, UIBox2.FromDimensions(topLeft, new Vector2(hudSize, hudSize)), color);
        }
    }
}
