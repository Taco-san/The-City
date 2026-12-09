using System.Globalization;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared._City.Combat.Clash;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Compact HUD panel mounted above the hands hotbar during an active clash involving the local player.
/// Displays your side's rolling (left, green/blue) vs the enemy's rolling (right, red), including
/// live animated coins, running power/damage totals, round/phase status, and active modifiers.
/// </summary>
public sealed partial class ClashRollHudControl : PanelContainer
{
    private static readonly Color CardBackground = Color.FromHex("#11121a").WithAlpha(0.88f);
    private static readonly Color RollingColor = Color.White;
    private static readonly Color WinColor = Color.FromHex("#ffd34d");
    private static readonly Color LoseColor = Color.FromHex("#d9534f");
    private static readonly Color TieColor = Color.FromHex("#7fc8ff");
    private static readonly Color MutedColor = Color.FromHex("#a4a8bc");

    private readonly SidePanel _leftSide;
    private readonly SidePanel _rightSide;
    private readonly Label _phaseLabel;
    private readonly Label _vsLabel;

    public ClashRollHudControl()
    {
        HorizontalAlignment = HAlignment.Center;
        Margin = new Thickness(0, 0, 0, 4);
        MouseFilter = MouseFilterMode.Ignore;
        Visible = false;

        var cache = IoCManager.Resolve<IResourceCache>();
        var powerFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 16);
        var headerFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
        var smallFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 10);
        var frameTexture = cache.GetTexture("/Textures/_City/Interface/Clash/clash_hud_frame.png");

        var panelStyle = new StyleBoxTexture
        {
            Texture = frameTexture,
            ContentMarginLeftOverride = 10,
            ContentMarginRightOverride = 10,
            ContentMarginTopOverride = 7,
            ContentMarginBottomOverride = 7,
        };
        panelStyle.SetPatchMargin(StyleBox.Margin.All, 12);
        PanelOverride = panelStyle;

        _leftSide = new SidePanel(powerFont, headerFont, smallFont);
        _rightSide = new SidePanel(powerFont, headerFont, smallFont);

        _phaseLabel = new Label
        {
            FontOverride = headerFont,
            FontColorOverride = MutedColor,
            HorizontalAlignment = HAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };

        _vsLabel = new Label
        {
            FontOverride = powerFont,
            FontColorOverride = MutedColor,
            Text = Loc.GetString("city-clash-hud-vs"),
            HorizontalAlignment = HAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };

        var centerCol = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 2,
            MinWidth = 68,
            MouseFilter = MouseFilterMode.Ignore,
            Children =
            {
                _phaseLabel,
                _vsLabel,
            },
        };

        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 8,
            MouseFilter = MouseFilterMode.Ignore,
            Children =
            {
                _leftSide,
                centerCol,
                _rightSide,
            },
        };

        AddChild(row);
    }

    public void UpdateClash(
        IEntityManager entities,
        in ClashVisualHelper.LocalClashContext context,
        TimeSpan curTime)
    {
        var friendlyRoll = context.FriendlyRoll;
        var enemyRoll = context.EnemyRoll;

        UpdateCenterPhase(friendlyRoll, curTime);

        var friendlyName = context.ViewerIsPrimary
            ? Loc.GetString("city-clash-hud-you")
            : GetDisplayName(entities, context.FriendlyPrimary, Loc.GetString("city-clash-hud-ally"));

        var friendlyAssistTag = context.ViewerIsPrimary
            ? null
            : Loc.GetString("city-clash-hud-you-assist");

        var friendlyBorderColor = context.ViewerIsPrimary
            ? ClashVisualHelper.SelfColor
            : ClashVisualHelper.AllyColor;

        var friendlyAssisterCount = friendlyRoll.Assisters.Count;
        var friendlyAssisterBadge = friendlyAssisterCount > 0
            ? Loc.GetString("city-clash-hud-allies-count", ("count", friendlyAssisterCount))
            : null;

        _leftSide.Update(
            friendlyName,
            friendlyBorderColor,
            friendlyAssistTag,
            ClashVisualHelper.SelfColor,
            friendlyAssisterBadge,
            ClashVisualHelper.AllyColor,
            friendlyRoll,
            curTime);

        var enemyName = GetDisplayName(entities, context.EnemyPrimary, Loc.GetString("city-clash-hud-enemy"));
        var enemyAssisterCount = enemyRoll?.Assisters.Count ?? 0;
        var enemyAssisterBadge = enemyAssisterCount > 0
            ? Loc.GetString("city-clash-hud-enemies-count", ("count", enemyAssisterCount))
            : null;

        _rightSide.Update(
            enemyName,
            ClashVisualHelper.EnemyColor,
            selfTag: null,
            ClashVisualHelper.SelfColor,
            enemyAssisterBadge,
            ClashVisualHelper.EnemyColor,
            enemyRoll,
            curTime);
    }

    private void UpdateCenterPhase(ClashRollComponent roll, TimeSpan curTime)
    {
        if (roll.DamageRollCount > 0 && curTime >= SharedClashSystem.GetDamagePhaseStart(roll))
        {
            var damageStart = SharedClashSystem.GetDamagePhaseStart(roll);
            var finished = curTime >= damageStart + SharedClashSystem.DamageCoinRollDuration * roll.DamageRollCount;
            if (roll.DamageCoins.Count == 0)
            {
                _phaseLabel.Text = Loc.GetString("limbus-clash-overlay-defeat");
                _phaseLabel.FontColorOverride = LoseColor;
            }
            else if (finished)
            {
                _phaseLabel.Text = Loc.GetString("limbus-clash-overlay-victory");
                _phaseLabel.FontColorOverride = WinColor;
            }
            else
            {
                _phaseLabel.Text = Loc.GetString("city-clash-overlay-damage");
                _phaseLabel.FontColorOverride = WinColor;
            }
            return;
        }

        var round = SharedClashSystem.GetCurrentRound(roll, curTime, out var roundStart, out var coinDuration);
        if (round < 0)
        {
            _phaseLabel.Text = Loc.GetString("limbus-clash-start");
            _phaseLabel.FontColorOverride = MutedColor;
            return;
        }

        var decideTime = roundStart + coinDuration * Math.Max(0, roll.Rounds[round].RoundMaxCoins);
        var decided = curTime >= decideTime;
        var isLast = round == roll.Rounds.Count - 1;

        if (decided && isLast)
        {
            (_phaseLabel.Text, _phaseLabel.FontColorOverride) = roll.FinalOutcome switch
            {
                ClashOutcome.Win => (Loc.GetString("limbus-clash-overlay-victory"), WinColor),
                ClashOutcome.Lose => (Loc.GetString("limbus-clash-overlay-defeat"), LoseColor),
                _ => (Loc.GetString("limbus-clash-overlay-draw"), TieColor),
            };
        }
        else
        {
            _phaseLabel.Text = Loc.GetString("limbus-clash-overlay-round", ("round", round + 1));
            _phaseLabel.FontColorOverride = MutedColor;
        }
    }

    private static string GetDisplayName(IEntityManager entities, EntityUid uid, string fallback)
    {
        if (!uid.IsValid() || !entities.TryGetComponent<MetaDataComponent>(uid, out var meta) ||
            string.IsNullOrWhiteSpace(meta.EntityName))
        {
            return fallback;
        }

        const int maxLen = 18;
        return meta.EntityName.Length > maxLen
            ? $"{meta.EntityName.Substring(0, maxLen - 1)}…"
            : meta.EntityName;
    }

    private sealed class SidePanel : PanelContainer
    {
        private readonly StyleBoxFlat _borderStyle;
        private readonly Label _nameLabel;
        private readonly Label _selfTagLabel;
        private readonly Label _assisterBadgeLabel;
        private readonly Label _powerLabel;
        private readonly Label _hintLabel;
        private readonly ClashCoinRowControl _coinRow;
        private readonly BoxContainer _modifierRow;
        private readonly Label _gritLabel;
        private readonly Label _penaltyLabel;

        public SidePanel(Font powerFont, Font headerFont, Font smallFont)
        {
            MinWidth = 148;
            MouseFilter = MouseFilterMode.Ignore;

            _borderStyle = new StyleBoxFlat
            {
                BackgroundColor = CardBackground,
                BorderColor = ClashVisualHelper.NeutralColor,
                BorderThickness = new Thickness(1.5f),
                ContentMarginLeftOverride = 8,
                ContentMarginRightOverride = 8,
                ContentMarginTopOverride = 2,
                ContentMarginBottomOverride = 2,
            };
            PanelOverride = _borderStyle;

            _nameLabel = CreateLabel(headerFont, ClashVisualHelper.NeutralColor);
            _selfTagLabel = CreateLabel(smallFont, ClashVisualHelper.SelfColor);
            _assisterBadgeLabel = CreateLabel(smallFont, ClashVisualHelper.NeutralColor);

            var headerRow = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                HorizontalAlignment = HAlignment.Center,
                SeparationOverride = 5,
                MouseFilter = MouseFilterMode.Ignore,
                Children =
                {
                    _nameLabel,
                    _selfTagLabel,
                    _assisterBadgeLabel,
                },
            };

            _powerLabel = CreateLabel(powerFont, RollingColor);
            _hintLabel = CreateLabel(smallFont, ClashCoinDrawer.HeadsColor.WithAlpha(0.85f));

            var powerRow = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Center,
                SeparationOverride = 4,
                MouseFilter = MouseFilterMode.Ignore,
                Children =
                {
                    _powerLabel,
                    _hintLabel,
                },
            };

            _coinRow = new ClashCoinRowControl();

            var rollRow = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Center,
                SeparationOverride = 6,
                MouseFilter = MouseFilterMode.Ignore,
                Children =
                {
                    powerRow,
                    _coinRow,
                },
            };

            _gritLabel = CreateLabel(smallFont, WinColor);
            _penaltyLabel = CreateLabel(smallFont, LoseColor);
            _modifierRow = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                HorizontalAlignment = HAlignment.Center,
                SeparationOverride = 6,
                MouseFilter = MouseFilterMode.Ignore,
                Visible = false,
                Children =
                {
                    _gritLabel,
                    _penaltyLabel,
                },
            };

            var root = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                HorizontalAlignment = HAlignment.Center,
                SeparationOverride = 1,
                MouseFilter = MouseFilterMode.Ignore,
                Children =
                {
                    headerRow,
                    rollRow,
                    _modifierRow,
                },
            };

            AddChild(root);
        }

        public void Update(
            string title,
            Color sideColor,
            string? selfTag,
            Color selfTagColor,
            string? assisterBadge,
            Color assisterBadgeColor,
            ClashRollComponent? roll,
            TimeSpan curTime)
        {
            _borderStyle.BorderColor = sideColor;
            _nameLabel.Text = title;
            _nameLabel.FontColorOverride = sideColor;

            _selfTagLabel.Visible = !string.IsNullOrEmpty(selfTag);
            if (_selfTagLabel.Visible)
            {
                _selfTagLabel.Text = selfTag;
                _selfTagLabel.FontColorOverride = selfTagColor;
            }

            _assisterBadgeLabel.Visible = !string.IsNullOrEmpty(assisterBadge);
            if (_assisterBadgeLabel.Visible)
            {
                _assisterBadgeLabel.Text = assisterBadge;
                _assisterBadgeLabel.FontColorOverride = assisterBadgeColor;
            }

            if (roll == null)
            {
                _powerLabel.Text = "-";
                _powerLabel.FontColorOverride = MutedColor;
                _hintLabel.Visible = false;
                _modifierRow.Visible = false;
                _coinRow.Clear();
                return;
            }

            _coinRow.SetRoll(roll);

            if (roll.DamageRollCount > 0 && curTime >= SharedClashSystem.GetDamagePhaseStart(roll))
            {
                var damageStart = SharedClashSystem.GetDamagePhaseStart(roll);
                if (roll.DamageCoins.Count == 0)
                {
                    _powerLabel.Text = Loc.GetString("limbus-clash-overlay-defeat");
                    _powerLabel.FontColorOverride = LoseColor;
                    _hintLabel.Visible = false;
                }
                else
                {
                    var finished = curTime >= damageStart + SharedClashSystem.DamageCoinRollDuration * roll.DamageRollCount;
                    var dmgText = SharedClashSystem.GetRunningDamage(roll, damageStart, curTime)
                        .ToString("0.#", CultureInfo.InvariantCulture);
                    _powerLabel.Text = finished ? $"{dmgText}!" : dmgText;
                    _powerLabel.FontColorOverride = finished ? WinColor : RollingColor;
                    _hintLabel.Visible = true;
                    _hintLabel.Text = $"+{roll.DamagePerCoinAmount.ToString("0.#", CultureInfo.InvariantCulture)}";
                }

                _modifierRow.Visible = false;
                return;
            }

            var round = SharedClashSystem.GetCurrentRound(roll, curTime, out var roundStart, out var coinDuration);
            if (round < 0)
            {
                _powerLabel.Text = roll.BasePower.ToString();
                _powerLabel.FontColorOverride = RollingColor;
                _hintLabel.Visible = true;
                _hintLabel.Text = $"+{roll.CoinPower}";
            }
            else
            {
                var data = roll.Rounds[round];
                var decideTime = roundStart + coinDuration * Math.Max(0, data.RoundMaxCoins);
                var decided = curTime >= decideTime;
                var power = SharedClashSystem.GetRunningPower(data, roundStart, coinDuration, curTime);

                if (decided)
                {
                    (_powerLabel.FontColorOverride, _powerLabel.Text) = data.Outcome switch
                    {
                        ClashOutcome.Win => (WinColor, $"{power}!"),
                        ClashOutcome.Lose => (LoseColor, power.ToString()),
                        _ => (TieColor, $"{power}="),
                    };
                }
                else
                {
                    _powerLabel.FontColorOverride = RollingColor;
                    _powerLabel.Text = power.ToString();
                }

                var coinPower = data.RoundCoinPower > 0 ? data.RoundCoinPower : roll.CoinPower;
                _hintLabel.Visible = true;
                _hintLabel.Text = $"+{coinPower}";
            }

            var hasGrit = roll.OutnumberedGritBonus > 0;
            var hasPenalty = roll.EnemyPowerPenalty > 0;
            _gritLabel.Visible = hasGrit;
            if (hasGrit)
                _gritLabel.Text = Loc.GetString("city-clash-overlay-grit", ("value", roll.OutnumberedGritBonus));

            _penaltyLabel.Visible = hasPenalty;
            if (hasPenalty)
                _penaltyLabel.Text = Loc.GetString("city-clash-overlay-penalty", ("value", roll.EnemyPowerPenalty));

            _modifierRow.Visible = hasGrit || hasPenalty;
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
    }

    private sealed partial class ClashCoinRowControl : Control
    {
        [Dependency] private IGameTiming _timing = default!;

        private const float CoinScale = 0.85f;
        private const float RowHeight = 22f;

        private readonly ClashCoinDrawer _drawer = new();
        private ClashRollComponent? _roll;
        private int _lastSlots = -1;

        public ClashCoinRowControl()
        {
            IoCManager.InjectDependencies(this);
            MouseFilter = MouseFilterMode.Ignore;
            HorizontalAlignment = HAlignment.Center;
            VerticalAlignment = VAlignment.Center;
            MinSize = new Vector2(68, RowHeight);
        }

        public void SetRoll(ClashRollComponent roll)
        {
            _roll = roll;
            if (roll.StartCoins != _lastSlots)
            {
                _lastSlots = roll.StartCoins;
                var width = Math.Max(68f, roll.StartCoins * (ClashCoinDrawer.BaseCoinSpacing * CoinScale + 2f) + 6f);
                MinSize = new Vector2(width, RowHeight);
            }
        }

        public void Clear()
        {
            _roll = null;
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);

            if (_roll == null || _roll.StartCoins <= 0)
                return;

            var curTime = _timing.CurTime;
            var center = new Vector2(PixelWidth / 2f, PixelHeight * 0.56f);
            var scale = UIScale * CoinScale;

            if (_roll.DamageRollCount > 0)
            {
                var damageStart = SharedClashSystem.GetDamagePhaseStart(_roll);
                if (curTime >= damageStart)
                {
                    _drawer.DrawDamageCoins(handle, center, _roll, damageStart, curTime, scale);
                    return;
                }
            }

            var round = SharedClashSystem.GetCurrentRound(_roll, curTime, out var roundStart, out var coinDuration);
            if (round < 0)
                return;

            var decideTime = roundStart + coinDuration * Math.Max(0, _roll.Rounds[round].RoundMaxCoins);
            var decided = curTime >= decideTime;
            _drawer.DrawClashCoins(handle, center, _roll, round, roundStart, coinDuration, decideTime, decided, curTime, scale);
        }
    }
}
