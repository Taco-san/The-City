using System.Numerics;
using Content.Shared._City.Combat.Clash;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Map;

namespace Content.Server._City.Combat.Clash;

public sealed partial class ClashSystem
{
    // Multi-fighter assist & counterplay constants.
    public const float ClashFullDeflectDistance = 0.5f;
    public const float ClashFullDeflectSpeed = 4f;
    public const float AssistSideOffset = 0.75f;
    public const float AssistForwardOffset = 0.15f;
    public const float AssistMoveSpeed = 6f;
    public const float MaxAssistMoveDistance = 2.5f;

    private readonly List<EntityUid> _expiredGrit = new();

    private readonly record struct AssisterSnapshot(
        EntityUid Assister,
        EntityUid Weapon,
        ClashAssistStats Stats);

    private readonly record struct ClashAssisterChange(
        EntityUid Assister,
        bool InitiatorSide,
        bool Joined,
        int JoinedBonusCoins = 0);

    #region Lifecycle & Grit

    private void InitializeAssist()
    {
        SubscribeLocalEvent<ClashAssistComponent, EntityTerminatingEvent>(OnAssisterTerminating);
        SubscribeLocalEvent<ClashRollComponent, EntityTerminatingEvent>(OnClashRollTerminating);
    }

    private void OnAssisterTerminating(Entity<ClashAssistComponent> ent, ref EntityTerminatingEvent args)
    {
        if (TryComp<ClashRollComponent>(ent.Comp.PrimaryAlly, out var primaryRoll) &&
            primaryRoll.Assisters.Remove(ent.Owner))
        {
            Dirty(ent.Comp.PrimaryAlly, primaryRoll);
        }
    }

    private void OnClashRollTerminating(Entity<ClashRollComponent> ent, ref EntityTerminatingEvent args)
    {
        foreach (var assister in ent.Comp.Assisters)
        {
            if (!TerminatingOrDeleted(assister))
                RemComp<ClashAssistComponent>(assister);
        }

        ent.Comp.Assisters.Clear();
    }

    private void UpdateGrit(TimeSpan curTime)
    {
        _expiredGrit.Clear();
        var query = EntityQueryEnumerator<ClashGritComponent>();
        while (query.MoveNext(out var uid, out var grit))
        {
            if (_mobState.IsDead(uid))
            {
                _expiredGrit.Add(uid);
                continue;
            }

            if (curTime >= grit.ExpiresAt && !HasComp<ClashRollComponent>(uid) && !HasComp<ClashAssistComponent>(uid))
                _expiredGrit.Add(uid);
        }

        foreach (var uid in _expiredGrit)
        {
            RemComp<ClashGritComponent>(uid);
        }
    }

    private int GetGritBonus(EntityUid uid)
    {
        if (!TryComp<ClashGritComponent>(uid, out var grit) || _mobState.IsDead(uid))
            return 0;

        if (_timing.CurTime >= grit.ExpiresAt && !HasComp<ClashRollComponent>(uid))
            return 0;

        return grit.BonusBasePower;
    }

    private int GrantOutnumberedGrit(EntityUid winner, int overcomeCount)
    {
        var bonus = Math.Max(1, overcomeCount) * OutnumberedGritPerAssister;
        var grit = EnsureComp<ClashGritComponent>(winner);
        grit.BonusBasePower = Math.Max(grit.BonusBasePower, bonus);
        grit.ExpiresAt = _timing.CurTime + OutnumberedGritDuration;
        Dirty(winner, grit);
        return grit.BonusBasePower;
    }

    #endregion

    #region Joining & Positioning

    private void DeflectClashFull(EntityUid attacker, EntityUid target)
    {
        Throw(attacker, AwayFrom(attacker, target) * ClashFullDeflectDistance, ClashFullDeflectSpeed);
        KickAway(attacker, target, ClashStartKick);
        Spawn(ClashSparksEffect, GetMidpoint(attacker, target));
        _audio.PlayPvs(RoundTieSound, attacker);
        _popup.PopupEntity(Loc.GetString("city-clash-full"), attacker, PopupType.MediumCaution);
    }

    /// <summary>
    /// Pulls <paramref name="assister"/> into an active clash against <paramref name="target"/>,
    /// or deflects their swing with "Clash Full!" if the pool is capped or the clash is already resolving damage.
    /// </summary>
    private void TryJoinClash(EntityUid assister, Entity<ClashWeaponComponent> weapon, EntityUid target)
    {
        if (TerminatingOrDeleted(assister) ||
            TerminatingOrDeleted(target) ||
            _mobState.IsIncapacitated(assister) ||
            HasComp<ClashRollComponent>(assister) ||
            HasComp<ClashAssistComponent>(assister))
        {
            return;
        }

        var targetPrimary = TryComp<ClashAssistComponent>(target, out var targetAssist)
            ? targetAssist.PrimaryAlly
            : target;

        if (!TryComp<ClashRollComponent>(targetPrimary, out var targetRoll) ||
            TerminatingOrDeleted(targetPrimary) ||
            !TryComp<ClashRollComponent>(targetRoll.Opponent, out var allyRoll) ||
            TerminatingOrDeleted(targetRoll.Opponent))
        {
            DeflectClashFull(assister, target);
            return;
        }

        var allyPrimary = targetRoll.Opponent;
        if (assister == allyPrimary ||
            assister == targetPrimary ||
            allyRoll.Assisters.Contains(assister) ||
            targetRoll.Assisters.Contains(assister))
        {
            return;
        }

        // Align with same-faction / allied fighters by default unless friendly duels are enabled.
        if (!IsFriendlyDuelEnabled(assister))
        {
            var alliedWithTarget = _factions.AreAllied(assister, targetPrimary);
            var alliedWithOpponent = _factions.AreAllied(assister, allyPrimary);

            if (alliedWithTarget && alliedWithOpponent)
            {
                _popup.PopupEntity(Loc.GetString("city-clash-ally-protected"), assister, assister);
                return;
            }

            if (alliedWithTarget)
            {
                (allyPrimary, targetPrimary) = (targetPrimary, allyPrimary);
                (allyRoll, targetRoll) = (targetRoll, allyRoll);
            }
        }

        var (initiator, initiatorRoll, responder, responderRoll) = allyRoll.Initiator
            ? (allyPrimary, allyRoll, targetPrimary, targetRoll)
            : (targetPrimary, targetRoll, allyPrimary, allyRoll);

        var curTime = _timing.CurTime;
        PruneInvalidAssisters(initiatorRoll);
        PruneInvalidAssisters(responderRoll);

        if (initiatorRoll.Rounds.Count == 0 ||
            IsInDamagePhase(initiatorRoll, curTime) ||
            curTime >= GetRoundDecideTime(initiatorRoll, initiatorRoll.Rounds.Count - 1))
        {
            DeflectClashFull(assister, targetPrimary);
            return;
        }

        if (allyRoll.Assisters.Count == 0 &&
            targetRoll.Assisters.Count > 0 &&
            TryInterceptWithAssister(
                assister,
                weapon,
                initiator,
                initiatorRoll,
                responder,
                responderRoll,
                targetPrimary,
                targetRoll,
                curTime))
        {
            return;
        }

        if (allyRoll.Assisters.Count >= MaxAssistersPerSide)
        {
            DeflectClashFull(assister, targetPrimary);
            return;
        }

        var allyCoords = _transform.GetMapCoordinates(allyPrimary);
        var targetCoords = _transform.GetMapCoordinates(targetPrimary);
        var assisterCoords = _transform.GetMapCoordinates(assister);

        var assisterStats = _stances.GetEffectiveStats(weapon.Owner, weapon.Comp);
        var assistStats = assisterStats.Assist;
        var isFlanking = IsFlankingTarget(assisterCoords, allyCoords, targetCoords);
        var bonusCoins = Math.Max(0, assistStats.CoinCount);
        var totalEnemyPenalty = assistStats.EnemyPowerPenalty + (isFlanking ? assistStats.FlankEnemyPowerPenalty : 0);

        var assist = EnsureComp<ClashAssistComponent>(assister);
        assist.PrimaryAlly = allyPrimary;
        assist.Weapon = weapon.Owner;
        assist.BasePower = assistStats.BasePower;
        assist.CoinPower = assistStats.CoinPower;
        assist.CoinCount = bonusCoins;
        assist.EnemyPowerPenalty = totalEnemyPenalty;
        assist.IsFlanking = isFlanking;
        assist.Stats = assistStats;
        Dirty(assister, assist);

        allyRoll.Assisters.Add(assister);
        _sanity.MarkInCombat(assister);
        MoveAssisterNearAlly(assister, assisterCoords, allyCoords, targetCoords, allyRoll);
        FaceTarget(assister, targetPrimary);

        if (TryComp<MeleeWeaponComponent>(weapon.Owner, out var assisterMelee))
        {
            var dir = -AwayFrom(assister, targetPrimary);
            SwingTowards(assister, weapon.Owner, assisterMelee, dir.ToWorldAngle());
        }

        Spawn(ClashSparksEffect, GetMidpoint(assister, targetPrimary));
        _audio.PlayPvs(ClashStartSound, assister);
        KickAway(assister, targetPrimary, ClashStartKick);

        var joinKey = isFlanking && assistStats.FlankEnemyPowerPenalty > 0
            ? "city-clash-assist-flank"
            : "city-clash-assist-join";
        _popup.PopupEntity(Loc.GetString(joinKey), assister, PopupType.MediumCaution);

        RecalculateActiveClash(
            initiator,
            initiatorRoll,
            responder,
            responderRoll,
            curTime,
            new ClashAssisterChange(
                assister,
                InitiatorSide: allyPrimary == initiator,
                Joined: true,
                JoinedBonusCoins: bonusCoins));
    }

    private void MoveAssisterNearAlly(
        EntityUid assister,
        MapCoordinates assisterCoords,
        MapCoordinates allyCoords,
        MapCoordinates targetCoords,
        ClashRollComponent allyRoll)
    {
        if (allyCoords.MapId != targetCoords.MapId || allyCoords.MapId != assisterCoords.MapId)
            return;

        var toTarget = targetCoords.Position - allyCoords.Position;
        var forward = toTarget.LengthSquared() >= 0.0001f
            ? Vector2.Normalize(toTarget)
            : new Vector2(0f, -1f);
        var perp = new Vector2(-forward.Y, forward.X);

        float side;
        if (allyRoll.Assisters.Count > 1 &&
            allyRoll.Assisters[0] != assister &&
            !TerminatingOrDeleted(allyRoll.Assisters[0]))
        {
            var firstPos = _transform.GetMapCoordinates(allyRoll.Assisters[0]).Position;
            side = Vector2.Dot(firstPos - allyCoords.Position, perp) >= 0f ? -1f : 1f;
        }
        else
        {
            side = Vector2.Dot(assisterCoords.Position - allyCoords.Position, perp) >= 0f ? 1f : -1f;
        }

        var desiredPos = allyCoords.Position + perp * (side * AssistSideOffset) + forward * AssistForwardOffset;
        var delta = desiredPos - assisterCoords.Position;
        var dist = delta.Length();
        if (dist <= 0.15f)
            return;

        var dir = delta / dist;
        var clampedDist = GetUnobstructedDistance(
            assister,
            assisterCoords.Position,
            dir,
            MathF.Min(dist, MaxAssistMoveDistance),
            assisterCoords.MapId);
        if (clampedDist <= 0.05f)
            return;

        SlideToOffset(assister, dir * clampedDist, AssistMoveSpeed);
    }

    private static bool IsFlankingTarget(MapCoordinates assisterPos, MapCoordinates allyPos, MapCoordinates targetPos)
    {
        if (targetPos.MapId != allyPos.MapId || targetPos.MapId != assisterPos.MapId)
            return false;

        var toAlly = allyPos.Position - targetPos.Position;
        var toAssister = assisterPos.Position - targetPos.Position;
        if (toAlly.LengthSquared() < 0.0001f || toAssister.LengthSquared() < 0.0001f)
            return false;

        var diff = Math.Abs(Angle.ShortestDistance(toAlly.ToWorldAngle(), toAssister.ToWorldAngle()).Theta);
        return diff > FlankAngleThreshold.Theta;
    }

    private void PruneInvalidAssisters(ClashRollComponent roll)
    {
        for (var i = roll.Assisters.Count - 1; i >= 0; i--)
        {
            var uid = roll.Assisters[i];
            if (TerminatingOrDeleted(uid) || !HasComp<ClashAssistComponent>(uid))
                roll.Assisters.RemoveAt(i);
        }
    }

    private TeamClashContext BuildTeamContext(
        EntityUid primary,
        ClashRollComponent ownRoll,
        ClashRollComponent oppRoll)
    {
        var basePower = ownRoll.PrimaryStats.BasePower;
        var coinPower = ownRoll.PrimaryStats.CoinPower;
        var assistCoinOwners = new List<EntityUid>();

        foreach (var assister in ownRoll.Assisters)
        {
            if (!TryComp<ClashAssistComponent>(assister, out var assist))
                continue;

            basePower += assist.BasePower;
            coinPower += assist.CoinPower;
            AppendCoinOwners(assistCoinOwners, assister, assist.CoinCount);
        }

        var enemyPenalty = 0;
        foreach (var oppAssister in oppRoll.Assisters)
        {
            if (!TryComp<ClashAssistComponent>(oppAssister, out var oppAssist))
                continue;

            enemyPenalty += oppAssist.EnemyPowerPenalty;
        }

        // Outnumbered Grit only applies after winning an outnumbered clash (carried via ClashGritComponent).
        var grit = GetGritBonus(primary);
        var effectiveBase = Math.Max(0, basePower + grit - enemyPenalty);
        var effectiveCoinPower = Math.Max(0, coinPower);

        ownRoll.BasePower = effectiveBase;
        ownRoll.CoinPower = effectiveCoinPower;
        ownRoll.OutnumberedGritBonus = grit;
        ownRoll.EnemyPowerPenalty = enemyPenalty;

        return new TeamClashContext(primary, effectiveBase, effectiveCoinPower, assistCoinOwners);
    }

    private EntityUid PickRoundActor(EntityUid primary, ClashRollComponent? roll)
    {
        if (roll == null || roll.Assisters.Count == 0)
            return primary;

        var validCount = 1;
        foreach (var assister in roll.Assisters)
        {
            if (!TerminatingOrDeleted(assister) && !_mobState.IsIncapacitated(assister))
                validCount++;
        }

        var pick = _random.Next(validCount);
        if (pick == 0)
            return primary;

        var index = 1;
        foreach (var assister in roll.Assisters)
        {
            if (TerminatingOrDeleted(assister) || _mobState.IsIncapacitated(assister))
                continue;

            if (index == pick)
                return assister;

            index++;
        }

        return primary;
    }

    #endregion

    #region Mid-Clash Recalculation

    private void RecalculateActiveClash(
        EntityUid initiator,
        ClashRollComponent initiatorRoll,
        EntityUid responder,
        ClashRollComponent responderRoll,
        TimeSpan curTime,
        ClashAssisterChange change)
    {
        PruneInvalidAssisters(initiatorRoll);
        PruneInvalidAssisters(responderRoll);
        var initCtx = BuildTeamContext(initiator, initiatorRoll, responderRoll);
        var respCtx = BuildTeamContext(responder, responderRoll, initiatorRoll);

        List<EntityUid> initRemainingOwners;
        List<EntityUid> respRemainingOwners;
        ClashOutcome initFinal;

        if (curTime < initiatorRoll.StartTime)
        {
            var initOwners = CreatePrimaryCoinOwners(initiator, initiatorRoll.PrimaryStats.CoinCount);
            initOwners.AddRange(initCtx.AssistCoinOwners);

            var respOwners = CreatePrimaryCoinOwners(responder, responderRoll.PrimaryStats.CoinCount);
            respOwners.AddRange(respCtx.AssistCoinOwners);

            initiatorRoll.StartCoins = initOwners.Count;
            responderRoll.StartCoins = respOwners.Count;
            initiatorRoll.Rounds.Clear();
            responderRoll.Rounds.Clear();
            initiatorRoll.CoinOwnersAfterRound.Clear();
            responderRoll.CoinOwnersAfterRound.Clear();

            initFinal = SimulateClashFromState(
                initCtx,
                respCtx,
                initOwners,
                respOwners,
                initialTies: 0,
                initiatorRoll.Rounds,
                responderRoll.Rounds,
                initiatorRoll.CoinOwnersAfterRound,
                responderRoll.CoinOwnersAfterRound,
                out initRemainingOwners,
                out respRemainingOwners);

            initiatorRoll.ProcessedRounds = 0;
            initiatorRoll.SoundRound = 0;
            initiatorRoll.SoundCoin = 0;
            initiatorRoll.SoundDamageCoin = 0;
            responderRoll.SoundRound = 0;
            responderRoll.SoundCoin = 0;
            responderRoll.SoundDamageCoin = 0;
        }
        else
        {
            var currentRound = Math.Clamp(GetCurrentRound(initiatorRoll, curTime), 0, initiatorRoll.Rounds.Count - 1);
            var keepCount = currentRound + 1;

            Truncate(initiatorRoll.Rounds, keepCount);
            Truncate(responderRoll.Rounds, keepCount);
            Truncate(initiatorRoll.CoinOwnersAfterRound, keepCount);
            Truncate(responderRoll.CoinOwnersAfterRound, keepCount);

            var targetAfter = change.InitiatorSide
                ? initiatorRoll.CoinOwnersAfterRound[currentRound]
                : responderRoll.CoinOwnersAfterRound[currentRound];
            if (change.Joined)
            {
                if (change.JoinedBonusCoins > 0)
                    AppendCoinOwners(targetAfter, change.Assister, change.JoinedBonusCoins);
            }
            else
            {
                targetAfter.RemoveAll(owner => owner == change.Assister);
            }

            initiatorRoll.StartCoins = Math.Max(initiatorRoll.StartCoins, initiatorRoll.CoinOwnersAfterRound[currentRound].Count);
            responderRoll.StartCoins = Math.Max(responderRoll.StartCoins, responderRoll.CoinOwnersAfterRound[currentRound].Count);

            initRemainingOwners = new List<EntityUid>(initiatorRoll.CoinOwnersAfterRound[currentRound]);
            respRemainingOwners = new List<EntityUid>(responderRoll.CoinOwnersAfterRound[currentRound]);

            var ties = 0;
            for (var k = currentRound; k >= 0; k--)
            {
                if (initiatorRoll.Rounds[k].Outcome != ClashOutcome.Tie)
                    break;
                ties++;
            }

            if (initRemainingOwners.Count == 0 && respRemainingOwners.Count == 0)
            {
                initFinal = ClashOutcome.Tie;
            }
            else if (initRemainingOwners.Count == 0)
            {
                initFinal = ClashOutcome.Lose;
            }
            else if (respRemainingOwners.Count == 0)
            {
                initFinal = ClashOutcome.Win;
            }
            else if (ties >= MaxConsecutiveTies)
            {
                initFinal = ClashOutcome.Tie;
            }
            else
            {
                initFinal = SimulateClashFromState(
                    initCtx,
                    respCtx,
                    initRemainingOwners,
                    respRemainingOwners,
                    ties,
                    initiatorRoll.Rounds,
                    responderRoll.Rounds,
                    initiatorRoll.CoinOwnersAfterRound,
                    responderRoll.CoinOwnersAfterRound,
                    out initRemainingOwners,
                    out respRemainingOwners);
            }
        }

        var dmg = ComputeDamagePhaseData(
            initiator,
            initiatorRoll.Weapon,
            initiatorRoll.PrimaryStats,
            responder,
            responderRoll.Weapon,
            responderRoll.PrimaryStats,
            initFinal,
            initRemainingOwners,
            respRemainingOwners);

        var resolve = initiatorRoll.StartTime + GetClashDuration(initiatorRoll.Rounds) + GetDamageDuration(dmg.RollCount);

        ApplyUpdatedRollOutcome(
            initiatorRoll,
            initFinal,
            dmg.AttackerCoins,
            dmg.RollCount,
            dmg.AttackerBase,
            dmg.AttackerPerCoin,
            resolve);
        ApplyUpdatedRollOutcome(
            responderRoll,
            Invert(initFinal),
            dmg.DefenderCoins,
            dmg.RollCount,
            dmg.DefenderBase,
            dmg.DefenderPerCoin,
            resolve);

        Dirty(initiator, initiatorRoll);
        Dirty(responder, responderRoll);
    }

    private static void Truncate<T>(List<T> list, int count)
    {
        if (list.Count > count)
            list.RemoveRange(count, list.Count - count);
    }

    private static void AppendCoinOwners(List<EntityUid> target, EntityUid owner, int count)
    {
        for (var i = 0; i < count; i++)
            target.Add(owner);
    }

    #endregion

    #region Resolution & Synergies

    private void ApplyOutnumberedCounterDamage(
        EntityUid winner,
        ClashRollComponent winnerRoll,
        EntityUid loser,
        DamageSpecifier damage,
        float kickStrength,
        bool flip)
    {
        if (!TryComp<ClashRollComponent>(loser, out var loserRoll) ||
            winnerRoll.Assisters.Count >= loserRoll.Assisters.Count)
            return;

        foreach (var loserAssister in loserRoll.Assisters)
        {
            if (TerminatingOrDeleted(loserAssister) || _mobState.IsDead(loserAssister))
                continue;

            SwingAt(winner, loserAssister, flip, roll: winnerRoll);
            ApplyDamageStrike(winner, winnerRoll, loserAssister, damage, kickStrength);
        }
    }

    private void ApplyWinnerAssisterEffects(
        EntityUid winner,
        EntityUid loser,
        List<AssisterSnapshot> winnerAssisters,
        ref TimeSpan extraStagger,
        ref float staggerSpeedMod)
    {
        var cleaveRadius = 0f;

        foreach (var entry in winnerAssisters)
        {
            if (TerminatingOrDeleted(entry.Assister) || _mobState.IsDead(entry.Assister))
                continue;

            _sanity.MarkInCombat(entry.Assister);

            if (entry.Stats.WinBonusDamageScale > 0f)
                ApplyAssisterBonusStrike(entry.Assister, entry.Weapon, loser, entry.Stats.WinBonusDamageScale, flip: false);

            if (entry.Stats.WinEnemySpDrain > 0)
                _sanity.AdjustSanity(loser, -entry.Stats.WinEnemySpDrain);

            if (entry.Stats.WinExtraStaggerDuration > TimeSpan.Zero)
                extraStagger += entry.Stats.WinExtraStaggerDuration;

            if (entry.Stats.WinStaggerSpeedModifier is { } customMod)
                staggerSpeedMod = Math.Min(staggerSpeedMod, customMod);

            if (entry.Stats.WinCleaveKnockbackRadius > cleaveRadius)
                cleaveRadius = entry.Stats.WinCleaveKnockbackRadius;
        }

        if (cleaveRadius <= 0f)
            return;

        var loserCoords = _transform.GetMapCoordinates(loser);
        foreach (var nearby in _lookup.GetEntitiesInRange<DamageableComponent>(loserCoords, cleaveRadius))
        {
            if (nearby.Owner == winner ||
                nearby.Owner == loser ||
                ContainsAssister(winnerAssisters, nearby.Owner) ||
                _mobState.IsDead(nearby.Owner))
            {
                continue;
            }

            Knockback(nearby.Owner, loser);
            KickAway(nearby.Owner, loser, RoundLoseKick);
        }
    }

    private static bool ContainsAssister(List<AssisterSnapshot> assisters, EntityUid uid)
    {
        for (var i = 0; i < assisters.Count; i++)
        {
            if (assisters[i].Assister == uid)
                return true;
        }

        return false;
    }

    private void ApplyOutnumberedWinEffects(
        EntityUid winner,
        int winnerAssisterCount,
        List<AssisterSnapshot> loserAssisters)
    {
        var overcomeCount = loserAssisters.Count - winnerAssisterCount;
        var gritBonus = GrantOutnumberedGrit(winner, overcomeCount);
        _sanity.AdjustSanity(winner, OutnumberedWinSpGain);
        _popup.PopupEntity(Loc.GetString("city-clash-outnumbered-win", ("grit", gritBonus)), winner, PopupType.Medium);

        foreach (var entry in loserAssisters)
        {
            if (TerminatingOrDeleted(entry.Assister))
                continue;

            _sanity.MarkInCombat(entry.Assister);
            _movementMod.TryUpdateMovementSpeedModDuration(entry.Assister, StaggerStatusEffect, StaggerDuration, StaggerSpeedModifier);
            Knockback(entry.Assister, winner);
            KickAway(entry.Assister, winner, ClashLoseKick);
            var assisterDrain = _random.Next(MinClashSpChange, MaxClashSpChange + 1);
            _sanity.AdjustSanity(entry.Assister, -assisterDrain);
        }
    }

    private List<AssisterSnapshot> SnapshotAndRemoveAssisters(List<EntityUid> assisters)
    {
        var result = new List<AssisterSnapshot>(assisters.Count);

        foreach (var assister in assisters)
        {
            if (TerminatingOrDeleted(assister))
                continue;

            if (TryComp<ClashAssistComponent>(assister, out var assistComp))
            {
                result.Add(new AssisterSnapshot(
                    assister,
                    assistComp.Weapon,
                    assistComp.Stats));
                RemComp<ClashAssistComponent>(assister);
            }
        }

        assisters.Clear();
        return result;
    }

    private void ApplyAssisterBonusStrike(
        EntityUid assister,
        EntityUid assistWeapon,
        EntityUid loser,
        float damageScale,
        bool flip)
    {
        if (TerminatingOrDeleted(assister) || TerminatingOrDeleted(loser) || _mobState.IsIncapacitated(assister))
            return;

        if (!TerminatingOrDeleted(assistWeapon) && TryComp<ClashWeaponComponent>(assistWeapon, out var assistWeaponComp))
        {
            var stats = _stances.GetEffectiveStats(assistWeapon, assistWeaponComp);
            var maxDamage = ResolveWeaponMaxDamage(assister, assistWeapon, stats);
            var bonusDamage = maxDamage * damageScale;
            if (bonusDamage.AnyPositive())
                _damageable.TryChangeDamage(loser, bonusDamage, origin: assister);

            _cityStatusEffects.RaiseStatusEffectClashHit(loser, assister, isClashLoss: true);

            if (TryComp<MeleeWeaponComponent>(assistWeapon, out var assistMelee))
            {
                var dir = -AwayFrom(assister, loser);
                SwingTowards(assister, assistWeapon, assistMelee, dir.ToWorldAngle(), flip);
                _audio.PlayPvs(assistMelee.HitSound ?? ClashStartSound, loser);
            }
        }
        else
        {
            SwingAt(assister, loser, flip);
            _audio.PlayPvs(ClashStartSound, loser);
        }

        Spawn(ClashSparksEffect, _transform.GetMapCoordinates(loser));
        KickAway(loser, assister, DamageCoinHitKick);
    }

    #endregion
}
