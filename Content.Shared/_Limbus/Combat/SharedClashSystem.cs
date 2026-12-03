using Content.Shared.ActionBlocker;
using Content.Shared.Interaction.Events;
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map.Components;

namespace Content.Shared._Limbus.Combat;

/// <summary>
/// Cancels vanilla melee hits for <see cref="ClashWeaponComponent"/> weapons on both client and server,
/// so the client does not mispredict an instant hit. The server turns the attempt into a wind-up or clash.
/// Also roots fighters while a <see cref="ClashRollComponent"/> clash is playing out.
/// </summary>
public abstract partial class SharedClashSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;

    /// <summary>
    /// Reach of the frontal clash/hit cone, in tiles.
    /// </summary>
    public const float ClashRange = 1.75f;

    /// <summary>
    /// Full width of the frontal clash/hit cone.
    /// </summary>
    public static readonly Angle ClashArc = Angle.FromDegrees(90);

    // Clash round pacing. A round is: coins spin -> coins land one after another -> result shown (hold).

    /// <summary>
    /// How long all coins spin before the first one lands.
    /// </summary>
    public static readonly TimeSpan RoundSpinTime = TimeSpan.FromSeconds(0.35);

    /// <summary>
    /// Delay between consecutive coins landing within a round.
    /// </summary>
    public static readonly TimeSpan CoinLandStagger = TimeSpan.FromSeconds(0.12);

    /// <summary>
    /// How long a round's result is shown (and the loser's coin breaks) before the next round starts.
    /// </summary>
    public static readonly TimeSpan RoundResultHold = TimeSpan.FromSeconds(0.55);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ClashWeaponComponent, AttemptMeleeEvent>(OnAttemptMelee);

        SubscribeLocalEvent<ClashRollComponent, ComponentStartup>(OnClashRollStartup);
        SubscribeLocalEvent<ClashRollComponent, ComponentShutdown>(OnClashRollShutdown);
        SubscribeLocalEvent<ClashRollComponent, UpdateCanMoveEvent>(OnClashRollUpdateCanMove);
        SubscribeLocalEvent<ClashRollComponent, ChangeDirectionAttemptEvent>(OnClashRollChangeDirection);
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

    #endregion

    #region Clash roll helpers

    // All round timing is derived from StartTime + MaxCoins, which are identical on both fighters' components,
    // so both sides (and client/server) stay in lockstep.

    /// <summary>
    /// Time from a round's start until its last possible coin lands and the result is decided.
    /// </summary>
    public static TimeSpan GetRoundDecideOffset(ClashRollComponent roll)
    {
        return RoundSpinTime + CoinLandStagger * Math.Max(0, roll.MaxCoins - 1);
    }

    /// <summary>
    /// Full length of one round including the result hold.
    /// </summary>
    public static TimeSpan GetRoundDuration(ClashRollComponent roll)
    {
        return GetRoundDecideOffset(roll) + RoundResultHold;
    }

    /// <summary>
    /// Total clash length for <paramref name="roundCount"/> rounds with <paramref name="maxCoins"/> coin slots.
    /// </summary>
    public static TimeSpan GetClashDuration(int roundCount, int maxCoins)
    {
        var round = RoundSpinTime + CoinLandStagger * Math.Max(0, maxCoins - 1) + RoundResultHold;
        return round * roundCount;
    }

    public static TimeSpan GetRoundStart(ClashRollComponent roll, int round)
    {
        return roll.StartTime + GetRoundDuration(roll) * round;
    }

    /// <summary>
    /// When the round's result is decided: every coin has landed, the loser's coin breaks.
    /// </summary>
    public static TimeSpan GetRoundDecideTime(ClashRollComponent roll, int round)
    {
        return GetRoundStart(roll, round) + GetRoundDecideOffset(roll);
    }

    public static TimeSpan GetCoinLandTime(ClashRollComponent roll, int round, int coin)
    {
        return GetRoundStart(roll, round) + RoundSpinTime + CoinLandStagger * coin;
    }

    /// <summary>
    /// The round being shown at <paramref name="now"/>, clamped to the valid range. -1 if there are no rounds.
    /// </summary>
    public static int GetCurrentRound(ClashRollComponent roll, TimeSpan now)
    {
        if (roll.Rounds.Count == 0)
            return -1;

        var duration = GetRoundDuration(roll);
        if (now <= roll.StartTime || duration <= TimeSpan.Zero)
            return 0;

        var index = (int) ((now - roll.StartTime) / duration);
        return Math.Clamp(index, 0, roll.Rounds.Count - 1);
    }

    /// <summary>
    /// Power from the coins of <paramref name="round"/> that have landed by <paramref name="now"/>.
    /// </summary>
    public static int GetRunningPower(ClashRollComponent roll, int round, TimeSpan now)
    {
        var power = roll.BasePower;
        var coins = roll.Rounds[round].Coins;
        for (var i = 0; i < coins.Count; i++)
        {
            if (now < GetCoinLandTime(roll, round, i))
                break;

            if (coins[i])
                power += roll.CoinPower;
        }

        return power;
    }

    #endregion
}
