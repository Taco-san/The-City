using System.Numerics;
using Content.Shared._City.Combat;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;

namespace Content.Server._City.Combat;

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
        float WinBonusDamageScale,
        int WinEnemySpDrain,
        TimeSpan WinExtraStaggerDuration,
        float? WinStaggerSpeedModifier,
        float WinCleaveKnockbackRadius);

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
        if (TerminatingOrDeleted(assister) || TerminatingOrDeleted(target) || _mobState.IsIncapacitated(assister))
            return;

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

        var (initiator, initiatorRoll, responder, responderRoll) = allyRoll.Initiator
            ? (allyPrimary, allyRoll, targetPrimary, targetRoll)
            : (targetPrimary, targetRoll, allyPrimary, allyRoll);

        var curTime = _timing.CurTime;
        if (allyRoll.Assisters.Count >= MaxAssistersPerSide ||
            initiatorRoll.Rounds.Count == 0 ||
            IsInDamagePhase(initiatorRoll, curTime) ||
            curTime >= GetRoundDecideTime(initiatorRoll, initiatorRoll.Rounds.Count - 1))
        {
            DeflectClashFull(assister, targetPrimary);
            return;
        }

        var assisterStats = _stances.GetEffectiveStats(weapon.Owner, weapon.Comp);
        var assistStats = assisterStats.Assist;
        var isFlanking = IsFlankingTarget(assister, allyPrimary, targetPrimary);
        var bonusCoins = Math.Max(0, assistStats.CoinCount);
        var totalEnemyPenalty = assistStats.EnemyPowerPenalty + (isFlanking ? assistStats.FlankEnemyPowerPenalty : 0);

        var assist = EnsureComp<ClashAssistComponent>(assister);
        assist.PrimaryAlly = allyPrimary;
        assist.Target = targetPrimary;
        assist.Weapon = weapon.Owner;
        assist.BasePower = assistStats.BasePower;
        assist.CoinPower = assistStats.CoinPower;
        assist.CoinCount = bonusCoins;
        assist.EnemyPowerPenalty = totalEnemyPenalty;
        assist.IsFlanking = isFlanking;
        assist.WinBonusDamageScale = assistStats.WinBonusDamageScale;
        assist.WinEnemySpDrain = assistStats.WinEnemySpDrain;
        assist.WinExtraStaggerDuration = assistStats.WinExtraStaggerDuration;
        assist.WinStaggerSpeedModifier = assistStats.WinStaggerSpeedModifier;
        assist.WinCleaveKnockbackRadius = assistStats.WinCleaveKnockbackRadius;
        Dirty(assister, assist);

        allyRoll.Assisters.Add(assister);
        _sanity.MarkInCombat(assister);
        MoveAssisterNearAlly(assister, allyPrimary, targetPrimary, allyRoll);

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
            assister,
            joinedInitiatorSide: allyPrimary == initiator,
            bonusCoins);
    }

    private void MoveAssisterNearAlly(
        EntityUid assister,
        EntityUid allyPrimary,
        EntityUid targetPrimary,
        ClashRollComponent allyRoll)
    {
        var allyCoords = _transform.GetMapCoordinates(allyPrimary);
        var targetCoords = _transform.GetMapCoordinates(targetPrimary);
        var assisterCoords = _transform.GetMapCoordinates(assister);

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

        if (dist > MaxAssistMoveDistance)
            delta = delta / dist * MaxAssistMoveDistance;

        Throw(assister, delta, AssistMoveSpeed);
    }

    private bool IsFlankingTarget(EntityUid assister, EntityUid allyPrimary, EntityUid targetPrimary)
    {
        var targetPos = _transform.GetMapCoordinates(targetPrimary);
        var allyPos = _transform.GetMapCoordinates(allyPrimary);
        var assisterPos = _transform.GetMapCoordinates(assister);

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
        PruneInvalidAssisters(ownRoll);
        PruneInvalidAssisters(oppRoll);

        var basePower = ownRoll.PrimaryStats.BasePower;
        var coinPower = ownRoll.PrimaryStats.CoinPower;
        var assistCoinOwners = new List<EntityUid>();

        foreach (var assister in ownRoll.Assisters)
        {
            if (!TryComp<ClashAssistComponent>(assister, out var assist))
                continue;

            basePower += assist.BasePower;
            coinPower += assist.CoinPower;
            for (var i = 0; i < assist.CoinCount; i++)
                assistCoinOwners.Add(assister);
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

        return new TeamClashContext(primary, effectiveBase, effectiveCoinPower, grit, enemyPenalty, assistCoinOwners);
    }

    private EntityUid PickRoundActor(EntityUid primary, ClashRollComponent? roll)
    {
        if (roll == null || roll.Assisters.Count == 0)
            return primary;

        var candidates = new List<EntityUid>(1 + roll.Assisters.Count) { primary };
        foreach (var assister in roll.Assisters)
        {
            if (!TerminatingOrDeleted(assister) && !_mobState.IsIncapacitated(assister))
                candidates.Add(assister);
        }

        return candidates[_random.Next(candidates.Count)];
    }

    private void PushAssisters(ClashRollComponent? roll, Vector2 away)
    {
        if (roll == null)
            return;

        foreach (var assister in roll.Assisters)
        {
            if (!TerminatingOrDeleted(assister))
                Throw(assister, away * RoundPushDistance, RoundPushSpeed);
        }
    }

    #endregion

    #region Mid-Clash Recalculation

    private void RecalculateActiveClash(
        EntityUid initiator,
        ClashRollComponent initiatorRoll,
        EntityUid responder,
        ClashRollComponent responderRoll,
        TimeSpan curTime,
        EntityUid newlyJoinedAssister,
        bool joinedInitiatorSide,
        int joinedBonusCoins)
    {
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

            initiatorRoll.InitialCoinOwners = new List<EntityUid>(initOwners);
            responderRoll.InitialCoinOwners = new List<EntityUid>(respOwners);
            initiatorRoll.PendingBonusCoinOwners.Clear();
            responderRoll.PendingBonusCoinOwners.Clear();
            initiatorRoll.Rounds.Clear();
            responderRoll.Rounds.Clear();
            initiatorRoll.CoinOwnersAfterRound.Clear();
            responderRoll.CoinOwnersAfterRound.Clear();

            initFinal = SimulateClashFromState(
                initCtx,
                respCtx,
                new List<EntityUid>(initOwners),
                new List<EntityUid>(respOwners),
                initialTies: 0,
                initiatorRoll.Rounds,
                responderRoll.Rounds,
                initiatorRoll.CoinOwnersAfterRound,
                responderRoll.CoinOwnersAfterRound,
                out initRemainingOwners,
                out respRemainingOwners);

            initiatorRoll.StartCoins = initOwners.Count;
            responderRoll.StartCoins = respOwners.Count;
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

            if (initiatorRoll.Rounds.Count > keepCount)
                initiatorRoll.Rounds.RemoveRange(keepCount, initiatorRoll.Rounds.Count - keepCount);
            if (responderRoll.Rounds.Count > keepCount)
                responderRoll.Rounds.RemoveRange(keepCount, responderRoll.Rounds.Count - keepCount);
            if (initiatorRoll.CoinOwnersAfterRound.Count > keepCount)
                initiatorRoll.CoinOwnersAfterRound.RemoveRange(keepCount, initiatorRoll.CoinOwnersAfterRound.Count - keepCount);
            if (responderRoll.CoinOwnersAfterRound.Count > keepCount)
                responderRoll.CoinOwnersAfterRound.RemoveRange(keepCount, responderRoll.CoinOwnersAfterRound.Count - keepCount);

            var isUndecidedRound = curTime < GetRoundDecideTime(initiatorRoll, currentRound);
            if (isUndecidedRound)
            {
                if (joinedBonusCoins > 0)
                {
                    var targetPending = joinedInitiatorSide
                        ? initiatorRoll.PendingBonusCoinOwners
                        : responderRoll.PendingBonusCoinOwners;
                    for (var i = 0; i < joinedBonusCoins; i++)
                        targetPending.Add(newlyJoinedAssister);
                }

                ReevaluateUndecidedRound(initiatorRoll, responderRoll, currentRound, initCtx, respCtx);

                if (initiatorRoll.PendingBonusCoinOwners.Count > 0)
                    initiatorRoll.CoinOwnersAfterRound[currentRound].AddRange(initiatorRoll.PendingBonusCoinOwners);
                if (responderRoll.PendingBonusCoinOwners.Count > 0)
                    responderRoll.CoinOwnersAfterRound[currentRound].AddRange(responderRoll.PendingBonusCoinOwners);
            }
            else if (joinedBonusCoins > 0)
            {
                var targetAfter = joinedInitiatorSide
                    ? initiatorRoll.CoinOwnersAfterRound[currentRound]
                    : responderRoll.CoinOwnersAfterRound[currentRound];
                for (var i = 0; i < joinedBonusCoins; i++)
                    targetAfter.Add(newlyJoinedAssister);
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

            if (initRemainingOwners.Count == 0)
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

        ComputeDamagePhaseData(
            initiator,
            initiatorRoll.Weapon,
            initiatorRoll.PrimaryStats,
            responder,
            responderRoll.Weapon,
            responderRoll.PrimaryStats,
            initFinal,
            initRemainingOwners,
            respRemainingOwners,
            out var initDamageCoins,
            out var respDamageCoins,
            out var initDamageBase,
            out var initDamagePerCoin,
            out var respDamageBase,
            out var respDamagePerCoin,
            out var damageRollCount);

        var resolve = initiatorRoll.StartTime + GetClashDuration(initiatorRoll.Rounds) + GetDamageDuration(damageRollCount);

        ApplyUpdatedRollOutcome(
            initiatorRoll,
            initFinal,
            initDamageCoins,
            damageRollCount,
            initDamageBase,
            initDamagePerCoin,
            resolve);
        ApplyUpdatedRollOutcome(
            responderRoll,
            Invert(initFinal),
            respDamageCoins,
            damageRollCount,
            respDamageBase,
            respDamagePerCoin,
            resolve);

        Dirty(initiator, initiatorRoll);
        Dirty(responder, responderRoll);
    }

    private static void ReevaluateUndecidedRound(
        ClashRollComponent initiatorRoll,
        ClashRollComponent responderRoll,
        int roundIndex,
        TeamClashContext initCtx,
        TeamClashContext respCtx)
    {
        var initPre = roundIndex == 0
            ? new List<EntityUid>(initiatorRoll.InitialCoinOwners)
            : new List<EntityUid>(initiatorRoll.CoinOwnersAfterRound[roundIndex - 1]);
        var respPre = roundIndex == 0
            ? new List<EntityUid>(responderRoll.InitialCoinOwners)
            : new List<EntityUid>(responderRoll.CoinOwnersAfterRound[roundIndex - 1]);

        var a = initiatorRoll.Rounds[roundIndex];
        var d = responderRoll.Rounds[roundIndex];

        a.RoundBasePower = initCtx.EffectiveBasePower;
        a.RoundCoinPower = initCtx.EffectiveCoinPower;
        a.Power = a.RoundBasePower + CountHeads(a.Coins) * a.RoundCoinPower;

        d.RoundBasePower = respCtx.EffectiveBasePower;
        d.RoundCoinPower = respCtx.EffectiveCoinPower;
        d.Power = d.RoundBasePower + CountHeads(d.Coins) * d.RoundCoinPower;

        if (a.Power == d.Power)
        {
            a.Outcome = ClashOutcome.Tie;
            d.Outcome = ClashOutcome.Tie;
        }
        else if (a.Power > d.Power)
        {
            a.Outcome = ClashOutcome.Win;
            d.Outcome = ClashOutcome.Lose;
            if (respPre.Count > 0)
                respPre.RemoveAt(respPre.Count - 1);
        }
        else
        {
            a.Outcome = ClashOutcome.Lose;
            d.Outcome = ClashOutcome.Win;
            if (initPre.Count > 0)
                initPre.RemoveAt(initPre.Count - 1);
        }

        initiatorRoll.CoinOwnersAfterRound[roundIndex] = initPre;
        responderRoll.CoinOwnersAfterRound[roundIndex] = respPre;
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

            if (entry.WinBonusDamageScale > 0f)
                ApplyAssisterBonusStrike(entry.Assister, entry.Weapon, loser, entry.WinBonusDamageScale, flip: false);

            if (entry.WinEnemySpDrain > 0)
                _sanity.AdjustSanity(loser, -entry.WinEnemySpDrain);

            if (entry.WinExtraStaggerDuration > TimeSpan.Zero)
                extraStagger += entry.WinExtraStaggerDuration;

            if (entry.WinStaggerSpeedModifier is { } customMod)
                staggerSpeedMod = Math.Min(staggerSpeedMod, customMod);

            if (entry.WinCleaveKnockbackRadius > cleaveRadius)
                cleaveRadius = entry.WinCleaveKnockbackRadius;
        }

        if (cleaveRadius <= 0f)
            return;

        var winnerAssisterSet = new HashSet<EntityUid>(winnerAssisters.Count);
        foreach (var entry in winnerAssisters)
            winnerAssisterSet.Add(entry.Assister);

        var loserCoords = _transform.GetMapCoordinates(loser);
        foreach (var nearby in _lookup.GetEntitiesInRange<DamageableComponent>(loserCoords, cleaveRadius))
        {
            if (nearby.Owner == winner ||
                nearby.Owner == loser ||
                winnerAssisterSet.Contains(nearby.Owner) ||
                _mobState.IsDead(nearby.Owner))
            {
                continue;
            }

            Knockback(nearby.Owner, loser);
            KickAway(nearby.Owner, loser, RoundLoseKick);
        }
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
                    assistComp.WinBonusDamageScale,
                    assistComp.WinEnemySpDrain,
                    assistComp.WinExtraStaggerDuration,
                    assistComp.WinStaggerSpeedModifier,
                    assistComp.WinCleaveKnockbackRadius));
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
