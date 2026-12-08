using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// Cancels vanilla melee hits for <see cref="ClashWeaponComponent"/> weapons on both client and server,
/// so the client does not mispredict an instant hit. The server turns the attempt into a wind-up or clash.
/// Also roots fighters while a <see cref="ClashRollComponent"/> clash is playing out.
/// </summary>
public abstract partial class SharedClashSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private static readonly EntProtoId FriendlyDuelActionProto = "CityActionFriendlyDuelToggle";

    /// <summary>
    /// Reach of the frontal clash/hit cone, in tiles.
    /// </summary>
    public const float ClashRange = 1.75f;

    /// <summary>
    /// Target separation between two primary clashing fighters, in tiles.
    /// </summary>
    public const float ClashTargetDistance = 1.5f;

    /// <summary>
    /// Full width of the frontal clash/hit cone.
    /// </summary>
    public static readonly Angle ClashArc = Angle.FromDegrees(90);

    // Multi-fighter clash constants.
    public const int MaxAssistersPerSide = 2;
    public static readonly Angle FlankAngleThreshold = Angle.FromDegrees(90);
    public const int OutnumberedGritPerAssister = 2;
    public const int OutnumberedWinSpGain = 15;
    public static readonly TimeSpan OutnumberedGritDuration = TimeSpan.FromSeconds(30);

    // Clash round pacing. A round is: coins roll sequentially left-to-right (slow at first, faster each round)
    // -> fixed result hold after the last coin lands.

    /// <summary>
    /// How long a single coin takes to roll on the first round (round 0).
    /// </summary>
    public static readonly TimeSpan InitialCoinRollDuration = TimeSpan.FromSeconds(0.55);

    /// <summary>
    /// Minimum duration to roll a single coin once a clash reaches peak speed.
    /// </summary>
    public static readonly TimeSpan MinCoinRollDuration = TimeSpan.FromSeconds(0.12);

    /// <summary>
    /// Per-round multiplier applied to coin roll duration so longer clashes accelerate progressively.
    /// </summary>
    public const double RoundSpeedupFactor = 0.78;

    /// <summary>
    /// Fixed time a round's result is shown (and the loser's coin breaks) after the last coin lands.
    /// Always constant regardless of how fast coins roll.
    /// </summary>
    public static readonly TimeSpan RoundResultHold = TimeSpan.FromSeconds(0.75);

    /// <summary>
    /// How long a single leftover coin takes to roll during the post-clash damage phase.
    /// </summary>
    public static readonly TimeSpan DamageCoinRollDuration = TimeSpan.FromSeconds(0.35);

    /// <summary>
    /// Fixed time the final damage roll result is shown before the clash finishes.
    /// </summary>
    public static readonly TimeSpan DamageResultHold = TimeSpan.FromSeconds(0.65);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ClashWeaponComponent, AttemptMeleeEvent>(OnAttemptMelee);

        SubscribeLocalEvent<ClashRollComponent, ComponentStartup>(OnClashRollStartup);
        SubscribeLocalEvent<ClashRollComponent, ComponentShutdown>(OnClashRollShutdown);
        SubscribeLocalEvent<ClashRollComponent, UpdateCanMoveEvent>(OnClashRollUpdateCanMove);
        SubscribeLocalEvent<ClashRollComponent, ChangeDirectionAttemptEvent>(OnClashRollChangeDirection);

        SubscribeLocalEvent<ClashAssistComponent, ComponentStartup>(OnClashAssistStartup);
        SubscribeLocalEvent<ClashAssistComponent, ComponentShutdown>(OnClashAssistShutdown);
        SubscribeLocalEvent<ClashAssistComponent, UpdateCanMoveEvent>(OnClashAssistUpdateCanMove);
        SubscribeLocalEvent<ClashAssistComponent, ChangeDirectionAttemptEvent>(OnClashAssistChangeDirection);

        SubscribeLocalEvent<ClashFriendlyDuelComponent, MapInitEvent>(OnFriendlyDuelMapInit);
        SubscribeLocalEvent<ClashFriendlyDuelComponent, ComponentShutdown>(OnFriendlyDuelShutdown);
        SubscribeLocalEvent<ClashFriendlyDuelComponent, ToggleFriendlyDuelActionEvent>(OnToggleFriendlyDuelAction);
    }

    private void OnFriendlyDuelMapInit(Entity<ClashFriendlyDuelComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent.Owner, ref ent.Comp.ActionEntity, FriendlyDuelActionProto);
        Dirty(ent);
    }

    private void OnFriendlyDuelShutdown(Entity<ClashFriendlyDuelComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnToggleFriendlyDuelAction(Entity<ClashFriendlyDuelComponent> ent, ref ToggleFriendlyDuelActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (_mobState.IsIncapacitated(ent.Owner))
            return;

        ent.Comp.Enabled = !ent.Comp.Enabled;
        Dirty(ent);

        if (ent.Comp.ActionEntity != null)
            _actions.SetToggled(ent.Comp.ActionEntity, ent.Comp.Enabled);

        var msg = ent.Comp.Enabled
            ? "city-clash-friendly-duel-enabled"
            : "city-clash-friendly-duel-disabled";
        var popupType = ent.Comp.Enabled ? PopupType.MediumCaution : PopupType.Small;
        _popup.PopupClient(Loc.GetString(msg), ent.Owner, ent.Owner, popupType);
    }

    public bool IsFriendlyDuelEnabled(EntityUid uid)
    {
        return TryComp<ClashFriendlyDuelComponent>(uid, out var duel) && duel.Enabled;
    }

    private void OnAttemptMelee(Entity<ClashWeaponComponent> ent, ref AttemptMeleeEvent args)
    {
        if (args.Cancelled)
            return;

        // Upstream raises AttemptMeleeEvent without User, so derive the wielder:
        // held weapons are parented to their holder; unarmed "weapons" are the user itself.
        var user = args.User.IsValid() ? args.User : GetWielder(ent.Owner);

        args.Cancelled = true;
        OnSwingAttempt(user, ent);
    }

    protected EntityUid GetWielder(EntityUid weapon)
    {
        var parent = Transform(weapon).ParentUid;
        return parent.IsValid() && HasComp<TransformComponent>(parent) && !HasComp<MapGridComponent>(parent) && !HasComp<MapComponent>(parent)
            ? parent
            : weapon;
    }

    /// <summary>
    /// Called after the vanilla attack has been cancelled. Server starts wind-ups and resolves clashes here.
    /// </summary>
    protected virtual void OnSwingAttempt(EntityUid user, Entity<ClashWeaponComponent> weapon)
    {
    }

    #region Clash roll lock

    private void OnClashRollStartup(Entity<ClashRollComponent> ent, ref ComponentStartup args)
    {
        _blocker.UpdateCanMove(ent);
    }

    private void OnClashRollShutdown(Entity<ClashRollComponent> ent, ref ComponentShutdown args)
    {
        _blocker.UpdateCanMove(ent);
    }

    private void OnClashRollUpdateCanMove(EntityUid uid, ClashRollComponent comp, UpdateCanMoveEvent args)
    {
        if (comp.LifeStage > ComponentLifeStage.Running)
            return;

        args.Cancel();
    }

    private void OnClashRollChangeDirection(EntityUid uid, ClashRollComponent comp, ChangeDirectionAttemptEvent args)
    {
        args.Cancel();
    }

    private void OnClashAssistStartup(Entity<ClashAssistComponent> ent, ref ComponentStartup args)
    {
        _blocker.UpdateCanMove(ent);
    }

    private void OnClashAssistShutdown(Entity<ClashAssistComponent> ent, ref ComponentShutdown args)
    {
        _blocker.UpdateCanMove(ent);
    }

    private void OnClashAssistUpdateCanMove(EntityUid uid, ClashAssistComponent comp, UpdateCanMoveEvent args)
    {
        if (comp.LifeStage > ComponentLifeStage.Running)
            return;

        args.Cancel();
    }

    private void OnClashAssistChangeDirection(EntityUid uid, ClashAssistComponent comp, ChangeDirectionAttemptEvent args)
    {
        args.Cancel();
    }

    #endregion

    #region Clash roll helpers

    // All round timing is derived from StartTime + each round's RoundMaxCoins, which are identical on both fighters'
    // components, so both sides (and client/server) stay in lockstep.

    public static TimeSpan GetCoinRollDuration(int round)
    {
        var seconds = Math.Max(
            MinCoinRollDuration.TotalSeconds,
            InitialCoinRollDuration.TotalSeconds * Math.Pow(RoundSpeedupFactor, Math.Max(0, round)));
        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>
    /// Time from a round's start until its last possible coin lands and the result is decided.
    /// </summary>
    public static TimeSpan GetRoundDecideOffset(ClashRollComponent roll, int round)
    {
        if (round < 0 || round >= roll.Rounds.Count)
            return TimeSpan.Zero;

        var roundCoins = Math.Max(0, roll.Rounds[round].RoundMaxCoins);
        return GetCoinRollDuration(round) * roundCoins;
    }

    /// <summary>
    /// Full length of one round including the result hold.
    /// </summary>
    public static TimeSpan GetRoundDuration(ClashRollComponent roll, int round)
    {
        return GetRoundDecideOffset(roll, round) + RoundResultHold;
    }

    /// <summary>
    /// Total clash length across all rounds using each round's coin count and acceleration.
    /// </summary>
    public static TimeSpan GetClashDuration(IReadOnlyList<ClashRound> rounds)
    {
        var total = TimeSpan.Zero;
        for (var i = 0; i < rounds.Count; i++)
        {
            var roundCoins = Math.Max(0, rounds[i].RoundMaxCoins);
            total += GetCoinRollDuration(i) * roundCoins + RoundResultHold;
        }

        return total;
    }

    public static TimeSpan GetRoundStart(ClashRollComponent roll, int round)
    {
        var start = roll.StartTime;
        var limit = Math.Min(round, roll.Rounds.Count);
        for (var i = 0; i < limit; i++)
        {
            start += GetRoundDuration(roll, i);
        }

        return start;
    }

    /// <summary>
    /// When the round's result is decided: every coin has landed, the loser's coin breaks.
    /// </summary>
    public static TimeSpan GetRoundDecideTime(ClashRollComponent roll, int round)
    {
        return GetRoundStart(roll, round) + GetRoundDecideOffset(roll, round);
    }

    public static TimeSpan GetCoinStartTime(ClashRollComponent roll, int round, int coin)
    {
        return GetRoundStart(roll, round) + GetCoinRollDuration(round) * coin;
    }

    public static TimeSpan GetCoinLandTime(ClashRollComponent roll, int round, int coin)
    {
        return GetCoinStartTime(roll, round, coin) + GetCoinRollDuration(round);
    }

    /// <summary>
    /// The round being shown at <paramref name="now"/>, clamped to the valid range. -1 if there are no rounds.
    /// </summary>
    public static int GetCurrentRound(ClashRollComponent roll, TimeSpan now)
    {
        return GetCurrentRound(roll, now, out _, out _);
    }

    /// <summary>
    /// The round being shown at <paramref name="now"/>, clamped to the valid range (-1 if there are no rounds),
    /// along with that round's start time and per-coin roll duration so callers don't re-walk prior rounds.
    /// </summary>
    public static int GetCurrentRound(
        ClashRollComponent roll,
        TimeSpan now,
        out TimeSpan roundStart,
        out TimeSpan coinDuration)
    {
        if (roll.Rounds.Count == 0)
        {
            roundStart = roll.StartTime;
            coinDuration = TimeSpan.Zero;
            return -1;
        }

        if (now <= roll.StartTime)
        {
            roundStart = roll.StartTime;
            coinDuration = GetCoinRollDuration(0);
            return 0;
        }

        var curStart = roll.StartTime;
        for (var i = 0; i < roll.Rounds.Count; i++)
        {
            var coinDur = GetCoinRollDuration(i);
            var roundDur = coinDur * Math.Max(0, roll.Rounds[i].RoundMaxCoins) + RoundResultHold;
            if (now < curStart + roundDur || i == roll.Rounds.Count - 1)
            {
                roundStart = curStart;
                coinDuration = coinDur;
                return i;
            }

            curStart += roundDur;
        }

        roundStart = roll.StartTime;
        coinDuration = TimeSpan.Zero;
        return -1;
    }

    /// <summary>
    /// Power from the coins of <paramref name="data"/> that have landed by <paramref name="now"/>.
    /// </summary>
    public static int GetRunningPower(ClashRound data, TimeSpan roundStart, TimeSpan coinDuration, TimeSpan now)
    {
        var power = data.RoundBasePower;
        var coinPower = data.RoundCoinPower;
        var coins = data.Coins;
        for (var i = 0; i < coins.Count; i++)
        {
            if (now < roundStart + coinDuration * (i + 1))
                break;

            if (coins[i])
                power += coinPower;
        }

        return power;
    }

    public static TimeSpan GetDamageDuration(int damageRollCount)
    {
        return damageRollCount > 0
            ? DamageCoinRollDuration * damageRollCount + DamageResultHold
            : TimeSpan.Zero;
    }

    public static TimeSpan GetDamagePhaseStart(ClashRollComponent roll)
    {
        return roll.StartTime + GetClashDuration(roll.Rounds);
    }

    public static bool IsInDamagePhase(ClashRollComponent roll, TimeSpan now)
    {
        return roll.DamageRollCount > 0 && now >= GetDamagePhaseStart(roll);
    }

    public static TimeSpan GetDamageCoinStartTime(ClashRollComponent roll, int coin)
    {
        return GetDamagePhaseStart(roll) + DamageCoinRollDuration * coin;
    }

    public static TimeSpan GetDamageCoinLandTime(ClashRollComponent roll, int coin)
    {
        return GetDamageCoinStartTime(roll, coin) + DamageCoinRollDuration;
    }

    /// <summary>
    /// Damage accumulated from all leftover coins that have landed by <paramref name="now"/>.
    /// </summary>
    public static float GetRunningDamage(ClashRollComponent roll, TimeSpan damageStart, TimeSpan now)
    {
        var runningPower = roll.DamageBaseAmount;
        var totalDamage = 0f;
        for (var i = 0; i < roll.DamageCoins.Count; i++)
        {
            if (now < damageStart + DamageCoinRollDuration * (i + 1))
                break;

            if (roll.DamageCoins[i])
                runningPower += roll.DamagePerCoinAmount;

            totalDamage += runningPower;
        }

        return totalDamage;
    }

    /// <summary>
    /// Final total damage dealt across all leftover coins in the damage phase.
    /// </summary>
    public static float GetTotalDamage(ClashRollComponent roll)
    {
        var runningPower = roll.DamageBaseAmount;
        var totalDamage = 0f;
        for (var i = 0; i < roll.DamageCoins.Count; i++)
        {
            if (roll.DamageCoins[i])
                runningPower += roll.DamagePerCoinAmount;

            totalDamage += runningPower;
        }

        return totalDamage;
    }

    /// <summary>
    /// Computes the opening base damage (scaled from <paramref name="basePower"/>) and the per-heads power step
    /// (scaled from <paramref name="coinPower"/>), preserving the damage type proportions of <paramref name="maxDamage"/>.
    /// </summary>
    public static void CalculateClashDamageBreakdown(
        DamageSpecifier maxDamage,
        int basePower,
        int coinPower,
        out DamageSpecifier baseDamage,
        out DamageSpecifier perCoinDamage)
    {
        var maxTotal = maxDamage.GetTotal().Float();
        if (maxTotal <= 0f)
        {
            baseDamage = new DamageSpecifier();
            perCoinDamage = new DamageSpecifier();
            return;
        }

        baseDamage = basePower > 0 ? maxDamage * ((float) basePower / maxTotal) : new DamageSpecifier();
        perCoinDamage = coinPower > 0 ? maxDamage * ((float) coinPower / maxTotal) : new DamageSpecifier();
    }

    public static float GetAttackLookupRange(ClashAttackShape shape, float range)
    {
        if (range <= 0f)
            return 0f;

        // A forward square of side `range` has corners at distance sqrt(1.25) * range.
        return shape == ClashAttackShape.Square ? range * 1.12f : range;
    }

    public static bool IsPointInAttackArea(
        Vector2 origin,
        Angle facing,
        Vector2 target,
        ClashAttackShape shape,
        float range,
        Angle angle,
        out float distance)
    {
        var delta = target - origin;
        distance = delta.Length();

        if (range <= 0f)
            return false;

        if (shape == ClashAttackShape.Square)
        {
            if (distance < 0.01f)
                return true;

            var forward = facing.ToWorldVec();
            var right = new Vector2(-forward.Y, forward.X);
            var forwardDist = Vector2.Dot(delta, forward);
            var sideDist = Math.Abs(Vector2.Dot(delta, right));
            return forwardDist >= 0f && forwardDist <= range && sideDist <= range * 0.5f;
        }

        if (distance > range)
            return false;

        if (distance < 0.01f)
            return true;

        var diff = Angle.ShortestDistance(facing, delta.ToWorldAngle());
        return Math.Abs(diff.Theta) <= angle.Theta / 2;
    }

    #endregion
}
