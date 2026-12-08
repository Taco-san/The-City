using System.Numerics;
using Content.Client.Alerts;
using Content.Client.UserInterface.Systems.Alerts.Controls;
using Content.Shared._City.Sanity;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._City.Sanity;

/// <summary>
/// Client half of the Sanity (SP) system. Updates the HUD Sanity alert orb color and signed SP glyphs.
/// </summary>
public sealed partial class SanitySystem : SharedSanitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private static readonly Color NeutralColor = Color.FromHex("#4a5568");
    private static readonly Color PositiveColor = Color.FromHex("#2b9cff");
    private static readonly Color NegativeColor = Color.FromHex("#d93838");

    private readonly List<string> _glyphBuffer = new(3);

    public override void Initialize()
    {
        base.Initialize();

        _overlay.AddOverlay(new SanityOverlay());
        SubscribeLocalEvent<SanityAlertSpriteComponent, UpdateAlertSpriteEvent>(OnUpdateAlertSprite);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<SanityOverlay>();
    }

    /// <summary>
    /// Computes the display color for a Sanity (SP) value, interpolating from neutral grey
    /// toward blue for positive sanity and red for negative sanity.
    /// </summary>
    public static Color GetSanityColor(
        int sp,
        int minSp = SanityComponent.DefaultMinSanity,
        int maxSp = SanityComponent.DefaultMaxSanity)
    {
        var clamped = Math.Clamp(sp, minSp, maxSp);
        if (clamped > 0)
        {
            var ratio = maxSp > 0 ? Math.Clamp((float) clamped / maxSp, 0f, 1f) : 1f;
            return Color.InterpolateBetween(NeutralColor, PositiveColor, 0.25f + 0.75f * ratio);
        }

        if (clamped < 0)
        {
            var ratio = minSp < 0 ? Math.Clamp((float) clamped / minSp, 0f, 1f) : 1f;
            return Color.InterpolateBetween(NeutralColor, NegativeColor, 0.25f + 0.75f * ratio);
        }

        return NeutralColor;
    }

    private void OnUpdateAlertSprite(Entity<SanityAlertSpriteComponent> ent, ref UpdateAlertSpriteEvent args)
    {
        Entity<SpriteComponent?> spriteEnt = (args.SpriteViewEnt.Owner, args.SpriteViewEnt.Comp);

        var sp = 0;
        var minSp = SanityComponent.DefaultMinSanity;
        var maxSp = SanityComponent.DefaultMaxSanity;
        if (TryComp<SanityComponent>(args.ViewerEnt, out var sanity))
        {
            minSp = sanity.MinSanity;
            maxSp = sanity.MaxSanity;
            sp = Math.Clamp(sanity.Sanity, minSp, maxSp);
        }

        var bgColor = GetSanityColor(sp, minSp, maxSp);

        if (_sprite.LayerMapTryGet(spriteEnt, AlertVisualLayers.Base, out var baseLayer, false))
            _sprite.LayerSetColor(spriteEnt, baseLayer, bgColor);

        _glyphBuffer.Clear();
        if (sp == 0)
        {
            _glyphBuffer.Add("0");
        }
        else
        {
            _glyphBuffer.Add(sp > 0 ? "plus" : "minus");
            var abs = Math.Abs(sp);
            if (abs >= 10)
                _glyphBuffer.Add(((abs / 10) % 10).ToString());
            _glyphBuffer.Add((abs % 10).ToString());
        }

        var count = Math.Min(_glyphBuffer.Count, ent.Comp.GlyphLayers.Count);
        for (var i = 0; i < ent.Comp.GlyphLayers.Count; i++)
        {
            if (!_sprite.LayerMapTryGet(spriteEnt, ent.Comp.GlyphLayers[i], out var layer, false))
                continue;

            if (i >= count)
            {
                _sprite.LayerSetVisible(spriteEnt, layer, false);
                continue;
            }

            _sprite.LayerSetVisible(spriteEnt, layer, true);
            _sprite.LayerSetRsiState(spriteEnt, layer, _glyphBuffer[i]);

            var offsetX = (i - (count - 1) / 2f) * (ent.Comp.GlyphPitch / (float) EyeManager.PixelsPerMeter);
            _sprite.LayerSetOffset(spriteEnt, layer, new Vector2(offsetX, 0f));
        }
    }
}
