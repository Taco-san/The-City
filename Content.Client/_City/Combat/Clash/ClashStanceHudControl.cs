using System.Text;
using Content.Shared._City.Combat.Clash;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Compact HUD widget mounted above the hands hotbar showing the held clash weapon's
/// active stance (if any) along with its base power, coin power, and max coin count.
/// </summary>
public sealed class ClashStanceHudControl : PanelContainer
{
    private static readonly Color PanelBackground = Color.FromHex("#181922").WithAlpha(0.88f);
    private static readonly Color StanceBorderColor = Color.FromHex("#8a6411");
    private static readonly Color PlainBorderColor = Color.FromHex("#5a5d72");
    private static readonly Color StanceColor = Color.FromHex("#f2c14e");
    private static readonly Color HintColor = Color.FromHex("#a4a8bc");
    private static readonly Color StatColor = Color.White;
    private static readonly Color SeparatorColor = Color.FromHex("#6a6d80");

    private readonly StyleBoxFlat _panelStyle;
    private readonly BoxContainer _stanceRow;
    private readonly Label _stanceLabel;
    private readonly Label _pipsLabel;
    private readonly Label _keyHintLabel;
    private readonly Label _baseLabel;
    private readonly Label _coinLabel;
    private readonly Label _maxCoinsLabel;

    public ClashStanceHudControl()
    {
        HorizontalAlignment = HAlignment.Center;
        Margin = new Thickness(0, 0, 0, 4);
        MouseFilter = MouseFilterMode.Ignore;
        Visible = false;

        _panelStyle = new StyleBoxFlat
        {
            BackgroundColor = PanelBackground,
            BorderColor = PlainBorderColor,
            BorderThickness = new Thickness(1),
            ContentMarginLeftOverride = 10,
            ContentMarginRightOverride = 10,
            ContentMarginTopOverride = 4,
            ContentMarginBottomOverride = 5,
        };
        PanelOverride = _panelStyle;

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalAlignment = HAlignment.Center,
            SeparationOverride = 2,
            MouseFilter = MouseFilterMode.Ignore,
        };

        _stanceLabel = CreateLabel(StanceColor);
        _pipsLabel = CreateLabel(HintColor);
        _keyHintLabel = CreateLabel(HintColor);

        _stanceRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            SeparationOverride = 6,
            MouseFilter = MouseFilterMode.Ignore,
            Children =
            {
                _stanceLabel,
                _pipsLabel,
                _keyHintLabel,
            },
        };

        _baseLabel = CreateLabel(StatColor);
        _coinLabel = CreateLabel(StanceColor);
        _maxCoinsLabel = CreateLabel(StatColor);

        var statsRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            SeparationOverride = 6,
            MouseFilter = MouseFilterMode.Ignore,
            Children =
            {
                _baseLabel,
                CreateSeparator(),
                _coinLabel,
                CreateSeparator(),
                _maxCoinsLabel,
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
        _panelStyle.BorderColor = hasStance ? StanceBorderColor : PlainBorderColor;

        if (stats.StanceName is { } stanceName)
        {
            _stanceLabel.Text = Loc.GetString(
                "city-clash-hud-stance",
                ("stance", Loc.GetString(stanceName)));

            var hasMultiple = stats.StanceCount > 1;
            _pipsLabel.Visible = hasMultiple;
            if (hasMultiple)
                _pipsLabel.Text = BuildPips(stats.ActiveStanceIndex, stats.StanceCount);

            var showHint = hasMultiple && !string.IsNullOrWhiteSpace(keyHint);
            _keyHintLabel.Visible = showHint;
            if (showHint)
                _keyHintLabel.Text = Loc.GetString("city-clash-hud-key-hint", ("key", keyHint!));
        }

        _baseLabel.Text = Loc.GetString("city-clash-hud-base", ("value", stats.BasePower));
        _coinLabel.Text = Loc.GetString("city-clash-hud-coin", ("value", stats.CoinPower));
        _maxCoinsLabel.Text = Loc.GetString("city-clash-hud-max-coins", ("value", stats.CoinCount));
    }

    private static string BuildPips(int activeIndex, int count)
    {
        var sb = new StringBuilder(count * 2);
        for (var i = 0; i < count; i++)
        {
            if (i > 0)
                sb.Append(' ');
            sb.Append(i == activeIndex ? '●' : '○');
        }

        return sb.ToString();
    }

    private static Label CreateLabel(Color color)
    {
        return new Label
        {
            FontColorOverride = color,
            MouseFilter = MouseFilterMode.Ignore,
        };
    }

    private static Label CreateSeparator()
    {
        var label = CreateLabel(SeparatorColor);
        label.Text = "|";
        return label;
    }
}
