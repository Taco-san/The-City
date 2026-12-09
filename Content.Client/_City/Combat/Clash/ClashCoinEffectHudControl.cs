using System.Numerics;
using Content.Client.Resources;
using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Combat.StatusEffects;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Floating HUD panel mounted above <see cref="ClashStanceHudControl"/> when hovering over
/// a coin in the weapon overlay, displaying the status effects that coin inflicts.
/// </summary>
public sealed class ClashCoinEffectHudControl : PanelContainer
{
    private static readonly Color TitleColor = Color.FromHex("#f2c14e");
    private static readonly Color EffectColor = Color.White;
    private static readonly Color SubEffectColor = Color.FromHex("#c6c9d8");
    private static readonly Color MutedColor = Color.FromHex("#8d91a6");
    private static readonly Color ImmediateColor = Color.FromHex("#7fc8ff");

    private readonly IPrototypeManager _prototypes;
    private readonly IComponentFactory _components;
    private readonly SpriteSystem _sprite;
    private readonly Font _headerFont;
    private readonly Font _bodyFont;

    private readonly Label _titleLabel;
    private readonly BoxContainer _entriesContainer;

    public ClashCoinEffectHudControl(IEntityManager entities, IPrototypeManager prototypes, IComponentFactory components)
    {
        _prototypes = prototypes;
        _components = components;
        _sprite = entities.System<SpriteSystem>();

        var cache = IoCManager.Resolve<IResourceCache>();
        _headerFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
        _bodyFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 10);
        var frameTexture = cache.GetTexture("/Textures/_City/Interface/Clash/clash_hud_frame.png");

        HorizontalAlignment = HAlignment.Center;
        Margin = new Thickness(0, 0, 0, 4);
        MouseFilter = MouseFilterMode.Ignore;
        Visible = false;

        var panelStyle = new StyleBoxTexture
        {
            Texture = frameTexture,
            ContentMarginLeftOverride = 12,
            ContentMarginRightOverride = 12,
            ContentMarginTopOverride = 6,
            ContentMarginBottomOverride = 7,
        };
        panelStyle.SetPatchMargin(StyleBox.Margin.All, 12);
        PanelOverride = panelStyle;

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalAlignment = HAlignment.Center,
            SeparationOverride = 3,
            MouseFilter = MouseFilterMode.Ignore,
        };

        _titleLabel = new Label
        {
            FontOverride = _headerFont,
            FontColorOverride = TitleColor,
            HorizontalAlignment = HAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };

        _entriesContainer = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalAlignment = HAlignment.Center,
            SeparationOverride = 2,
            MouseFilter = MouseFilterMode.Ignore,
        };

        root.AddChild(_titleLabel);
        root.AddChild(_entriesContainer);
        AddChild(root);
    }

    public void UpdateCoin(EffectiveClashStats stats, int coinIndex)
    {
        _titleLabel.Text = Loc.GetString("city-clash-hud-coin-effect-title", ("index", coinIndex));
        _entriesContainer.RemoveAllChildren();

        if (!stats.CoinStatusEffects.TryGetValue(coinIndex, out var effects) || effects.Count == 0)
        {
            _entriesContainer.AddChild(new Label
            {
                Text = Loc.GetString("city-clash-hud-coin-effect-none"),
                FontOverride = _bodyFont,
                FontColorOverride = MutedColor,
                HorizontalAlignment = HAlignment.Center,
                MouseFilter = MouseFilterMode.Ignore,
            });
            return;
        }

        foreach (var spec in effects)
        {
            AddEffectEntry(spec, stats.ImmediateStatusEffects);
        }
    }

    private void AddEffectEntry(CityStatusEffectSpec spec, bool weaponImmediate)
    {
        var displayName = ResolveEffectName(spec.Effect, out var icon);
        var isImmediate = weaponImmediate || spec.Immediate;

        if (spec.OnHeads == null && spec.OnTails == null)
        {
            var row = CreateEntryRow(icon);
            row.AddChild(new Label
            {
                Text = Loc.GetString(
                    "city-clash-hud-coin-effect-entry",
                    ("name", displayName),
                    ("amount", spec.Amount),
                    ("count", spec.Count)),
                FontOverride = _bodyFont,
                FontColorOverride = EffectColor,
                MouseFilter = MouseFilterMode.Ignore,
            });

            if (isImmediate)
            {
                row.AddChild(new Label
                {
                    Text = Loc.GetString("city-clash-hud-coin-effect-immediate"),
                    FontOverride = _bodyFont,
                    FontColorOverride = ImmediateColor,
                    MouseFilter = MouseFilterMode.Ignore,
                });
            }

            _entriesContainer.AddChild(row);
            return;
        }

        var headerRow = CreateEntryRow(icon);
        headerRow.AddChild(new Label
        {
            Text = displayName,
            FontOverride = _bodyFont,
            FontColorOverride = EffectColor,
            MouseFilter = MouseFilterMode.Ignore,
        });

        if (isImmediate)
        {
            headerRow.AddChild(new Label
            {
                Text = Loc.GetString("city-clash-hud-coin-effect-immediate"),
                FontOverride = _bodyFont,
                FontColorOverride = ImmediateColor,
                MouseFilter = MouseFilterMode.Ignore,
            });
        }

        _entriesContainer.AddChild(headerRow);

        var (headsAmount, headsCount) = spec.ResolveForCoin(isHeads: true);
        if (headsAmount != 0 || headsCount != 0)
        {
            _entriesContainer.AddChild(new Label
            {
                Text = Loc.GetString(
                    "city-clash-hud-coin-effect-heads",
                    ("amount", headsAmount),
                    ("count", headsCount)),
                FontOverride = _bodyFont,
                FontColorOverride = SubEffectColor,
                HorizontalAlignment = HAlignment.Center,
                MouseFilter = MouseFilterMode.Ignore,
            });
        }

        var (tailsAmount, tailsCount) = spec.ResolveForCoin(isHeads: false);
        if (tailsAmount != 0 || tailsCount != 0)
        {
            _entriesContainer.AddChild(new Label
            {
                Text = Loc.GetString(
                    "city-clash-hud-coin-effect-tails",
                    ("amount", tailsAmount),
                    ("count", tailsCount)),
                FontOverride = _bodyFont,
                FontColorOverride = SubEffectColor,
                HorizontalAlignment = HAlignment.Center,
                MouseFilter = MouseFilterMode.Ignore,
            });
        }
    }

    private BoxContainer CreateEntryRow(Robust.Shared.Utility.SpriteSpecifier? icon)
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 5,
            MouseFilter = MouseFilterMode.Ignore,
        };

        if (icon != null)
        {
            row.AddChild(new TextureRect
            {
                Texture = _sprite.Frame0(icon),
                SetSize = new Vector2(14, 14),
                Stretch = TextureRect.StretchMode.KeepAspectCentered,
                MouseFilter = MouseFilterMode.Ignore,
            });
        }

        return row;
    }

    private string ResolveEffectName(EntProtoId effectId, out Robust.Shared.Utility.SpriteSpecifier? icon)
    {
        icon = null;
        if (!_prototypes.TryIndex<EntityPrototype>(effectId, out var proto))
            return effectId.Id;

        if (proto.TryComp<CityStatusEffectComponent>(out var statusComp, _components))
            icon = statusComp.Icon;

        var raw = string.IsNullOrWhiteSpace(proto.Name) ? effectId.Id : proto.Name;
        return string.Concat(char.ToUpper(raw[0]).ToString(), raw.Substring(1));
    }
}
