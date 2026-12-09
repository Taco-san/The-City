using System.Numerics;
using Content.Client.Resources;
using Content.Shared._City.Combat.Clash;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Compact HUD widget mounted above the hands hotbar showing the held clash weapon's
/// active stance (if any, with box indicators), base power, interactive coin slots, and coin power.
/// </summary>
public sealed class ClashStanceHudControl : PanelContainer
{
    private static readonly Color StanceBorderColor = Color.FromHex("#8a6411");
    private static readonly Color StanceColor = Color.FromHex("#f2c14e");
    private static readonly Color InactiveBoxBackground = Color.FromHex("#101118");
    private static readonly Color HintColor = Color.FromHex("#a4a8bc");
    private static readonly Color StatColor = Color.White;
    private static readonly Color SeparatorColor = Color.FromHex("#6a6d80");

    private readonly BoxContainer _stanceRow;
    private readonly Label _stanceLabel;
    private readonly BoxContainer _stanceBoxesRow;
    private readonly Label _keyHintLabel;
    private readonly Label _baseLabel;
    private readonly BoxContainer _coinsRow;
    private readonly Label _coinLabel;

    private int? _hoveredCoinIndex;

    public event Action<int?>? OnCoinHoverChanged;

    public ClashStanceHudControl()
    {
        HorizontalAlignment = HAlignment.Center;
        Margin = new Thickness(0, 0, 0, 4);
        MouseFilter = MouseFilterMode.Ignore;
        Visible = false;

        var cache = IoCManager.Resolve<IResourceCache>();
        var headerFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
        var statFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
        var frameTexture = cache.GetTexture("/Textures/_City/Interface/Clash/clash_hud_frame.png");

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

        _stanceLabel = CreateLabel(headerFont, StanceColor);
        _stanceBoxesRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 3,
            MouseFilter = MouseFilterMode.Ignore,
        };
        _keyHintLabel = CreateLabel(headerFont, HintColor);

        _stanceRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 6,
            MouseFilter = MouseFilterMode.Ignore,
            Children =
            {
                _stanceLabel,
                _stanceBoxesRow,
                _keyHintLabel,
            },
        };

        _baseLabel = CreateLabel(statFont, StatColor);
        _coinsRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 3,
            MouseFilter = MouseFilterMode.Ignore,
        };
        _coinLabel = CreateLabel(statFont, StanceColor);

        var statsRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 6,
            MouseFilter = MouseFilterMode.Ignore,
            Children =
            {
                _baseLabel,
                CreateSeparator(statFont),
                _coinsRow,
                CreateSeparator(statFont),
                _coinLabel,
            },
        };

        root.AddChild(_stanceRow);
        root.AddChild(statsRow);
        AddChild(root);
    }

    public void UpdateStats(EffectiveClashStats stats, string? keyHint)
    {
        var hasStance = stats.StanceName != null;
        _stanceRow.Visible = hasStance;

        if (stats.StanceName is { } stanceName)
        {
            _stanceLabel.Text = Loc.GetString(
                "city-clash-hud-stance",
                ("stance", Loc.GetString(stanceName)));

            var hasMultiple = stats.StanceCount > 1;
            _stanceBoxesRow.Visible = hasMultiple;
            RebuildStanceBoxes(hasMultiple ? stats.ActiveStanceIndex : 0, hasMultiple ? stats.StanceCount : 0);

            var showHint = hasMultiple && !string.IsNullOrWhiteSpace(keyHint);
            _keyHintLabel.Visible = showHint;
            if (showHint)
                _keyHintLabel.Text = Loc.GetString("city-clash-hud-key-hint", ("key", keyHint!));
        }

        _baseLabel.Text = Loc.GetString("city-clash-hud-base", ("value", stats.BasePower));
        _coinLabel.Text = Loc.GetString("city-clash-hud-coin", ("value", stats.CoinPower));

        RebuildCoins(stats);
    }

    public void ClearHover()
    {
        if (_hoveredCoinIndex == null)
            return;

        _hoveredCoinIndex = null;
        OnCoinHoverChanged?.Invoke(null);
    }

    private void RebuildStanceBoxes(int activeIndex, int count)
    {
        _stanceBoxesRow.RemoveAllChildren();
        for (var i = 0; i < count; i++)
        {
            var isActive = i == activeIndex;
            _stanceBoxesRow.AddChild(new PanelContainer
            {
                SetSize = new Vector2(8, 8),
                MouseFilter = MouseFilterMode.Ignore,
                PanelOverride = new StyleBoxFlat
                {
                    BackgroundColor = isActive ? StanceColor : InactiveBoxBackground,
                    BorderColor = isActive ? StanceBorderColor : HintColor,
                    BorderThickness = new Thickness(1),
                },
            });
        }
    }

    private void RebuildCoins(EffectiveClashStats stats)
    {
        _coinsRow.RemoveAllChildren();
        ClearHover();

        for (var i = 1; i <= stats.CoinCount; i++)
        {
            var coinIndex = i;
            var hasEffects = stats.CoinStatusEffects.TryGetValue(coinIndex, out var effects) && effects.Count > 0;
            var coin = new CoinSlotControl(hasEffects);

            coin.OnMouseEntered += _ =>
            {
                _hoveredCoinIndex = coinIndex;
                coin.SetHovered(true);
                OnCoinHoverChanged?.Invoke(coinIndex);
            };

            coin.OnMouseExited += _ =>
            {
                coin.SetHovered(false);
                if (_hoveredCoinIndex == coinIndex)
                {
                    _hoveredCoinIndex = null;
                    OnCoinHoverChanged?.Invoke(null);
                }
            };

            _coinsRow.AddChild(coin);
        }
    }

    private static Label CreateLabel(Font font, Color color)
    {
        return new Label
        {
            FontOverride = font,
            FontColorOverride = color,
            MouseFilter = MouseFilterMode.Ignore,
        };
    }

    private static Label CreateSeparator(Font font)
    {
        var label = CreateLabel(font, SeparatorColor);
        label.Text = "|";
        return label;
    }

    private sealed class CoinSlotControl : Control
    {
        private const float CoinSize = 18f;
        private const float BaseRadius = 6.5f;

        private static readonly Color HoverFill = Color.FromHex("#ffe07d");
        private static readonly Color HoverEdge = Color.White;

        private readonly ClashCoinDrawer _drawer = new();
        private readonly bool _hasEffects;
        private bool _hovered;

        public CoinSlotControl(bool hasEffects)
        {
            _hasEffects = hasEffects;
            MinSize = new Vector2(CoinSize, CoinSize);
            VerticalAlignment = VAlignment.Center;
            MouseFilter = MouseFilterMode.Stop;
        }

        public void SetHovered(bool hovered)
        {
            _hovered = hovered;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);

            var center = new Vector2(PixelWidth / 2f, PixelHeight / 2f);
            var radius = BaseRadius * UIScale * (_hovered ? 1.15f : 1f);
            var fill = _hovered ? HoverFill : ClashCoinDrawer.HeadsColor;
            var edge = _hovered ? HoverEdge : ClashCoinDrawer.HeadsEdge;

            _drawer.DrawStaticCoin(handle, center, radius, fill, edge);

            if (_hasEffects)
            {
                // Subtle inner pip to indicate this coin inflicts status effects on hover.
                _drawer.DrawStaticCoin(handle, center, radius * 0.28f, edge, edge);
            }
        }
    }
}
