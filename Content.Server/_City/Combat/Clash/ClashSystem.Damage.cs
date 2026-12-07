using Content.Shared._City.Combat.Clash;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Random;

namespace Content.Server._City.Combat.Clash;

public sealed partial class ClashSystem
{
    private readonly record struct DamagePhaseResult(
        List<bool> AttackerCoins,
        List<bool> DefenderCoins,
        DamageSpecifier AttackerBase,
        DamageSpecifier AttackerPerCoin,
        DamageSpecifier DefenderBase,
        DamageSpecifier DefenderPerCoin,
        int RollCount);

    private DamagePhaseResult ComputeDamagePhaseData(
        EntityUid attacker,
        EntityUid attackerWeapon,
        EffectiveClashStats attackerStats,
        EntityUid defender,
        EntityUid defenderWeapon,
        EffectiveClashStats defenderStats,
        ClashOutcome attackerFinal,
        List<EntityUid> attackerRemainingOwners,
        List<EntityUid> defenderRemainingOwners)
    {
        if (attackerFinal == ClashOutcome.Tie)
        {
            return new DamagePhaseResult(
                new List<bool>(),
                new List<bool>(),
                new DamageSpecifier(),
                new DamageSpecifier(),
                new DamageSpecifier(),
                new DamageSpecifier(),
                0);
        }

        var attackerWon = attackerFinal == ClashOutcome.Win;
        var (winner, winnerWeaponEntity, winnerStats, loser, remainingOwners) = attackerWon
            ? (attacker, attackerWeapon, attackerStats, defender, attackerRemainingOwners)
            : (defender, defenderWeapon, defenderStats, attacker, defenderRemainingOwners);

        var maxDamage = ResolveWeaponMaxDamage(winner, winnerWeaponEntity, winnerStats);
        CalculateClashDamageBreakdown(maxDamage, winnerStats.BasePower, winnerStats.CoinCount, out var damageBase, out var damagePerCoin);
        var damageCoins = RollDamageCoins(remainingOwners, loser);

        return attackerWon
            ? new DamagePhaseResult(
                damageCoins,
                new List<bool>(),
                damageBase,
                damagePerCoin,
                new DamageSpecifier(),
                new DamageSpecifier(),
                damageCoins.Count)
            : new DamagePhaseResult(
                new List<bool>(),
                damageCoins,
                new DamageSpecifier(),
                new DamageSpecifier(),
                damageBase,
                damagePerCoin,
                damageCoins.Count);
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

    private List<bool> RollDamageCoins(List<EntityUid> winnerCoinOwners, EntityUid loser)
    {
        var coins = new List<bool>(winnerCoinOwners.Count);
        for (var i = 0; i < winnerCoinOwners.Count; i++)
        {
            var headsChance = GetHeadsProbability(winnerCoinOwners[i], loser);
            coins.Add(_random.Prob(headsChance));
        }

        return coins;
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
        ApplyOutnumberedCounterDamage(winner, winnerRoll, loser, winnerRoll.DamageBase, DamageBaseHitKick, flip: false);
    }

    private void ApplyDamageCoinHit(EntityUid winner, ClashRollComponent winnerRoll, EntityUid loser, int coinIndex)
    {
        if (TerminatingOrDeleted(winner) || TerminatingOrDeleted(loser) || _mobState.IsIncapacitated(winner))
            return;

        var flip = coinIndex % 2 == 1;
        var strikeActor = PickRoundActor(winner, winnerRoll);
        SwingAt(strikeActor, loser, flip, roll: strikeActor == winner ? winnerRoll : null);

        var isHeads = winnerRoll.DamageCoins[coinIndex];
        if (isHeads)
        {
            ApplyDamageStrike(winner, winnerRoll, loser, winnerRoll.DamagePerCoin, DamageCoinHitKick);
            ApplyOutnumberedCounterDamage(winner, winnerRoll, loser, winnerRoll.DamagePerCoin, DamageCoinHitKick, flip);
        }
        else
        {
            var glanceSound = TryGetClashWeapon(winner, winnerRoll, out _, out var melee) ? melee.SwingSound : null;
            _audio.PlayPvs(glanceSound ?? RoundTieSound, loser);
        }

        ApplyCoinStatusEffects(winnerRoll, loser, coinIndex, isHeads);
    }

    private void ApplyCoinStatusEffects(ClashRollComponent winnerRoll, EntityUid loser, int coinIndex, bool isHeads)
    {
        if (!winnerRoll.PrimaryStats.CoinStatusEffects.TryGetValue(coinIndex + 1, out var coinEffects))
            return;

        foreach (var spec in coinEffects)
        {
            var (amount, count) = spec.ResolveForCoin(isHeads);
            _cityStatusEffects.TryApplyStatusEffect(loser, spec.Effect, amount, count);
        }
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

        _cityStatusEffects.RaiseStatusEffectClashHit(loser, winner, isClashLoss: true);

        if (TryGetClashWeapon(winner, winnerRoll, out _, out var winnerMelee))
            _audio.PlayPvs(winnerMelee.HitSound ?? ClashStartSound, loser);

        Spawn(ClashSparksEffect, _transform.GetMapCoordinates(loser));
        KickAway(loser, winner, kickStrength);
    }
}
