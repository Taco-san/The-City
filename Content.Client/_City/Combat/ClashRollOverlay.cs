using System.Globalization;
using System.Numerics;
using Content.Client.Resources;
using Content.Shared._City.Combat;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._City.Combat;

/// <summary>
/// Draws the clash above each fighter with a <see cref="ClashRollComponent"/>, round by round:
/// remaining coins spin and land on heads (gold) or tails (grey), a running power number counts up,
/// and when a round is decided the loser's last coin shatters. Broken coins stay as dark empty slots.
/// </summary>
public sealed partial class ClashRollOverlay : Overlay
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    private readonly SharedTransformSystem _transform;
    private readonly Font _powerFont;
    private readonly Font _smallFont;

    private const float CoinRadius = 8f;
    private const float CoinSpacing = 20f;
    private const float HeadOffset = 48f;
    private const float CoinFlipsPerRoll = 2.5f;
    private const double LandPopTime = 0.18;
    private const double NumberPopTime = 0.25;
    private const double ShatterTime = 0.35;
    private const int CircleSegments = 20;

    private static readonly Color HeadsColor = Color.FromHex("#f2c14e");
    private static readonly Color HeadsEdge = Color.FromHex("#8a6411");
    private static readonly Color TailsColor = Color.FromHex("#5a5a66");
    private static readonly Color TailsEdge = Color.FromHex("#2a2a30");
    private static readonly Color BrokenColor = Color.FromHex("#3a1f1f").WithAlpha(0.6f);
    private static readonly Color BrokenEdge = Color.FromHex("#a33a3a").WithAlpha(0.7f);
    private static readonly Color ShatterColor = Color.FromHex("#ff4a4a");
    private static readonly Color RollingColor = Color.White;
    private static readonly Color WinColor = Color.FromHex("#ffd34d");
    private static readonly Color LoseColor = Color.FromHex("#d9534f");
    private static readonly Color TieColor = Color.FromHex("#7fc8ff");
    private static readonly Color LabelColor = Color.White.WithAlpha(0.75f);

    private readonly Vector2[] _fan = new Vector2[CircleSegments + 2];
    private readonly Vector2[] _ring = new Vector2[CircleSegments + 1];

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
        var query = _entManager.EntityQueryEnumerator<ClashRollComponent, TransformComponent>();

        while (query.MoveNext(out _, out var roll, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var screenPos = args.ViewportControl.WorldToScreen(_transform.GetWorldPosition(xform));
            var anchor = screenPos - new Vector2(0, HeadOffset);

            if (roll.DamageRollCount > 0)
            {
                var damageStart = SharedClashSystem.GetDamagePhaseStart(roll);
                if (curTime >= damageStart)
                {
                    DrawDamagePhase(handle, anchor, roll, damageStart, curTime);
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

            DrawPower(handle, anchor, roll, round, timing, decided, curTime);
            DrawCoins(handle, anchor + new Vector2(0, 16), roll, round, timing, decided, curTime);
        }

        var assistQuery = _entManager.EntityQueryEnumerator<ClashAssistComponent, TransformComponent>();
        while (assistQuery.MoveNext(out _, out var assist, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var screenPos = args.ViewportControl.WorldToScreen(_transform.GetWorldPosition(xform));
            var anchor = screenPos - new Vector2(0, HeadOffset);
            DrawAssistBadge(handle, anchor, assist);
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

    private void DrawAssistBadge(DrawingHandleScreen handle, Vector2 anchor, ClashAssistComponent assist)
    {
        var summary = SharedClashStanceSystem.FormatAssistSummary(
            assist.BasePower,
            assist.CoinPower,
            assist.CoinCount,
            assist.EnemyPowerPenalty);

        var label = !string.IsNullOrEmpty(summary)
            ? Loc.GetString("city-clash-overlay-assist-stats", ("stats", summary))
            : Loc.GetString("city-clash-overlay-assist");

        var color = assist.IsFlanking && assist.EnemyPowerPenalty > 0
            ? WinColor
            : HeadsColor;

        var dims = handle.GetDimensions(_smallFont, label, 1f);
        handle.DrawString(_smallFont, anchor - new Vector2(dims.X / 2, dims.Y), label, 1f, color);
    }

    private void DrawPower(DrawingHandleScreen handle, Vector2 anchor, ClashRollComponent roll, int round, RoundTiming timing, bool decided, TimeSpan curTime)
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
        handle.DrawString(_smallFont, anchor + new Vector2(dims.X / 2 + 4, -dims.Y + 2), $"+{coinPower}", 1f, HeadsColor.WithAlpha(0.8f));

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
        handle.DrawString(_smallFont, anchor - new Vector2(captionDims.X / 2, dims.Y + captionDims.Y), caption, 1f, LabelColor);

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

    private void DrawCoins(DrawingHandleScreen handle, Vector2 center, ClashRollComponent roll, int round, RoundTiming timing, bool decided, TimeSpan curTime)
    {
        var slots = roll.StartCoins;
        if (slots == 0)
            return;

        var data = roll.Rounds[round];
        var remaining = data.Coins.Count;
        var startX = center.X - (slots - 1) * CoinSpacing / 2;

        // On a lost round, the last remaining coin is the one that breaks.
        var breaking = decided && data.Outcome == ClashOutcome.Lose ? remaining - 1 : -1;

        for (var i = 0; i < slots; i++)
        {
            var pos = new Vector2(startX + i * CoinSpacing, center.Y);

            // Coins lost in earlier rounds.
            if (i >= remaining)
            {
                DrawBrokenSlot(handle, pos);
                continue;
            }

            if (i == breaking)
            {
                var since = (curTime - timing.DecideTime).TotalSeconds;
                if (since < ShatterTime)
                {
                    // Flash red and expand, then fade into a broken slot.
                    var k = (float) (since / ShatterTime);
                    var color = Color.InterpolateBetween(ShatterColor, ShatterColor.WithAlpha(0f), k);
                    DrawCoin(handle, pos, CoinRadius * (1f + 0.8f * k), 1f, color, color);
                    DrawCrack(handle, pos, CoinRadius * (1f + 0.4f * k), ShatterColor.WithAlpha(1f - k));
                }
                else
                {
                    DrawBrokenSlot(handle, pos);
                }

                continue;
            }

            var coinStart = timing.Start + timing.CoinDuration * i;
            var land = coinStart + timing.CoinDuration;
            DrawAnimatedCoin(handle, pos, coinStart, land, data.Coins[i], curTime);
        }
    }

    private void DrawDamagePhase(DrawingHandleScreen handle, Vector2 anchor, ClashRollComponent roll, TimeSpan damageStart, TimeSpan curTime)
    {
        if (roll.DamageCoins.Count == 0)
        {
            var defeat = Loc.GetString("limbus-clash-overlay-defeat");
            var defeatDims = handle.GetDimensions(_smallFont, defeat, 1f);
            handle.DrawString(_smallFont, anchor - new Vector2(defeatDims.X / 2, defeatDims.Y), defeat, 1f, LoseColor);
            DrawDamageCoins(handle, anchor + new Vector2(0, 16), roll, damageStart, curTime);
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
            HeadsColor.WithAlpha(0.8f));

        var caption = finished
            ? Loc.GetString("limbus-clash-overlay-victory")
            : Loc.GetString("city-clash-overlay-damage");
        var captionDims = handle.GetDimensions(_smallFont, caption, 1f);
        handle.DrawString(_smallFont, anchor - new Vector2(captionDims.X / 2, dims.Y + captionDims.Y), caption, 1f, LabelColor);

        DrawDamageCoins(handle, anchor + new Vector2(0, 16), roll, damageStart, curTime);
    }

    private void DrawDamageCoins(DrawingHandleScreen handle, Vector2 center, ClashRollComponent roll, TimeSpan damageStart, TimeSpan curTime)
    {
        var slots = roll.StartCoins;
        if (slots == 0)
            return;

        var remaining = roll.DamageCoins.Count;
        var startX = center.X - (slots - 1) * CoinSpacing / 2;

        for (var i = 0; i < slots; i++)
        {
            var pos = new Vector2(startX + i * CoinSpacing, center.Y);
            if (i >= remaining)
            {
                DrawBrokenSlot(handle, pos);
                continue;
            }

            var coinStart = damageStart + SharedClashSystem.DamageCoinRollDuration * i;
            var land = coinStart + SharedClashSystem.DamageCoinRollDuration;
            DrawAnimatedCoin(handle, pos, coinStart, land, roll.DamageCoins[i], curTime);
        }
    }

    private void DrawAnimatedCoin(DrawingHandleScreen handle, Vector2 pos, TimeSpan coinStart, TimeSpan land, bool heads, TimeSpan curTime)
    {
        if (curTime < coinStart)
        {
            // Before this coin's turn: coin waits at rest.
            DrawCoin(handle, pos, CoinRadius * 0.85f, 1f, HeadsColor.WithAlpha(0.5f), HeadsEdge.WithAlpha(0.7f));
            return;
        }

        if (curTime >= land)
        {
            var since = (curTime - land).TotalSeconds;
            var pop = since < LandPopTime ? 1f + 0.5f * (float) (1 - since / LandPopTime) : 1f;
            DrawCoin(handle, pos, CoinRadius * pop, 1f, heads ? HeadsColor : TailsColor, heads ? HeadsEdge : TailsEdge);
            return;
        }

        // In the air: spin (squash horizontally) and bob; spin rate scales with round speed.
        var airTime = (land - coinStart).TotalSeconds;
        var flight = airTime > 0 ? Math.Clamp((curTime - coinStart).TotalSeconds / airTime, 0, 1) : 1;
        var phase = MathF.Cos((float) flight * MathF.Tau * CoinFlipsPerRoll);
        var width = MathF.Max(0.12f, MathF.Abs(phase));
        var face = phase >= 0 ? HeadsColor : TailsColor;
        var edge = phase >= 0 ? HeadsEdge : TailsEdge;
        var bob = (float) Math.Sin(flight * Math.PI) * 12f;

        DrawCoin(handle, pos - new Vector2(0, bob), CoinRadius, width, face, edge);
    }

    private static string FormatDamage(float value)
    {
        return value.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private void DrawBrokenSlot(DrawingHandleScreen handle, Vector2 pos)
    {
        DrawCoin(handle, pos, CoinRadius * 0.8f, 1f, BrokenColor, BrokenEdge);
        DrawCrack(handle, pos, CoinRadius * 0.6f, BrokenEdge);
    }

    private static void DrawCrack(DrawingHandleScreen handle, Vector2 pos, float size, Color color)
    {
        handle.DrawLine(pos + new Vector2(-size, -size), pos + new Vector2(size, size), color);
        handle.DrawLine(pos + new Vector2(-size, size), pos + new Vector2(size, -size), color);
    }

    private void DrawCoin(DrawingHandleScreen handle, Vector2 center, float radius, float widthScale, Color fill, Color edge)
    {
        _fan[0] = center;
        for (var i = 0; i <= CircleSegments; i++)
        {
            var angle = i * MathF.Tau / CircleSegments;
            var point = center + new Vector2(MathF.Cos(angle) * radius * widthScale, MathF.Sin(angle) * radius);
            _fan[i + 1] = point;
            _ring[i] = point;
        }

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, _fan, fill);
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, _ring, edge);
    }
}
