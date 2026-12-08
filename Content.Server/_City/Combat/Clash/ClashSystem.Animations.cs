using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._City.Combat.Clash;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._City.Combat.Clash;

public sealed partial class ClashSystem
{
    // Movement. Knockback = final complete-loss push; round push/step = per lost coin.
    public const float KnockbackDistance = 1f;
    public const float KnockbackSpeed = 5f;
    public const float RoundPushDistance = 0.4f;
    public const float RoundPushSpeed = 4f;

    // Camera kicks (strength in tiles of view offset).
    public const float ClashStartKick = 0.15f;
    public const float RoundLoseKick = 0.2f;
    public const float DamageCoinHitKick = 0.25f;
    public const float ClashLoseKick = 0.5f;
    public const float ClashTieKick = 0.25f;

    public static readonly SoundSpecifier ClashStartSound = new SoundPathSpecifier("/Audio/Weapons/block_metal1.ogg");
    public static readonly SoundSpecifier RoundTieSound = new SoundPathSpecifier("/Audio/Weapons/block_metal1.ogg", AudioParams.Default.WithPitchScale(1.3f).WithVolume(-4f));
    public static readonly SoundSpecifier CoinBreakSound = new SoundPathSpecifier("/Audio/Effects/clang.ogg", AudioParams.Default.WithVolume(-2f));
    public static readonly SoundSpecifier ClashTieSound = new SoundPathSpecifier("/Audio/Effects/clang.ogg");
    public static readonly SoundSpecifier CoinHeadsSound = new SoundCollectionSpecifier("Coin", AudioParams.Default.WithPitchScale(1.25f));
    public static readonly SoundSpecifier CoinTailsSound = new SoundCollectionSpecifier("Coin", AudioParams.Default.WithPitchScale(0.75f).WithVolume(-4f));

    #region Clash Choreography

    private void PlayClashStartAnimation(EntityUid attacker, EntityUid defender)
    {
        SwingAt(attacker, defender);
        SwingAt(defender, attacker, flip: true);
        Spawn(ClashSparksEffect, GetMidpoint(attacker, defender));
        _audio.PlayPvs(ClashStartSound, attacker);
        KickAway(attacker, defender, ClashStartKick);
        KickAway(defender, attacker, ClashStartKick);
    }

    private void PlayRoundTieAnimation(
        EntityUid self,
        ClashRollComponent roll,
        EntityUid opponent,
        ClashRollComponent? opponentRoll,
        bool lastRound,
        bool flip)
    {
        if (!lastRound)
        {
            var selfActor = PickRoundActor(self, roll);
            var oppActor = PickRoundActor(opponent, opponentRoll);
            SwingAt(selfActor, oppActor, flip);
            SwingAt(oppActor, selfActor, !flip);
            Spawn(ClashSparksEffect, GetMidpoint(selfActor, oppActor));
        }
        else
        {
            Spawn(ClashSparksEffect, GetMidpoint(self, opponent));
        }

        _audio.PlayPvs(RoundTieSound, self);
    }

    private void PlayRoundWinAnimation(
        EntityUid winner,
        ClashRollComponent? winnerRoll,
        EntityUid loser,
        ClashRollComponent? loserRoll,
        bool lastRound,
        bool flip)
    {
        if (!lastRound)
        {
            var attackerActor = PickRoundActor(winner, winnerRoll);
            var defenderActor = PickRoundActor(loser, loserRoll);
            SwingAt(attackerActor, defenderActor, flip);
            GuardAgainst(defenderActor, attackerActor, flip);
            Spawn(ClashSparksEffect, GetMidpoint(attackerActor, defenderActor));
        }
        else
        {
            Spawn(ClashSparksEffect, GetMidpoint(winner, loser));
        }

        _audio.PlayPvs(CoinBreakSound, loser);
        KickAway(loser, winner, RoundLoseKick);
    }

    private void PlayClashTieAnimation(
        EntityUid self,
        ClashRollComponent roll,
        EntityUid opponent,
        ClashRollComponent opponentRoll)
    {
        SwingAt(self, opponent, roll: roll);
        SwingAt(opponent, self, flip: true, roll: opponentRoll);
        Spawn(ClashSparksEffect, GetMidpoint(self, opponent));
        _audio.PlayPvs(ClashTieSound, self);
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

    #endregion

    #region Slashing Animation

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

        if (TryComp<ClashAssistComponent>(user, out var assist) &&
            assist.Weapon.IsValid() &&
            !TerminatingOrDeleted(assist.Weapon) &&
            TryComp(assist.Weapon, out melee))
        {
            weapon = assist.Weapon;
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
    private void SwingTowards(EntityUid user, EntityUid weapon, MeleeWeaponComponent melee, Angle direction, bool flip = false, float range = ClashRange)
    {
        if (!TryComp(user, out TransformComponent? xform))
            return;

        // Same conversion as SharedMeleeWeaponSystem.DoLungeAnimation: world point -> user-local lunge offset,
        // drawn just short of the reach so it doesn't look like it connects when it doesn't.
        const float bufferLength = 0.2f;
        var lungeDistance = Math.Max(0.05f, range - bufferLength);
        var worldTarget = _transform.GetWorldPosition(xform) + direction.ToWorldVec() * lungeDistance;
        var localPos = Vector2.Transform(worldTarget, _transform.GetInvWorldMatrix(xform));
        localPos = xform.LocalRotation.RotateVec(localPos);

        if (localPos.LengthSquared() <= 0f)
            return;

        var arc = flip ? -melee.Angle : melee.Angle;
        _melee.DoLunge(user, weapon, arc, localPos, melee.WideAnimation, predicted: false);
    }

    #endregion

    #region Guarding Animation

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

    #endregion

    #region Movement & Spatial Helpers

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

    private void FaceTarget(EntityUid entity, EntityUid target)
    {
        if (TerminatingOrDeleted(entity) || TerminatingOrDeleted(target))
            return;

        var pos = _transform.GetMapCoordinates(entity);
        var targetPos = _transform.GetMapCoordinates(target);
        if (pos.MapId != targetPos.MapId)
            return;

        var diff = targetPos.Position - pos.Position;
        if (diff.LengthSquared() < 0.0001f)
            return;

        _transform.SetWorldRotation(entity, diff.ToWorldAngle());
    }

    private void FaceDirection(EntityUid entity, Vector2 dir)
    {
        if (TerminatingOrDeleted(entity) || dir.LengthSquared() < 0.0001f)
            return;

        _transform.SetWorldRotation(entity, dir.ToWorldAngle());
    }

    private void FaceEachOther(EntityUid a, EntityUid b)
    {
        FaceTarget(a, b);
        FaceTarget(b, a);
    }

    #endregion
}
