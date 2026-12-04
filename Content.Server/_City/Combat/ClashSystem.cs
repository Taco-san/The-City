using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Content.Server._City.Sanity;
using Content.Shared._City.Combat;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._City.Combat;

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
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SanitySystem _sanity = default!;
    [Dependency] private SharedClashStanceSystem _stances = default!;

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

    // Movement. Knockback = final complete-loss push; round push/step = per lost coin.
    public const float KnockbackDistance = 1f;
    public const float KnockbackSpeed = 5f;
    public const float RoundPushDistance = 0.4f;
    public const float RoundPushSpeed = 4f;

    // Camera kicks (strength in tiles of view offset).
    public const float ClashStartKick = 0.15f;
    public const float RoundLoseKick = 0.2f;
    public const float DamageBaseHitKick = 0.2f;
    public const float DamageCoinHitKick = 0.25f;
    public const float ClashLoseKick = 0.5f;
    public const float ClashTieKick = 0.25f;

    public static readonly SoundSpecifier ClashStartSound = new SoundPathSpecifier("/Audio/Weapons/block_metal1.ogg");
    public static readonly SoundSpecifier RoundTieSound = new SoundPathSpecifier("/Audio/Weapons/block_metal1.ogg", AudioParams.Default.WithPitchScale(1.3f).WithVolume(-4f));
    public static readonly SoundSpecifier CoinBreakSound = new SoundPathSpecifier("/Audio/Effects/clang.ogg", AudioParams.Default.WithVolume(-2f));
    public static readonly SoundSpecifier ClashTieSound = new SoundPathSpecifier("/Audio/Effects/clang.ogg");
    public static readonly SoundSpecifier CoinHeadsSound = new SoundCollectionSpecifier("Coin", AudioParams.Default.WithPitchScale(1.25f));
    public static readonly SoundSpecifier CoinTailsSound = new SoundCollectionSpecifier("Coin", AudioParams.Default.WithPitchScale(0.75f).WithVolume(-4f));

    private readonly List<(EntityUid User, ActiveSwingComponent Swing)> _finishedSwings = new();
    private readonly List<Entity<ClashRollComponent>> _finishedClashes = new();
    private readonly List<Entity<ActiveSwingComponent>> _pendingSwings = new();

    protected override void OnSwingAttempt(EntityUid user, Entity<ClashWeaponComponent> weapon)
    {
        // Already winding up or locked in a clash: ignore extra swings until it resolves.
        if (HasComp<ActiveSwingComponent>(user) || HasComp<ClashRollComponent>(user))
            return;

        var direction = _transform.GetWorldRotation(user);

        if (TryFindOpposingSwing(user, direction, out var defender))
        {
            StartClash(user, weapon, defender.Value);
            return;
        }

        var stats = _stances.GetEffectiveStats(weapon.Owner, weapon.Comp);
        var swing = EnsureComp<ActiveSwingComponent>(user);
        swing.Weapon = weapon;
        swing.StartTime = _timing.CurTime;
        swing.EndTime = _timing.CurTime + stats.WindupDuration;
        swing.Direction = direction;
        swing.Clashed = false;
        Dirty(user, swing);
        _sanity.MarkInCombat(user);

        // The client draws the directional telegraph (ClashTelegraphOverlay) from ActiveSwingComponent.
        _popup.PopupEntity(Loc.GetString("limbus-clash-windup", ("user", user)), user, PopupType.MediumCaution);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        UpdateSwings(curTime);
        UpdateClashes(curTime);
    }

    private void UpdateSwings(TimeSpan curTime)
    {
        DetectSwingClashes();

        var query = EntityQueryEnumerator<ActiveSwingComponent>();
        _finishedSwings.Clear();

        while (query.MoveNext(out var uid, out var swing))
        {
            if (swing.Clashed || swing.EndTime <= curTime)
                _finishedSwings.Add((uid, swing));
        }

        foreach (var (uid, swing) in _finishedSwings)
        {
            if (!swing.Clashed)
                ResolveUncontestedHit(uid, swing);

            RemComp<ActiveSwingComponent>(uid);
        }
    }

    /// <summary>
    /// Two fighters who are both winding up clash as soon as either one is inside the other's telegraphed arc,
    /// e.g. by walking into it, without anyone needing to swing again.
    /// </summary>
    private void DetectSwingClashes()
    {
        _pendingSwings.Clear();
        var query = EntityQueryEnumerator<ActiveSwingComponent>();
        while (query.MoveNext(out var uid, out var swing))
        {
            if (!swing.Clashed && !HasComp<ClashRollComponent>(uid))
                _pendingSwings.Add((uid, swing));
        }

        for (var i = 0; i < _pendingSwings.Count; i++)
        {
            var a = _pendingSwings[i];
            for (var j = i + 1; j < _pendingSwings.Count; j++)
            {
                // A clash started earlier in this loop consumes the swing.
                if (a.Comp.Clashed)
                    break;

                var b = _pendingSwings[j];
                if (b.Comp.Clashed)
                    continue;

                // Whoever has the other in their arc is the attacker.
                if (InFrontalCone(a.Owner, a.Comp.Direction, b.Owner, out _))
                    TryStartSwingClash(a, b.Owner);
                else if (InFrontalCone(b.Owner, b.Comp.Direction, a.Owner, out _))
                    TryStartSwingClash(b, a.Owner);
            }
        }
    }

    private void TryStartSwingClash(Entity<ActiveSwingComponent> attacker, EntityUid defender)
    {
        var weapon = attacker.Comp.Weapon;
        if (TerminatingOrDeleted(weapon) || !TryComp<ClashWeaponComponent>(weapon, out var weaponComp))
            return;

        // Weapon was dropped or swapped during the wind-up.
        if (weapon != attacker.Owner && GetWielder(weapon) != attacker.Owner)
            return;

        if (_mobState.IsIncapacitated(attacker.Owner) || _mobState.IsIncapacitated(defender))
            return;

        if (!StartClash(attacker.Owner, (weapon, weaponComp), defender))
            return;

        // The attacker's own wind-up is consumed by the clash too.
        attacker.Comp.Clashed = true;
        Dirty(attacker);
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

    private void PlayCoinSounds(EntityUid uid, ClashRollComponent roll, TimeSpan curTime)
    {
        while (roll.SoundRound < roll.Rounds.Count)
        {
            var coins = roll.Rounds[roll.SoundRound].Coins;
            if (roll.SoundCoin >= coins.Count)
            {
                roll.SoundRound++;
                roll.SoundCoin = 0;
                continue;
            }

            if (curTime < GetCoinLandTime(roll, roll.SoundRound, roll.SoundCoin))
                break;

            _audio.PlayPvs(coins[roll.SoundCoin] ? CoinHeadsSound : CoinTailsSound, uid);
            roll.SoundCoin++;
        }

        if (roll.SoundRound < roll.Rounds.Count)
            return;

        while (roll.SoundDamageCoin < roll.DamageCoins.Count)
        {
            if (curTime < GetDamageCoinLandTime(roll, roll.SoundDamageCoin))
                break;

            _audio.PlayPvs(roll.DamageCoins[roll.SoundDamageCoin] ? CoinHeadsSound : CoinTailsSound, uid);
            roll.SoundDamageCoin++;
        }
    }

    #region Targeting

    /// <summary>
    /// Is <paramref name="target"/> within <see cref="SharedClashSystem.ClashRange"/> and inside the frontal arc of <paramref name="user"/>?
    /// </summary>
    private bool InFrontalCone(EntityUid user, Angle facing, EntityUid target, out float distance)
    {
        distance = 0f;
        var userPos = _transform.GetMapCoordinates(user);
        var targetPos = _transform.GetMapCoordinates(target);

        if (userPos.MapId != targetPos.MapId)
            return false;

        var delta = targetPos.Position - userPos.Position;
        distance = delta.Length();
        if (distance > ClashRange)
            return false;

        if (distance < 0.01f)
            return true;

        var diff = Angle.ShortestDistance(facing, delta.ToWorldAngle());
        return Math.Abs(diff.Theta) <= ClashArc.Theta / 2;
    }

    /// <summary>
    /// Finds the closest entity in front of <paramref name="user"/> with an unresolved swing.
    /// </summary>
    private bool TryFindOpposingSwing(EntityUid user, Angle facing, [NotNullWhen(true)] out EntityUid? defender)
    {
        defender = null;
        var best = float.MaxValue;
        var coords = _transform.GetMapCoordinates(user);

        foreach (var other in _lookup.GetEntitiesInRange<ActiveSwingComponent>(coords, ClashRange))
        {
            if (other.Owner == user || other.Comp.Clashed || HasComp<ClashRollComponent>(other.Owner))
                continue;

            if (!InFrontalCone(user, facing, other.Owner, out var dist) || dist >= best)
                continue;

            best = dist;
            defender = other.Owner;
        }

        return defender != null;
    }

    /// <summary>
    /// Finds the closest damageable, living entity in front of <paramref name="user"/>.
    /// </summary>
    private EntityUid? FindHitTarget(EntityUid user, EntityUid weapon, Angle facing)
    {
        EntityUid? target = null;
        var best = float.MaxValue;
        var coords = _transform.GetMapCoordinates(user);

        foreach (var other in _lookup.GetEntitiesInRange<DamageableComponent>(coords, ClashRange))
        {
            if (other.Owner == user || other.Owner == weapon || _mobState.IsDead(other.Owner))
                continue;

            if (!InFrontalCone(user, facing, other.Owner, out var dist) || dist >= best)
                continue;

            best = dist;
            target = other.Owner;
        }

        return target;
    }

    #endregion

    #region Uncontested hit

    private void ResolveUncontestedHit(EntityUid user, ActiveSwingComponent swing)
    {
        if (TerminatingOrDeleted(user) || TerminatingOrDeleted(swing.Weapon) || _mobState.IsIncapacitated(user))
            return;

        // Weapon was dropped or swapped during the wind-up.
        if (swing.Weapon != user && GetWielder(swing.Weapon) != user)
            return;

        if (!TryComp<MeleeWeaponComponent>(swing.Weapon, out var melee))
            return;

        SwingTowards(user, swing.Weapon, melee, swing.Direction);

        var target = FindHitTarget(user, swing.Weapon, swing.Direction);
        if (target == null)
        {
            _popup.PopupEntity(Loc.GetString("limbus-clash-miss"), user, user);
            return;
        }

        var damage = _melee.GetDamage(swing.Weapon, user, melee);
        _damageable.TryChangeDamage(target.Value, damage, origin: user);

        _audio.PlayPvs(melee.HitSound ?? melee.SwingSound, target.Value);
        _popup.PopupEntity(Loc.GetString("limbus-clash-strike-lands"), target.Value, PopupType.MediumCaution);
    }

    #endregion

    #region Clash

    /// <summary>
    /// Starts a clash between <paramref name="attacker"/> (just swung) and <paramref name="defender"/> (mid wind-up).
    /// Every round is rolled now and played back over time; see <see cref="ApplyRoundResult"/> and <see cref="FinishClash"/>.
    /// </summary>
    /// <returns>False if <paramref name="defender"/> has no valid wind-up to clash with.</returns>
    public bool StartClash(EntityUid attacker, Entity<ClashWeaponComponent> attackerWeapon, EntityUid defender)
    {
        if (!TryComp<ActiveSwingComponent>(defender, out var defenderSwing) ||
            !TryComp<ClashWeaponComponent>(defenderSwing.Weapon, out var defenderWeaponComp))
            return false;

        // Consume the defender's swing so it does not also land uncontested.
        defenderSwing.Clashed = true;
        Dirty(defender, defenderSwing);

        _sanity.MarkInCombat(attacker);
        _sanity.MarkInCombat(defender);

        var attackerStats = _stances.GetEffectiveStats(attackerWeapon.Owner, attackerWeapon.Comp);
        var defenderStats = _stances.GetEffectiveStats(defenderSwing.Weapon, defenderWeaponComp);

        var attackerRounds = new List<ClashRound>();
        var defenderRounds = new List<ClashRound>();
        var attackerFinal = SimulateClash(
            attacker,
            attackerStats,
            defender,
            defenderStats,
            attackerRounds,
            defenderRounds,
            out var attackerRemaining,
            out var defenderRemaining);

        var attackerDamageCoins = new List<bool>();
        var defenderDamageCoins = new List<bool>();
        var attackerDamageBase = new DamageSpecifier();
        var attackerDamagePerCoin = new DamageSpecifier();
        var defenderDamageBase = new DamageSpecifier();
        var defenderDamagePerCoin = new DamageSpecifier();
        var damageRollCount = 0;

        if (attackerFinal != ClashOutcome.Tie)
        {
            var attackerWon = attackerFinal == ClashOutcome.Win;
            var (winner, winnerWeaponEntity, winnerStats, loser, remainingCoins) = attackerWon
                ? (attacker, attackerWeapon.Owner, attackerStats, defender, attackerRemaining)
                : (defender, defenderSwing.Weapon, defenderStats, attacker, defenderRemaining);

            var maxDamage = ResolveWeaponMaxDamage(winner, winnerWeaponEntity, winnerStats);
            CalculateClashDamageBreakdown(maxDamage, winnerStats.BasePower, winnerStats.CoinCount, out var damageBase, out var damagePerCoin);
            var damageCoins = RollDamageCoins(winner, loser, remainingCoins);
            damageRollCount = damageCoins.Count;

            if (attackerWon)
            {
                attackerDamageCoins = damageCoins;
                attackerDamageBase = damageBase;
                attackerDamagePerCoin = damagePerCoin;
            }
            else
            {
                defenderDamageCoins = damageCoins;
                defenderDamageBase = damageBase;
                defenderDamagePerCoin = damagePerCoin;
            }
        }

        var start = _timing.CurTime + ClashPreDelay;
        var resolve = start + GetClashDuration(attackerRounds) + GetDamageDuration(damageRollCount);

        AddClashRoll(
            attacker,
            defender,
            attackerWeapon.Owner,
            attackerStats,
            attackerRounds,
            attackerFinal,
            attackerDamageCoins,
            damageRollCount,
            attackerDamageBase,
            attackerDamagePerCoin,
            start,
            resolve,
            true);
        AddClashRoll(
            defender,
            attacker,
            defenderSwing.Weapon,
            defenderStats,
            defenderRounds,
            Invert(attackerFinal),
            defenderDamageCoins,
            damageRollCount,
            defenderDamageBase,
            defenderDamagePerCoin,
            start,
            resolve,
            false);

        // Impact of the blades meeting.
        SwingAt(attacker, defender);
        SwingAt(defender, attacker, flip: true);
        Spawn(ClashSparksEffect, GetMidpoint(attacker, defender));
        _audio.PlayPvs(ClashStartSound, attacker);
        KickAway(attacker, defender, ClashStartKick);
        KickAway(defender, attacker, ClashStartKick);
        _popup.PopupCoordinates(Loc.GetString("limbus-clash-start"), _transform.ToCoordinates(GetMidpoint(attacker, defender)), PopupType.LargeCaution);
        return true;
    }

    /// <summary>
    /// Rolls every round of the clash. Each round both fighters flip all remaining coins; the lower power loses a
    /// coin. Losing a round with one (or zero) coins left is a complete loss. Too many ties in a row is a draw.
    /// </summary>
    /// <returns>The final outcome from the attacker's point of view.</returns>
    private ClashOutcome SimulateClash(
        EntityUid attacker,
        EffectiveClashStats attackerStats,
        EntityUid defender,
        EffectiveClashStats defenderStats,
        List<ClashRound> attackerRounds,
        List<ClashRound> defenderRounds,
        out int attackerRemainingCoins,
        out int defenderRemainingCoins)
    {
        var attackerCoins = attackerStats.CoinCount;
        var defenderCoins = defenderStats.CoinCount;
        var ties = 0;

        for (var i = 0; i < MaxRounds; i++)
        {
            var a = RollRound(attacker, defender, attackerStats, attackerCoins);
            var d = RollRound(defender, attacker, defenderStats, defenderCoins);
            var roundMaxCoins = Math.Max(a.Coins.Count, d.Coins.Count);
            a.RoundMaxCoins = roundMaxCoins;
            d.RoundMaxCoins = roundMaxCoins;

            if (a.Power == d.Power)
            {
                a.Outcome = d.Outcome = ClashOutcome.Tie;
                attackerRounds.Add(a);
                defenderRounds.Add(d);

                if (++ties >= MaxConsecutiveTies)
                {
                    attackerRemainingCoins = attackerCoins;
                    defenderRemainingCoins = defenderCoins;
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

            // The loser loses a coin. No coin left to clash with = complete loss.
            if (attackerWon)
            {
                if (defenderCoins <= 1)
                {
                    attackerRemainingCoins = attackerCoins;
                    defenderRemainingCoins = 0;
                    return ClashOutcome.Win;
                }

                defenderCoins--;
            }
            else
            {
                if (attackerCoins <= 1)
                {
                    attackerRemainingCoins = 0;
                    defenderRemainingCoins = defenderCoins;
                    return ClashOutcome.Lose;
                }

                attackerCoins--;
            }
        }

        attackerRemainingCoins = attackerCoins;
        defenderRemainingCoins = defenderCoins;
        return ClashOutcome.Tie;
    }

    private DamageSpecifier ResolveWeaponMaxDamage(EntityUid user, EntityUid weaponEntity, EffectiveClashStats stats)
    {
        if (!stats.MaxDamage.Empty && stats.MaxDamage.AnyPositive())
            return stats.MaxDamage.Clone();

        if (TryComp<MeleeWeaponComponent>(weaponEntity, out var melee))
        {
            var meleeDamage = _melee.GetDamage(weaponEntity, user, melee);
            if (!meleeDamage.Empty && meleeDamage.AnyPositive())
                return meleeDamage;
        }

        if (_proto.TryIndex(stats.ClashDamageType, out DamageTypePrototype? damageType))
            return new DamageSpecifier(damageType, Math.Max(stats.BasePower, 1));

        return new DamageSpecifier();
    }

    private List<bool> RollDamageCoins(EntityUid winner, EntityUid loser, int remainingCoins)
    {
        var coins = new List<bool>(Math.Max(0, remainingCoins));
        if (remainingCoins <= 0)
            return coins;

        var headsChance = GetHeadsProbability(winner, loser);
        for (var i = 0; i < remainingCoins; i++)
        {
            coins.Add(_random.Prob(headsChance));
        }

        return coins;
    }

    private ClashRound RollRound(EntityUid user, EntityUid opponent, EffectiveClashStats stats, int coinCount)
    {
        var headsChance = GetHeadsProbability(user, opponent);
        var round = new ClashRound { Power = stats.BasePower };

        for (var i = 0; i < coinCount; i++)
        {
            var heads = _random.Prob(headsChance);
            round.Coins.Add(heads);
            if (heads)
                round.Power += stats.CoinPower;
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
        List<ClashRound> rounds,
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
        roll.Weapon = weaponEntity;
        roll.BasePower = stats.BasePower;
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
        roll.DamageBase = damageBase;
        roll.DamagePerCoin = damagePerCoin;
        roll.DamageBaseApplied = false;
        roll.ProcessedDamageCoins = 0;
        roll.ProcessedRounds = 0;
        roll.SoundRound = 0;
        roll.SoundCoin = 0;
        roll.SoundDamageCoin = 0;
        Dirty(uid, roll);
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

        var round = roll.Rounds[roundIndex];
        var mid = GetMidpoint(self, opponent);
        Spawn(ClashSparksEffect, mid);

        // The last round's swing is replaced by the final blow in FinishClash.
        var lastRound = roundIndex == roll.Rounds.Count - 1;

        // Alternate the arc direction each round so the exchange reads as back-and-forth strikes.
        var flip = roundIndex % 2 == 0;

        if (round.Outcome == ClashOutcome.Tie)
        {
            if (!lastRound)
            {
                SwingAt(self, opponent, flip);
                SwingAt(opponent, self, !flip);
            }

            _audio.PlayPvs(RoundTieSound, self);
            return;
        }

        var (winner, loser) = round.Outcome == ClashOutcome.Win ? (self, opponent) : (opponent, self);

        if (!lastRound)
        {
            SwingAt(winner, loser, flip);
            GuardAgainst(loser, winner, flip);
        }

        _audio.PlayPvs(CoinBreakSound, loser);
        KickAway(loser, winner, RoundLoseKick);

        // The last round's push is replaced by the complete-loss knockback in FinishClash.
        if (lastRound)
            return;

        // Loser gives ground; winner follows at the same speed to close the gap.
        var away = AwayFrom(loser, winner);
        Throw(loser, away * RoundPushDistance, RoundPushSpeed);
        Throw(winner, away * RoundPushDistance, RoundPushSpeed);
    }

    /// <summary>
    /// Advances the post-clash damage phase: deals the opening guaranteed base hit, then flips through
    /// each leftover coin as it lands. Called on the initiator.
    /// </summary>
    private void UpdateDamagePhase(EntityUid self, ClashRollComponent roll, TimeSpan curTime)
    {
        if (roll.FinalOutcome == ClashOutcome.Tie || !TryComp<ClashRollComponent>(roll.Opponent, out var opponentRoll))
            return;

        var (winner, winnerRoll, loser) = roll.FinalOutcome == ClashOutcome.Win
            ? (self, roll, roll.Opponent)
            : (roll.Opponent, opponentRoll, self);

        if (!winnerRoll.DamageBaseApplied)
        {
            winnerRoll.DamageBaseApplied = true;
            ApplyDamageBaseHit(winner, winnerRoll, loser);
        }

        while (winnerRoll.ProcessedDamageCoins < winnerRoll.DamageCoins.Count &&
               curTime >= GetDamageCoinLandTime(winnerRoll, winnerRoll.ProcessedDamageCoins))
        {
            ApplyDamageCoinHit(winner, winnerRoll, loser, winnerRoll.ProcessedDamageCoins);
            winnerRoll.ProcessedDamageCoins++;
        }
    }

    private void ApplyDamageBaseHit(EntityUid winner, ClashRollComponent winnerRoll, EntityUid loser)
    {
        if (TerminatingOrDeleted(winner) || TerminatingOrDeleted(loser) || _mobState.IsIncapacitated(winner))
            return;

        if (!winnerRoll.DamageBase.AnyPositive())
            return;

        SwingAt(winner, loser, flip: false, roll: winnerRoll);
        ApplyDamageStrike(winner, winnerRoll, loser, winnerRoll.DamageBase, DamageBaseHitKick);
    }

    private void ApplyDamageCoinHit(EntityUid winner, ClashRollComponent winnerRoll, EntityUid loser, int coinIndex)
    {
        if (TerminatingOrDeleted(winner) || TerminatingOrDeleted(loser) || _mobState.IsIncapacitated(winner))
            return;

        var flip = coinIndex % 2 == 1;
        SwingAt(winner, loser, flip, roll: winnerRoll);

        if (winnerRoll.DamageCoins[coinIndex])
        {
            ApplyDamageStrike(winner, winnerRoll, loser, winnerRoll.DamagePerCoin, DamageCoinHitKick);
            return;
        }

        var glanceSound = TryGetClashWeapon(winner, winnerRoll, out _, out var melee) ? melee.SwingSound : null;
        _audio.PlayPvs(glanceSound ?? RoundTieSound, loser);
    }

    private void ApplyDamageStrike(
        EntityUid winner,
        ClashRollComponent winnerRoll,
        EntityUid loser,
        DamageSpecifier damage,
        float kickStrength)
    {
        if (damage.AnyPositive())
            _damageable.TryChangeDamage(loser, damage, origin: winner);

        if (TryGetClashWeapon(winner, winnerRoll, out _, out var winnerMelee))
            _audio.PlayPvs(winnerMelee.HitSound ?? ClashStartSound, loser);

        Spawn(ClashSparksEffect, _transform.GetMapCoordinates(loser));
        KickAway(loser, winner, kickStrength);
    }

    /// <summary>
    /// Applies the clash result after all rounds and any post-clash damage rolls finish:
    /// on a win/loss, applies stagger, knockback, damage summary popups, and SP change;
    /// on a draw, knocks both fighters back.
    /// </summary>
    private void FinishClash(Entity<ClashRollComponent> ent)
    {
        var self = ent.Owner;
        var roll = ent.Comp;
        var opponent = roll.Opponent;

        TryComp<ClashRollComponent>(opponent, out var opponentRoll);
        RemComp<ClashRollComponent>(self);
        if (opponentRoll != null)
            RemComp<ClashRollComponent>(opponent);

        if (TerminatingOrDeleted(self) || TerminatingOrDeleted(opponent) || opponentRoll == null ||
            roll.Rounds.Count == 0 || opponentRoll.Rounds.Count == 0)
            return;

        _sanity.MarkInCombat(self);
        _sanity.MarkInCombat(opponent);

        if (roll.FinalOutcome == ClashOutcome.Tie)
        {
            var selfPower = roll.Rounds[^1].Power;
            var opponentPower = opponentRoll.Rounds[^1].Power;

            SwingAt(self, opponent, roll: roll);
            SwingAt(opponent, self, flip: true, roll: opponentRoll);
            Spawn(ClashSparksEffect, GetMidpoint(self, opponent));
            _audio.PlayPvs(ClashTieSound, self);
            _popup.PopupEntity(Loc.GetString("limbus-clash-tie", ("roll", selfPower)), self, PopupType.Medium);
            _popup.PopupEntity(Loc.GetString("limbus-clash-tie", ("roll", opponentPower)), opponent, PopupType.Medium);
            Knockback(self, opponent);
            Knockback(opponent, self);
            KickAway(self, opponent, ClashTieKick);
            KickAway(opponent, self, ClashTieKick);
            return;
        }

        var selfWon = roll.FinalOutcome == ClashOutcome.Win;
        var (winner, winnerRoll, loser) = selfWon
            ? (self, roll, opponent)
            : (opponent, opponentRoll, self);

        var totalDamage = GetTotalDamage(winnerRoll).ToString("0.#", CultureInfo.InvariantCulture);
        _popup.PopupEntity(Loc.GetString("city-clash-win-damage", ("damage", totalDamage)), winner, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("city-clash-lose-damage", ("damage", totalDamage)), loser, PopupType.LargeCaution);

        _movementMod.TryUpdateMovementSpeedModDuration(loser, StaggerStatusEffect, StaggerDuration, StaggerSpeedModifier);
        Knockback(loser, winner);
        KickAway(loser, winner, ClashLoseKick);

        var winGain = _random.Next(MinClashSpChange, MaxClashSpChange + 1);
        var loseDrain = _random.Next(MinClashSpChange, MaxClashSpChange + 1);
        _sanity.AdjustSanity(winner, winGain);
        _sanity.AdjustSanity(loser, -loseDrain);
    }

    public float GetHeadsProbability(EntityUid user, EntityUid opponent)
    {
        return _sanity.GetHeadsProbability(user, opponent);
    }

    #endregion

    #region Effects

    private bool TryGetClashWeapon(
        EntityUid user,
        ClashRollComponent? roll,
        out EntityUid weapon,
        [NotNullWhen(true)] out MeleeWeaponComponent? melee)
    {
        if (roll != null &&
            roll.Weapon.IsValid() &&
            !TerminatingOrDeleted(roll.Weapon) &&
            TryComp(roll.Weapon, out melee))
        {
            weapon = roll.Weapon;
            return true;
        }

        return _melee.TryGetWeapon(user, out weapon, out melee);
    }

    /// <summary>
    /// Plays the vanilla melee swing (user lunge + weapon arc) from <paramref name="user"/> towards <paramref name="target"/>,
    /// using the weapon from the active clash (or whatever melee weapon they currently wield).
    /// </summary>
    private void SwingAt(EntityUid user, EntityUid target, bool flip = false, ClashRollComponent? roll = null)
    {
        if (TerminatingOrDeleted(user))
            return;

        roll ??= CompOrNull<ClashRollComponent>(user);
        if (!TryGetClashWeapon(user, roll, out var weapon, out var melee))
            return;

        var dir = -AwayFrom(user, target);
        SwingTowards(user, weapon, melee, dir.ToWorldAngle(), flip);
    }

    /// <summary>
    /// Plays the vanilla melee swing (user lunge + weapon arc) in world direction <paramref name="direction"/>.
    /// Vanilla never plays it for clash weapons because their <see cref="Content.Shared.Weapons.Melee.Events.AttemptMeleeEvent"/>
    /// is cancelled, so the server sends it to every client, including the swinger.
    /// </summary>
    private void SwingTowards(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee, Angle direction, bool flip = false)
    {
        if (!TryComp(user, out TransformComponent? xform))
            return;

        // Same conversion as SharedMeleeWeaponSystem.DoLungeAnimation: world point -> user-local lunge offset,
        // drawn just short of the reach so it doesn't look like it connects when it doesn't.
        const float bufferLength = 0.2f;
        var worldTarget = _transform.GetWorldPosition(xform) + direction.ToWorldVec() * (ClashRange - bufferLength);
        var localPos = Vector2.Transform(worldTarget, _transform.GetInvWorldMatrix(xform));
        localPos = xform.LocalRotation.RotateVec(localPos);

        if (localPos.LengthSquared() <= 0f)
            return;

        var arc = flip ? -melee.Angle : melee.Angle;
        _melee.DoLunge(user, weapon, arc, localPos, melee.WideAnimation, predicted: false);
    }

    /// <summary>
    /// Tells clients to display the defender holding their blade in a guarding stance facing <paramref name="attacker"/>.
    /// </summary>
    private void GuardAgainst(EntityUid defender, EntityUid attacker, bool flip, ClashRollComponent? roll = null)
    {
        if (TerminatingOrDeleted(defender))
            return;

        roll ??= CompOrNull<ClashRollComponent>(defender);
        if (!TryGetClashWeapon(defender, roll, out var weapon, out _))
            return;

        var dir = -AwayFrom(defender, attacker);
        var duration = (float) Math.Max(0.2, Math.Min(RoundResultHold.TotalSeconds - 0.05, 0.70));
        RaiseNetworkEvent(
            new ClashGuardEvent(GetNetEntity(defender), GetNetEntity(weapon), dir.ToWorldAngle(), flip, duration),
            Filter.Pvs(defender, entityManager: EntityManager));
    }

    private MapCoordinates GetMidpoint(EntityUid a, EntityUid b)
    {
        var posA = _transform.GetMapCoordinates(a);
        var posB = _transform.GetMapCoordinates(b);
        return posA.MapId == posB.MapId ? new MapCoordinates((posA.Position + posB.Position) / 2, posA.MapId) : posA;
    }

    private Vector2 AwayFrom(EntityUid target, EntityUid source)
    {
        var dir = _transform.GetWorldPosition(target) - _transform.GetWorldPosition(source);
        if (dir.LengthSquared() < 0.0001f)
            dir = _random.NextAngle().ToVec();

        return Vector2.Normalize(dir);
    }

    private void KickAway(EntityUid target, EntityUid source, float strength)
    {
        _recoil.KickCamera(target, AwayFrom(target, source) * strength);
    }

    private void Knockback(EntityUid target, EntityUid source)
    {
        Throw(target, AwayFrom(target, source) * KnockbackDistance, KnockbackSpeed);
    }

    private void Throw(EntityUid target, Vector2 offset, float speed)
    {
        _throwing.TryThrow(target, offset, speed, null,
            pushbackRatio: 0f, recoil: false, animated: false, playSound: false, doSpin: false);
    }

    #endregion
}
