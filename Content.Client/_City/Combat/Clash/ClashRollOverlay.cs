using System.Globalization;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Factions;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Draws the clash above each non-local-clash fighter with a <see cref="ClashRollComponent"/>, round by round:
/// remaining coins spin and land on heads (gold) or tails (grey), a running power number counts up,
/// and when a round is decided the loser's last coin shatters. The local player's active clash is shown
/// above the hands bar instead of overhead.
/// </summary>
public sealed partial class ClashRollOverlay : Overlay
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    private readonly SharedTransformSystem _transform;
    private readonly Font _powerFont;
    private readonly Font _smallFont;
    private readonly ClashCoinDrawer _coins = new();

    private const float HeadOffset = 48f;
    private const double NumberPopTime = 0.25;

    private static readonly Color RollingColor = Color.White;
    private static readonly Color WinColor = Color.FromHex("#ffd34d");
    private static readonly Color LoseColor = Color.FromHex("#d9534f");
    private static readonly Color TieColor = Color.FromHex("#7fc8ff");
    private static readonly Color LabelColor = Color.White.WithAlpha(0.75f);

    private readonly record struct RoundTiming(TimeSpan Start, TimeSpan CoinDuration, TimeSpan DecideTime);

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public ClashRollOverlay()
    {
        IoCManager.InjectDependencies(this);
        _transform = _entManager.System<SharedTransformSystem>();

        var cache = IoCManager.Resolve<IResourceCache>();
        _powerFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 20);
        _smallFont = cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 11);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl == null)
            return;

        var handle = args.ScreenHandle;
        var curTime = _timing.CurTime;
        var viewer = _player.LocalSession?.AttachedEntity;
        ClashVisualHelper.LocalClashContext? localClash = ClashVisualHelper.TryGetLocalClash(_entManager, viewer, out var ctx)
            ? ctx
            : null;
        _entManager.TrySystem<SharedCityFactionSystem>(out var factions);

        var query = _entManager.EntityQueryEnumerator<ClashRollComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var roll, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            // The local player's own clash (you + your opponent) is shown in the HUD above the hands bar.
            if (localClash is { } local && (uid == local.FriendlyPrimary || uid == local.EnemyPrimary))
                continue;

            var screenPos = args.ViewportControl.WorldToScreen(_transform.GetWorldPosition(xform));
            var anchor = screenPos - new Vector2(0, HeadOffset);
            var relation = ClashVisualHelper.GetClashRelation(_entManager, factions, viewer, uid, localClash);
            var relationCaptionColor = relation == ClashRelation.Neutral
                ? LabelColor
                : ClashVisualHelper.GetRelationColor(relation);

            if (roll.DamageRollCount > 0)
            {
                var damageStart = SharedClashSystem.GetDamagePhaseStart(roll);
                if (curTime >= damageStart)
                {
                    DrawDamagePhase(handle, anchor, roll, damageStart, curTime, relationCaptionColor);
                    continue;
                }
            }

            var round = SharedClashSystem.GetCurrentRound(roll, curTime, out var roundStart, out var coinDuration);
            if (round < 0)
                continue;

            var timing = new RoundTiming(
                roundStart,
                coinDuration,
                roundStart + coinDuration * Math.Max(0, roll.Rounds[round].RoundMaxCoins));
            var decided = curTime >= timing.DecideTime;

            DrawPower(handle, anchor, roll, round, timing, decided, curTime, relationCaptionColor);
            _coins.DrawClashCoins(
                handle,
                anchor + new Vector2(0, 16),
                roll,
                round,
                timing.Start,
                timing.CoinDuration,
                timing.DecideTime,
                decided,
                curTime);
        }

        var assistQuery = _entManager.EntityQueryEnumerator<ClashAssistComponent, TransformComponent>();
        while (assistQuery.MoveNext(out var uid, out var assist, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var screenPos = args.ViewportControl.WorldToScreen(_transform.GetWorldPosition(xform));
            var anchor = screenPos - new Vector2(0, HeadOffset);
            var relation = ClashVisualHelper.GetClashRelation(_entManager, factions, viewer, uid, localClash);
            DrawAssistBadge(handle, anchor, assist, relation);
        }

        var gritQuery = _entManager.EntityQueryEnumerator<ClashGritComponent, TransformComponent>();
        while (gritQuery.MoveNext(out var uid, out var grit, out var xform))
        {
            if (xform.MapID != args.MapId ||
                grit.BonusBasePower <= 0 ||
                curTime >= grit.ExpiresAt ||
                _entManager.HasComponent<ClashRollComponent>(uid))
                continue;

            var screenPos = args.ViewportControl.WorldToScreen(_transform.GetWorldPosition(xform));
            var anchor = screenPos - new Vector2(0, HeadOffset);
            var label = Loc.GetString("city-clash-overlay-grit", ("value", grit.BonusBasePower));
            var dims = handle.GetDimensions(_smallFont, label, 1f);
            handle.DrawString(_smallFont, anchor - new Vector2(dims.X / 2, dims.Y), label, 1f, WinColor);
        }
    }

    private void DrawAssistBadge(DrawingHandleScreen handle, Vector2 anchor, ClashAssistComponent assist, ClashRelation relation)
    {
        var summary = SharedClashStanceSystem.FormatAssistSummary(
            assist.BasePower,
            assist.CoinPower,
            assist.CoinCount,
            assist.EnemyPowerPenalty);

        var label = !string.IsNullOrEmpty(summary)
            ? Loc.GetString("city-clash-overlay-assist-stats", ("stats", summary))
            : Loc.GetString("city-clash-overlay-assist");

        Color color;
        if (relation != ClashRelation.Neutral)
        {
            color = ClashVisualHelper.GetRelationColor(relation);
        }
        else
        {
            color = assist.IsFlanking && assist.EnemyPowerPenalty > 0
                ? WinColor
                : ClashCoinDrawer.HeadsColor;
        }

        var dims = handle.GetDimensions(_smallFont, label, 1f);
        handle.DrawString(_smallFont, anchor - new Vector2(dims.X / 2, dims.Y), label, 1f, color);
    }

    private void DrawPower(
        DrawingHandleScreen handle,
        Vector2 anchor,
        ClashRollComponent roll,
        int round,
        RoundTiming timing,
        bool decided,
        TimeSpan curTime,
        Color captionColor)
    {
        var data = roll.Rounds[round];
        var power = SharedClashSystem.GetRunningPower(data, timing.Start, timing.CoinDuration, curTime);
        var color = RollingColor;
        var label = power.ToString();
        var scale = 1f;

        if (decided)
        {
            (color, label) = data.Outcome switch
            {
                ClashOutcome.Win => (WinColor, $"{power}!"),
                ClashOutcome.Lose => (LoseColor, power.ToString()),
                _ => (TieColor, $"{power}="),
            };

            if (data.Outcome == ClashOutcome.Win)
                scale += 0.2f;
        }
        else
        {
            // Pop the number when the most recently landed coin was heads.
            for (var i = data.Coins.Count - 1; i >= 0; i--)
            {
                var land = timing.Start + timing.CoinDuration * (i + 1);
                if (curTime < land)
                    continue;

                var since = (curTime - land).TotalSeconds;
                if (data.Coins[i] && since < NumberPopTime)
                    scale += 0.45f * (float) (1 - since / NumberPopTime);
                break;
            }
        }

        var dims = handle.GetDimensions(_powerFont, label, scale);
        handle.DrawString(_powerFont, anchor - new Vector2(dims.X / 2, dims.Y), label, scale, color);

        // Per-coin power hint, e.g. "+3".
        var coinPower = data.RoundCoinPower > 0 ? data.RoundCoinPower : roll.CoinPower;
        handle.DrawString(_smallFont, anchor + new Vector2(dims.X / 2 + 4, -dims.Y + 2), $"+{coinPower}", 1f, ClashCoinDrawer.HeadsColor.WithAlpha(0.8f));

        // Round counter, or the final verdict once the last round is decided.
        var isLast = round == roll.Rounds.Count - 1;
        string caption;
        if (decided && isLast)
        {
            caption = roll.FinalOutcome switch
            {
                ClashOutcome.Win => Loc.GetString("limbus-clash-overlay-victory"),
                ClashOutcome.Lose => Loc.GetString("limbus-clash-overlay-defeat"),
                _ => Loc.GetString("limbus-clash-overlay-draw"),
            };
        }
        else
        {
            caption = Loc.GetString("limbus-clash-overlay-round", ("round", round + 1));
        }

        var captionDims = handle.GetDimensions(_smallFont, caption, 1f);
        handle.DrawString(_smallFont, anchor - new Vector2(captionDims.X / 2, dims.Y + captionDims.Y), caption, 1f, captionColor);

        var modY = dims.Y + captionDims.Y;
        if (roll.OutnumberedGritBonus > 0)
        {
            var gritText = Loc.GetString("city-clash-overlay-grit", ("value", roll.OutnumberedGritBonus));
            var gritDims = handle.GetDimensions(_smallFont, gritText, 1f);
            modY += gritDims.Y;
            handle.DrawString(_smallFont, anchor - new Vector2(gritDims.X / 2, modY), gritText, 1f, WinColor);
        }

        if (roll.EnemyPowerPenalty > 0)
        {
            var penaltyText = Loc.GetString("city-clash-overlay-penalty", ("value", roll.EnemyPowerPenalty));
            var penaltyDims = handle.GetDimensions(_smallFont, penaltyText, 1f);
            modY += penaltyDims.Y;
            handle.DrawString(_smallFont, anchor - new Vector2(penaltyDims.X / 2, modY), penaltyText, 1f, LoseColor);
        }
    }

    private void DrawDamagePhase(
        DrawingHandleScreen handle,
        Vector2 anchor,
        ClashRollComponent roll,
        TimeSpan damageStart,
        TimeSpan curTime,
        Color captionColor)
    {
        if (roll.DamageCoins.Count == 0)
        {
            var defeat = Loc.GetString("limbus-clash-overlay-defeat");
            var defeatDims = handle.GetDimensions(_smallFont, defeat, 1f);
            handle.DrawString(_smallFont, anchor - new Vector2(defeatDims.X / 2, defeatDims.Y), defeat, 1f, LoseColor);
            _coins.DrawDamageCoins(handle, anchor + new Vector2(0, 16), roll, damageStart, curTime);
            return;
        }

        var finished = curTime >= damageStart + SharedClashSystem.DamageCoinRollDuration * roll.DamageRollCount;
        var damage = SharedClashSystem.GetRunningDamage(roll, damageStart, curTime);
        var damageText = FormatDamage(damage);
        var color = RollingColor;
        var label = damageText;
        var scale = 1f;

        if (finished)
        {
            color = WinColor;
            label = $"{damageText}!";
            scale += 0.2f;
        }
        else
        {
            for (var i = roll.DamageCoins.Count - 1; i >= 0; i--)
            {
                var land = damageStart + SharedClashSystem.DamageCoinRollDuration * (i + 1);
                if (curTime < land)
                    continue;

                var since = (curTime - land).TotalSeconds;
                if (roll.DamageCoins[i] && since < NumberPopTime)
                    scale += 0.45f * (float) (1 - since / NumberPopTime);
                break;
            }
        }

        var dims = handle.GetDimensions(_powerFont, label, scale);
        handle.DrawString(_powerFont, anchor - new Vector2(dims.X / 2, dims.Y), label, scale, color);

        // Per-coin heads damage hint, e.g. "+6".
        handle.DrawString(
            _smallFont,
            anchor + new Vector2(dims.X / 2 + 4, -dims.Y + 2),
            $"+{FormatDamage(roll.DamagePerCoinAmount)}",
            1f,
            ClashCoinDrawer.HeadsColor.WithAlpha(0.8f));

        var caption = finished
            ? Loc.GetString("limbus-clash-overlay-victory")
            : Loc.GetString("city-clash-overlay-damage");
        var captionDims = handle.GetDimensions(_smallFont, caption, 1f);
        handle.DrawString(_smallFont, anchor - new Vector2(captionDims.X / 2, dims.Y + captionDims.Y), caption, 1f, captionColor);

        _coins.DrawDamageCoins(handle, anchor + new Vector2(0, 16), roll, damageStart, curTime);
    }

    private static string FormatDamage(float value)
    {
        return value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
