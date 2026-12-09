using System.Numerics;
using Content.Shared._City.Combat.Clash;
using Robust.Client.Graphics;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Shared coin-strip renderer used by both the world-space <see cref="ClashRollOverlay"/>
/// and the hotbar-mounted <see cref="ClashRollHudControl"/> so coin spin, pop, and shatter
/// timing stay identical.
/// </summary>
public sealed class ClashCoinDrawer
{
    public const float BaseCoinRadius = 8f;
    public const float BaseCoinSpacing = 20f;
    private const float CoinFlipsPerRoll = 2.5f;
    private const float BobHeight = 12f;
    private const double LandPopTime = 0.18;
    private const double ShatterTime = 0.35;
    private const int CircleSegments = 20;

    public static readonly Color HeadsColor = Color.FromHex("#f2c14e");
    public static readonly Color HeadsEdge = Color.FromHex("#8a6411");
    public static readonly Color TailsColor = Color.FromHex("#5a5a66");
    public static readonly Color TailsEdge = Color.FromHex("#2a2a30");
    public static readonly Color BrokenColor = Color.FromHex("#3a1f1f").WithAlpha(0.6f);
    public static readonly Color BrokenEdge = Color.FromHex("#a33a3a").WithAlpha(0.7f);
    public static readonly Color ShatterColor = Color.FromHex("#ff4a4a");

    private readonly Vector2[] _fan = new Vector2[CircleSegments + 2];
    private readonly Vector2[] _ring = new Vector2[CircleSegments + 1];

    public void DrawClashCoins(
        DrawingHandleScreen handle,
        Vector2 center,
        ClashRollComponent roll,
        int round,
        TimeSpan roundStart,
        TimeSpan coinDuration,
        TimeSpan decideTime,
        bool decided,
        TimeSpan curTime,
        float scale = 1f)
    {
        var slots = roll.StartCoins;
        if (slots <= 0 || round < 0 || round >= roll.Rounds.Count)
            return;

        var data = roll.Rounds[round];
        var remaining = data.Coins.Count;
        var spacing = BaseCoinSpacing * scale;
        var radius = BaseCoinRadius * scale;
        var startX = center.X - (slots - 1) * spacing / 2f;

        // On a lost round, the last remaining coin is the one that breaks.
        var breaking = decided && data.Outcome == ClashOutcome.Lose ? remaining - 1 : -1;

        for (var i = 0; i < slots; i++)
        {
            var pos = new Vector2(startX + i * spacing, center.Y);

            // Coins lost in earlier rounds.
            if (i >= remaining)
            {
                DrawBrokenSlot(handle, pos, radius);
                continue;
            }

            if (i == breaking)
            {
                var since = (curTime - decideTime).TotalSeconds;
                if (since < ShatterTime)
                {
                    var k = (float) (since / ShatterTime);
                    var color = Color.InterpolateBetween(ShatterColor, ShatterColor.WithAlpha(0f), k);
                    DrawCoin(handle, pos, radius * (1f + 0.8f * k), 1f, color, color);
                    DrawCrack(handle, pos, radius * (1f + 0.4f * k), ShatterColor.WithAlpha(1f - k));
                }
                else
                {
                    DrawBrokenSlot(handle, pos, radius);
                }

                continue;
            }

            var coinStart = roundStart + coinDuration * i;
            var land = coinStart + coinDuration;
            DrawAnimatedCoin(handle, pos, radius, scale, coinStart, land, data.Coins[i], curTime);
        }
    }

    public void DrawDamageCoins(
        DrawingHandleScreen handle,
        Vector2 center,
        ClashRollComponent roll,
        TimeSpan damageStart,
        TimeSpan curTime,
        float scale = 1f)
    {
        var slots = roll.StartCoins;
        if (slots <= 0)
            return;

        var remaining = roll.DamageCoins.Count;
        var spacing = BaseCoinSpacing * scale;
        var radius = BaseCoinRadius * scale;
        var startX = center.X - (slots - 1) * spacing / 2f;

        for (var i = 0; i < slots; i++)
        {
            var pos = new Vector2(startX + i * spacing, center.Y);
            if (i >= remaining)
            {
                DrawBrokenSlot(handle, pos, radius);
                continue;
            }

            var coinStart = damageStart + SharedClashSystem.DamageCoinRollDuration * i;
            var land = coinStart + SharedClashSystem.DamageCoinRollDuration;
            DrawAnimatedCoin(handle, pos, radius, scale, coinStart, land, roll.DamageCoins[i], curTime);
        }
    }

    private void DrawAnimatedCoin(
        DrawingHandleScreen handle,
        Vector2 pos,
        float radius,
        float scale,
        TimeSpan coinStart,
        TimeSpan land,
        bool heads,
        TimeSpan curTime)
    {
        if (curTime < coinStart)
        {
            DrawCoin(handle, pos, radius * 0.85f, 1f, HeadsColor.WithAlpha(0.5f), HeadsEdge.WithAlpha(0.7f));
            return;
        }

        if (curTime >= land)
        {
            var since = (curTime - land).TotalSeconds;
            var pop = since < LandPopTime ? 1f + 0.5f * (float) (1 - since / LandPopTime) : 1f;
            DrawCoin(handle, pos, radius * pop, 1f, heads ? HeadsColor : TailsColor, heads ? HeadsEdge : TailsEdge);
            return;
        }

        var airTime = (land - coinStart).TotalSeconds;
        var flight = airTime > 0 ? Math.Clamp((curTime - coinStart).TotalSeconds / airTime, 0, 1) : 1;
        var phase = MathF.Cos((float) flight * MathF.Tau * CoinFlipsPerRoll);
        var width = MathF.Max(0.12f, MathF.Abs(phase));
        var face = phase >= 0 ? HeadsColor : TailsColor;
        var edge = phase >= 0 ? HeadsEdge : TailsEdge;
        var bob = (float) Math.Sin(flight * Math.PI) * (BobHeight * scale);

        DrawCoin(handle, pos - new Vector2(0, bob), radius, width, face, edge);
    }

    private void DrawBrokenSlot(DrawingHandleScreen handle, Vector2 pos, float radius)
    {
        DrawCoin(handle, pos, radius * 0.8f, 1f, BrokenColor, BrokenEdge);
        DrawCrack(handle, pos, radius * 0.6f, BrokenEdge);
    }

    private static void DrawCrack(DrawingHandleScreen handle, Vector2 pos, float size, Color color)
    {
        handle.DrawLine(pos + new Vector2(-size, -size), pos + new Vector2(size, size), color);
        handle.DrawLine(pos + new Vector2(-size, size), pos + new Vector2(size, -size), color);
    }

    public void DrawStaticCoin(
        DrawingHandleScreen handle,
        Vector2 center,
        float radius,
        Color fill,
        Color edge)
    {
        DrawCoin(handle, center, radius, 1f, fill, edge);
    }

    private void DrawCoin(
        DrawingHandleScreen handle,
        Vector2 center,
        float radius,
        float widthScale,
        Color fill,
        Color edge)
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
