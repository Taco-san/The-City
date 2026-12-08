using System.Globalization;
using Content.Server._City.Sanity;
using Content.Server.NPC.Components;
using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Combat.StatusEffects;
using Content.Shared._City.Factions;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._City.Combat.Clash;

/// <summary>
/// Server-authoritative real-time clashing: wind-ups, clash interception, coin rolls and resolution.
/// A clash is a series of rounds. Each round both fighters flip all their remaining coins; the lower power
/// loses a coin, is pushed back, and the winner steps in to close the gap. A fighter who loses a round with
/// no coin to spare loses the clash outright and takes the hit.
/// </summary>
public sealed partial class ClashSystem : SharedClashSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MovementModStatusSystem _movementMod = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SanitySystem _sanity = default!;
    [Dependency] private SharedClashStanceSystem _stances = default!;
    [Dependency] private SharedCityFactionSystem _factions = default!;
    [Dependency] private SharedCityStatusEffectSystem _cityStatusEffects = default!;

    public const int MinClashSpChange = 5;
    public const int MaxClashSpChange = 10;
    public static readonly TimeSpan StaggerDuration = TimeSpan.FromSeconds(0.6);
    public const float StaggerSpeedModifier = 0.5f;
    public static readonly EntProtoId StaggerStatusEffect = "LimbusClashStaggerStatusEffect";
    public static readonly EntProtoId ClashSparksEffect = "EffectSparks";

    /// <summary>
    /// Pause between the blades meeting and the first round's coins being flipped.
    /// </summary>
    public static readonly TimeSpan ClashPreDelay = TimeSpan.FromSeconds(0.3);

    /// <summary>
    /// Consecutive tied rounds before the whole clash is called a tie.
    /// </summary>
    public const int MaxConsecutiveTies = 3;

    /// <summary>
    /// Hard cap on rounds, as a safety net.
    /// </summary>
    public const int MaxRounds = 20;

    private readonly List<Entity<ClashRollComponent>> _finishedClashes = new();

    private readonly record struct TeamClashContext(
        EntityUid Primary,
        int EffectiveBasePower,
        int EffectiveCoinPower,
        List<EntityUid> AssistCoinOwners);

    public override void Initialize()
    {
        base.Initialize();
        InitializeAssist();
    }

    protected override void OnSwingAttempt(EntityUid user, Entity<ClashWeaponComponent> weapon)
    {
        // Already winding up or locked in a clash: ignore extra swings until it resolves.
        if (HasComp<ActiveSwingComponent>(user) || HasComp<ClashRollComponent>(user) || HasComp<ClashAssistComponent>(user))
            return;

        if (TryComp<NPCMeleeCombatComponent>(user, out var npcMelee) &&
            npcMelee.Target.IsValid() &&
            !TerminatingOrDeleted(npcMelee.Target))
        {
            FaceTarget(user, npcMelee.Target);
        }

        var direction = _transform.GetWorldRotation(user);
        var stats = _stances.GetEffectiveStats(weapon.Owner, weapon.Comp);

        if (TryFindActiveClashTarget(user, direction, stats.AttackShape, stats.AttackRange, stats.AttackAngle, out var clashTarget))
        {
            TryJoinClash(user, weapon, clashTarget.Value);
            return;
        }

        if (TryFindOpposingSwing(user, direction, stats.AttackShape, stats.AttackRange, stats.AttackAngle, out var defender))
        {
            StartClash(user, weapon, defender.Value);
            return;
        }

        var swing = EnsureComp<ActiveSwingComponent>(user);
        swing.Weapon = weapon;
        swing.StartTime = _timing.CurTime;
        swing.EndTime = _timing.CurTime + stats.WindupDuration;
        swing.Direction = direction;
        swing.Clashed = false;
        swing.AttackShape = stats.AttackShape;
        swing.AttackRange = stats.AttackRange;
        swing.AttackAngle = stats.AttackAngle;
        Dirty(user, swing);
        _sanity.MarkInCombat(user);

        // The client draws the directional telegraph (ClashTelegraphOverlay) from ActiveSwingComponent.
        _popup.PopupEntity(Loc.GetString("limbus-clash-windup", ("user", user)), user, PopupType.MediumCaution);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        UpdateGrit(curTime);
        UpdateSwings(curTime);
        UpdateClashes(curTime);
    }

    private void UpdateClashes(TimeSpan curTime)
    {
        var query = EntityQueryEnumerator<ClashRollComponent>();
        _finishedClashes.Clear();

        while (query.MoveNext(out var uid, out var roll))
        {
            PlayCoinSounds(uid, roll, curTime);

            // The initiator drives round results, post-clash damage hits, and the final result for both fighters.
            if (roll.Initiator)
            {
                while (roll.ProcessedRounds < roll.Rounds.Count &&
                       curTime >= GetRoundDecideTime(roll, roll.ProcessedRounds))
                {
                    ApplyRoundResult(uid, roll, roll.ProcessedRounds);
                    roll.ProcessedRounds++;
                }

                if (roll.DamageRollCount > 0 && curTime >= GetDamagePhaseStart(roll))
                    UpdateDamagePhase(uid, roll, curTime);
            }

            if (curTime < roll.ResolveTime)
                continue;

            // If the initiator vanished mid-clash, the survivor cleans itself up.
            if (roll.Initiator || !HasComp<ClashRollComponent>(roll.Opponent))
                _finishedClashes.Add((uid, roll));
        }

        foreach (var clash in _finishedClashes)
        {
            FinishClash(clash);
        }
    }

    private bool IsFriendlyDuelAllowed(EntityUid attacker, EntityUid target)
    {
        return IsFriendlyDuelEnabled(attacker) || IsFriendlyDuelEnabled(target);
    }

    private bool ShouldProtectAlly(EntityUid attacker, EntityUid target)
    {
        return _factions.AreAllied(attacker, target) && !IsFriendlyDuelAllowed(attacker, target);
    }

    private bool AreBothClashersAllied(EntityUid user, EntityUid fighter)
    {
        var primary = TryComp<ClashAssistComponent>(fighter, out var assist)
            ? assist.PrimaryAlly
            : fighter;

        return TryComp<ClashRollComponent>(primary, out var roll) &&
               _factions.AreAllied(user, primary) &&
               _factions.AreAllied(user, roll.Opponent);
    }

    /// <summary>
    /// Starts a clash between <paramref name="attacker"/> (just swung) and <paramref name="defender"/> (mid wind-up).
    /// Every round is rolled now and played back over time; see <see cref="ApplyRoundResult"/> and <see cref="FinishClash"/>.
    /// </summary>
    /// <returns>False if <paramref name="defender"/> has no valid wind-up to clash with.</returns>
    public bool StartClash(EntityUid attacker, Entity<ClashWeaponComponent> attackerWeapon, EntityUid defender)
    {
        if (ShouldProtectAlly(attacker, defender))
            return false;

        if (HasComp<ClashRollComponent>(attacker) || HasComp<ClashRollComponent>(defender) ||
            HasComp<ClashAssistComponent>(attacker) || HasComp<ClashAssistComponent>(defender))
            return false;

        if (!TryComp<ActiveSwingComponent>(defender, out var defenderSwing) ||
            !TryComp<ClashWeaponComponent>(defenderSwing.Weapon, out var defenderWeaponComp))
            return false;

        // Consume the defender's swing so it does not also land uncontested.
        defenderSwing.Clashed = true;
        Dirty(defender, defenderSwing);

        return BeginDirectClash(attacker, attackerWeapon, defender, (defenderSwing.Weapon, defenderWeaponComp));
    }

    private bool BeginDirectClash(
        EntityUid attacker,
        Entity<ClashWeaponComponent> attackerWeapon,
        EntityUid defender,
        Entity<ClashWeaponComponent> defenderWeapon,
        bool enforceSpacing = true)
    {
        if (TerminatingOrDeleted(attacker) || TerminatingOrDeleted(defender) ||
            HasComp<ClashRollComponent>(attacker) || HasComp<ClashRollComponent>(defender) ||
            HasComp<ClashAssistComponent>(attacker) || HasComp<ClashAssistComponent>(defender))
            return false;

        _sanity.MarkInCombat(attacker);
        _sanity.MarkInCombat(defender);

        var attackerStats = _stances.GetEffectiveStats(attackerWeapon.Owner, attackerWeapon.Comp);
        var defenderStats = _stances.GetEffectiveStats(defenderWeapon.Owner, defenderWeapon.Comp);

        var attackerCoinOwners = CreatePrimaryCoinOwners(attacker, attackerStats.CoinCount);
        var defenderCoinOwners = CreatePrimaryCoinOwners(defender, defenderStats.CoinCount);
        var attackerGrit = GetGritBonus(attacker);
        var defenderGrit = GetGritBonus(defender);
        var attackerCtx = new TeamClashContext(attacker, attackerStats.BasePower + attackerGrit, attackerStats.CoinPower, new List<EntityUid>());
        var defenderCtx = new TeamClashContext(defender, defenderStats.BasePower + defenderGrit, defenderStats.CoinPower, new List<EntityUid>());

        var attackerRounds = new List<ClashRound>();
        var defenderRounds = new List<ClashRound>();
        var attackerOwnersAfterRound = new List<List<EntityUid>>();
        var defenderOwnersAfterRound = new List<List<EntityUid>>();

        var attackerFinal = SimulateClashFromState(
            attackerCtx,
            defenderCtx,
            attackerCoinOwners,
            defenderCoinOwners,
            initialTies: 0,
            attackerRounds,
            defenderRounds,
            attackerOwnersAfterRound,
            defenderOwnersAfterRound,
            out var attackerRemainingOwners,
            out var defenderRemainingOwners);

        var dmg = ComputeDamagePhaseData(
            attacker,
            attackerWeapon.Owner,
            attackerStats,
            defender,
            defenderWeapon.Owner,
            defenderStats,
            attackerFinal,
            attackerRemainingOwners,
            defenderRemainingOwners);

        var start = _timing.CurTime + ClashPreDelay;
        var resolve = start + GetClashDuration(attackerRounds) + GetDamageDuration(dmg.RollCount);

        AddClashRoll(
            attacker,
            defender,
            attackerWeapon.Owner,
            attackerStats,
            attackerGrit,
            attackerRounds,
            attackerOwnersAfterRound,
            attackerFinal,
            dmg.AttackerCoins,
            dmg.RollCount,
            dmg.AttackerBase,
            dmg.AttackerPerCoin,
            start,
            resolve,
            true);
        AddClashRoll(
            defender,
            attacker,
            defenderWeapon.Owner,
            defenderStats,
            defenderGrit,
            defenderRounds,
            defenderOwnersAfterRound,
            Invert(attackerFinal),
            dmg.DefenderCoins,
            dmg.RollCount,
            dmg.DefenderBase,
            dmg.DefenderPerCoin,
            start,
            resolve,
            false);

        // Impact of the blades meeting.
        FaceEachOther(attacker, defender);
        if (enforceSpacing)
            EnsureClashSpacing(attacker, defender);
        PlayClashStartAnimation(attacker, defender);
        _popup.PopupCoordinates(Loc.GetString("limbus-clash-start"), _transform.ToCoordinates(GetMidpoint(attacker, defender)), PopupType.LargeCaution);
        return true;
    }

    /// <summary>
    /// A round has been decided. The loser's coin breaks, they're pushed back, and the winner steps in.
    /// Called on the initiator; <paramref name="roll"/> is from the initiator's point of view.
    /// </summary>
    private void ApplyRoundResult(EntityUid self, ClashRollComponent roll, int roundIndex)
    {
        var opponent = roll.Opponent;
        if (TerminatingOrDeleted(self) || TerminatingOrDeleted(opponent))
            return;

        TryComp<ClashRollComponent>(opponent, out var opponentRoll);
        var round = roll.Rounds[roundIndex];

        // The last round's swing is replaced by the final blow in FinishClash.
        var lastRound = roundIndex == roll.Rounds.Count - 1;

        // Alternate the arc direction each round so the exchange reads as back-and-forth strikes.
        var flip = roundIndex % 2 == 0;

        if (round.Outcome == ClashOutcome.Tie)
        {
            PlayRoundTieAnimation(self, roll, opponent, opponentRoll, lastRound, flip);
            return;
        }

        var (winner, winnerRoll, loser, loserRoll) = round.Outcome == ClashOutcome.Win
            ? (self, roll, opponent, opponentRoll)
            : (opponent, opponentRoll, self, roll);

        PlayRoundWinAnimation(winner, winnerRoll, loser, loserRoll, lastRound, flip);

        // The last round's push is replaced by the complete-loss knockback in FinishClash.
        if (lastRound)
            return;

        // Loser gives ground; winner advances only enough to keep the 1.5-tile clash spacing.
        ApplyRoundPushWithSpacing(winner, winnerRoll, loser, loserRoll);
    }

    /// <summary>
    /// Applies the clash result after all rounds and any post-clash damage rolls finish:
    /// on a win/loss, applies stagger, knockback, assister synergies, shared risk, and SP changes;
    /// on a draw, knocks both fighters back.
    /// </summary>
    private void FinishClash(Entity<ClashRollComponent> ent)
    {
        var self = ent.Owner;
        var roll = ent.Comp;
        var opponent = roll.Opponent;

        TryComp<ClashRollComponent>(opponent, out var opponentRoll);

        var selfAssisters = SnapshotAndRemoveAssisters(roll.Assisters);
        var opponentAssisters = opponentRoll != null
            ? SnapshotAndRemoveAssisters(opponentRoll.Assisters)
            : new List<AssisterSnapshot>();

        RemComp<ClashRollComponent>(self);
        if (opponentRoll != null)
            RemComp<ClashRollComponent>(opponent);

        if (!TerminatingOrDeleted(self) &&
            !TerminatingOrDeleted(opponent) &&
            opponentRoll != null &&
            roll.Rounds.Count > 0 &&
            opponentRoll.Rounds.Count > 0 &&
            roll.FinalOutcome != ClashOutcome.Tie)
        {
            var (clashWinner, clashLoser) = roll.FinalOutcome == ClashOutcome.Win
                ? (self, opponent)
                : (opponent, self);
            _cityStatusEffects.RaiseStatusEffectClashLoss(clashLoser, clashWinner);
        }

        _cityStatusEffects.PromotePendingStatusEffects(self);
        _cityStatusEffects.PromotePendingStatusEffects(opponent);

        if (TerminatingOrDeleted(self) || TerminatingOrDeleted(opponent) || opponentRoll == null ||
            roll.Rounds.Count == 0 || opponentRoll.Rounds.Count == 0)
            return;

        _sanity.MarkInCombat(self);
        _sanity.MarkInCombat(opponent);

        if (roll.FinalOutcome == ClashOutcome.Tie)
        {
            var selfPower = roll.Rounds[^1].Power;
            var opponentPower = opponentRoll.Rounds[^1].Power;

            PlayClashTieAnimation(self, roll, opponent, opponentRoll);
            _popup.PopupEntity(Loc.GetString("limbus-clash-tie", ("roll", selfPower)), self, PopupType.Medium);
            _popup.PopupEntity(Loc.GetString("limbus-clash-tie", ("roll", opponentPower)), opponent, PopupType.Medium);
            Knockback(self, opponent);
            Knockback(opponent, self);
            KickAway(self, opponent, ClashTieKick);
            KickAway(opponent, self, ClashTieKick);
            return;
        }

        var selfWon = roll.FinalOutcome == ClashOutcome.Win;
        var (winner, winnerRoll, loser, winnerAssisters, loserAssisters) = selfWon
            ? (self, roll, opponent, selfAssisters, opponentAssisters)
            : (opponent, opponentRoll, self, opponentAssisters, selfAssisters);

        var totalDamage = GetTotalDamage(winnerRoll).ToString("0.#", CultureInfo.InvariantCulture);
        _popup.PopupEntity(Loc.GetString("city-clash-win-damage", ("damage", totalDamage)), winner, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("city-clash-lose-damage", ("damage", totalDamage)), loser, PopupType.LargeCaution);

        var isOutnumberedWin = winnerAssisters.Count < loserAssisters.Count;
        var extraStagger = TimeSpan.Zero;
        var staggerSpeedMod = StaggerSpeedModifier;

        if (winnerAssisters.Count > 0)
            ApplyWinnerAssisterEffects(winner, loser, winnerAssisters, ref extraStagger, ref staggerSpeedMod);

        var staggerDuration = StaggerDuration + extraStagger;
        _movementMod.TryUpdateMovementSpeedModDuration(loser, StaggerStatusEffect, staggerDuration, staggerSpeedMod);
        Knockback(loser, winner);
        KickAway(loser, winner, ClashLoseKick);

        var loseDrain = _random.Next(MinClashSpChange, MaxClashSpChange + 1);
        _sanity.AdjustSanity(loser, -loseDrain);

        if (isOutnumberedWin)
        {
            ApplyOutnumberedWinEffects(winner, winnerAssisters.Count, loserAssisters);
        }
        else
        {
            var winGain = _random.Next(MinClashSpChange, MaxClashSpChange + 1);
            _sanity.AdjustSanity(winner, winGain);
        }
    }

    public float GetHeadsProbability(EntityUid user, EntityUid opponent)
    {
        return _sanity.GetHeadsProbability(user, opponent);
    }

    #region Simulation & Roll State

    private static List<EntityUid> CreatePrimaryCoinOwners(EntityUid primary, int coinCount)
    {
        var list = new List<EntityUid>(Math.Max(0, coinCount));
        for (var i = 0; i < coinCount; i++)
            list.Add(primary);
        return list;
    }

    /// <summary>
    /// Rolls rounds from the given remaining coin owners and tie streak until one side has no coins left
    /// or consecutive ties reach <see cref="MaxConsecutiveTies"/>.
    /// </summary>
    private ClashOutcome SimulateClashFromState(
        TeamClashContext attackerCtx,
        TeamClashContext defenderCtx,
        List<EntityUid> attackerCoinOwners,
        List<EntityUid> defenderCoinOwners,
        int initialTies,
        List<ClashRound> attackerRounds,
        List<ClashRound> defenderRounds,
        List<List<EntityUid>> attackerOwnersAfterRound,
        List<List<EntityUid>> defenderOwnersAfterRound,
        out List<EntityUid> attackerRemainingOwners,
        out List<EntityUid> defenderRemainingOwners)
    {
        var ties = initialTies;

        while (attackerRounds.Count < MaxRounds)
        {
            var a = RollRound(
                defenderCtx.Primary,
                attackerCtx.EffectiveBasePower,
                attackerCtx.EffectiveCoinPower,
                attackerCoinOwners);
            var d = RollRound(
                attackerCtx.Primary,
                defenderCtx.EffectiveBasePower,
                defenderCtx.EffectiveCoinPower,
                defenderCoinOwners);
            var roundMaxCoins = Math.Max(a.Coins.Count, d.Coins.Count);
            a.RoundMaxCoins = roundMaxCoins;
            d.RoundMaxCoins = roundMaxCoins;

            if (a.Power == d.Power)
            {
                a.Outcome = d.Outcome = ClashOutcome.Tie;
                attackerRounds.Add(a);
                defenderRounds.Add(d);
                attackerOwnersAfterRound.Add(new List<EntityUid>(attackerCoinOwners));
                defenderOwnersAfterRound.Add(new List<EntityUid>(defenderCoinOwners));

                if (++ties >= MaxConsecutiveTies)
                {
                    attackerRemainingOwners = attackerCoinOwners;
                    defenderRemainingOwners = defenderCoinOwners;
                    return ClashOutcome.Tie;
                }

                continue;
            }

            ties = 0;
            var attackerWon = a.Power > d.Power;
            a.Outcome = attackerWon ? ClashOutcome.Win : ClashOutcome.Lose;
            d.Outcome = attackerWon ? ClashOutcome.Lose : ClashOutcome.Win;
            attackerRounds.Add(a);
            defenderRounds.Add(d);

            // The loser loses their last remaining coin. No coin left = complete loss.
            if (attackerWon)
            {
                if (defenderCoinOwners.Count > 0)
                    defenderCoinOwners.RemoveAt(defenderCoinOwners.Count - 1);

                attackerOwnersAfterRound.Add(new List<EntityUid>(attackerCoinOwners));
                defenderOwnersAfterRound.Add(new List<EntityUid>(defenderCoinOwners));

                if (defenderCoinOwners.Count == 0)
                {
                    attackerRemainingOwners = attackerCoinOwners;
                    defenderRemainingOwners = defenderCoinOwners;
                    return ClashOutcome.Win;
                }
            }
            else
            {
                if (attackerCoinOwners.Count > 0)
                    attackerCoinOwners.RemoveAt(attackerCoinOwners.Count - 1);

                attackerOwnersAfterRound.Add(new List<EntityUid>(attackerCoinOwners));
                defenderOwnersAfterRound.Add(new List<EntityUid>(defenderCoinOwners));

                if (attackerCoinOwners.Count == 0)
                {
                    attackerRemainingOwners = attackerCoinOwners;
                    defenderRemainingOwners = defenderCoinOwners;
                    return ClashOutcome.Lose;
                }
            }
        }

        attackerRemainingOwners = attackerCoinOwners;
        defenderRemainingOwners = defenderCoinOwners;
        return ClashOutcome.Tie;
    }

    private ClashRound RollRound(
        EntityUid enemyPrimary,
        int effectiveBasePower,
        int effectiveCoinPower,
        List<EntityUid> coinOwners)
    {
        var round = new ClashRound
        {
            Power = effectiveBasePower,
            RoundBasePower = effectiveBasePower,
            RoundCoinPower = effectiveCoinPower,
        };

        for (var i = 0; i < coinOwners.Count; i++)
        {
            var headsChance = GetHeadsProbability(coinOwners[i], enemyPrimary);
            var heads = _random.Prob(headsChance);
            round.Coins.Add(heads);
            if (heads)
                round.Power += effectiveCoinPower;
        }

        return round;
    }

    private static ClashOutcome Invert(ClashOutcome outcome)
    {
        return outcome switch
        {
            ClashOutcome.Win => ClashOutcome.Lose,
            ClashOutcome.Lose => ClashOutcome.Win,
            _ => ClashOutcome.Tie,
        };
    }

    private void AddClashRoll(
        EntityUid uid,
        EntityUid opponent,
        EntityUid weaponEntity,
        EffectiveClashStats stats,
        int gritBonus,
        List<ClashRound> rounds,
        List<List<EntityUid>> coinOwnersAfterRound,
        ClashOutcome finalOutcome,
        List<bool> damageCoins,
        int damageRollCount,
        DamageSpecifier damageBase,
        DamageSpecifier damagePerCoin,
        TimeSpan start,
        TimeSpan resolve,
        bool initiator)
    {
        var roll = EnsureComp<ClashRollComponent>(uid);
        roll.Opponent = opponent;
        roll.Assisters = new List<EntityUid>();
        roll.OutnumberedGritBonus = gritBonus;
        roll.EnemyPowerPenalty = 0;
        roll.Weapon = weaponEntity;
        roll.BasePower = stats.BasePower + gritBonus;
        roll.CoinPower = stats.CoinPower;
        roll.StartCoins = stats.CoinCount;
        roll.Rounds = rounds;
        roll.FinalOutcome = finalOutcome;
        roll.DamageCoins = damageCoins;
        roll.DamageRollCount = damageRollCount;
        roll.DamageBaseAmount = damageBase.GetTotal().Float();
        roll.DamagePerCoinAmount = damagePerCoin.GetTotal().Float();
        roll.StartTime = start;
        roll.ResolveTime = resolve;
        roll.Initiator = initiator;
        roll.PrimaryStats = stats;
        roll.CoinOwnersAfterRound = coinOwnersAfterRound;
        roll.DamageBase = damageBase;
        roll.DamagePerCoin = damagePerCoin;
        roll.ProcessedDamageCoins = 0;
        roll.ProcessedRounds = 0;
        roll.SoundRound = 0;
        roll.SoundCoin = 0;
        roll.SoundDamageCoin = 0;
        Dirty(uid, roll);
    }

    private static void ApplyUpdatedRollOutcome(
        ClashRollComponent roll,
        ClashOutcome finalOutcome,
        List<bool> damageCoins,
        int damageRollCount,
        DamageSpecifier damageBase,
        DamageSpecifier damagePerCoin,
        TimeSpan resolve)
    {
        roll.FinalOutcome = finalOutcome;
        roll.DamageCoins = damageCoins;
        roll.DamageRollCount = damageRollCount;
        roll.DamageBase = damageBase;
        roll.DamagePerCoin = damagePerCoin;
        roll.DamageBaseAmount = damageBase.GetTotal().Float();
        roll.DamagePerCoinAmount = damagePerCoin.GetTotal().Float();
        roll.ResolveTime = resolve;
    }

    #endregion
}
