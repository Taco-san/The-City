using System.Diagnostics.CodeAnalysis;
using Content.Shared._City.Combat.Clash;
using Content.Shared.Damage.Components;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee;

namespace Content.Server._City.Combat.Clash;

public sealed partial class ClashSystem
{
    private readonly List<(EntityUid User, ActiveSwingComponent Swing)> _finishedSwings = new();
    private readonly List<Entity<ActiveSwingComponent>> _pendingSwings = new();

    #region Wind-ups & Interception

    private void UpdateSwings(TimeSpan curTime)
    {
        if (Count<ActiveSwingComponent>() == 0)
            return;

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
            if (!swing.Clashed && !HasComp<ClashRollComponent>(uid) && !HasComp<ClashAssistComponent>(uid))
                _pendingSwings.Add((uid, swing));
        }

        if (_pendingSwings.Count == 0)
            return;

        // First intercept any pending wind-ups that now overlap an active clash.
        if (Count<ClashRollComponent>() > 0)
        {
            foreach (var a in _pendingSwings)
            {
                if (a.Comp.Clashed || _mobState.IsIncapacitated(a.Owner))
                    continue;

                var weapon = a.Comp.Weapon;
                if (TerminatingOrDeleted(weapon) || !TryComp<ClashWeaponComponent>(weapon, out var weaponComp))
                    continue;

                if (weapon != a.Owner && GetWielder(weapon) != a.Owner)
                    continue;

                if (!TryFindActiveClashTarget(
                        a.Owner,
                        a.Comp.Direction,
                        a.Comp.AttackShape,
                        a.Comp.AttackRange,
                        a.Comp.AttackAngle,
                        out var clashTarget))
                    continue;

                TryJoinClash(a.Owner, (weapon, weaponComp), clashTarget.Value);
                a.Comp.Clashed = true;
                Dirty(a);
            }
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
                if (b.Comp.Clashed || ShouldProtectAlly(a.Owner, b.Owner))
                    continue;

                // Whoever has the other in their attack area is the attacker.
                if (InAttackArea(a.Owner, a.Comp.Direction, b.Owner, a.Comp.AttackShape, a.Comp.AttackRange, a.Comp.AttackAngle, out _))
                    TryStartSwingClash(a, b.Owner);
                else if (InAttackArea(b.Owner, b.Comp.Direction, a.Owner, b.Comp.AttackShape, b.Comp.AttackRange, b.Comp.AttackAngle, out _))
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

    #endregion

    #region Targeting

    /// <summary>
    /// Is <paramref name="target"/> inside the attack area defined by <paramref name="shape"/>, <paramref name="range"/>, and <paramref name="angle"/>?
    /// </summary>
    private bool InAttackArea(
        EntityUid user,
        Angle facing,
        EntityUid target,
        ClashAttackShape shape,
        float range,
        Angle angle,
        out float distance)
    {
        distance = 0f;
        var userPos = _transform.GetMapCoordinates(user);
        var targetPos = _transform.GetMapCoordinates(target);

        if (userPos.MapId != targetPos.MapId)
            return false;

        return IsPointInAttackArea(userPos.Position, facing, targetPos.Position, shape, range, angle, out distance);
    }

    /// <summary>
    /// Finds the closest entity in front of <paramref name="user"/> that is currently engaged in an active clash
    /// (either as a primary fighter or an assister).
    /// </summary>
    private bool TryFindActiveClashTarget(
        EntityUid user,
        Angle facing,
        ClashAttackShape shape,
        float range,
        Angle angle,
        [NotNullWhen(true)] out EntityUid? target)
    {
        target = null;
        var best = float.MaxValue;
        var coords = _transform.GetMapCoordinates(user);
        var lookupRange = GetAttackLookupRange(shape, range);

        var allowFriendlyDuels = IsFriendlyDuelEnabled(user);

        foreach (var other in _lookup.GetEntitiesInRange<ClashRollComponent>(coords, lookupRange))
        {
            if (other.Owner == user || _mobState.IsIncapacitated(other.Owner))
                continue;

            if (!allowFriendlyDuels && AreBothClashersAllied(user, other.Owner))
                continue;

            if (!InAttackArea(user, facing, other.Owner, shape, range, angle, out var dist) || dist >= best)
                continue;

            best = dist;
            target = other.Owner;
        }

        foreach (var other in _lookup.GetEntitiesInRange<ClashAssistComponent>(coords, lookupRange))
        {
            if (other.Owner == user || _mobState.IsIncapacitated(other.Owner))
                continue;

            if (!allowFriendlyDuels && AreBothClashersAllied(user, other.Owner))
                continue;

            if (!InAttackArea(user, facing, other.Owner, shape, range, angle, out var dist) || dist >= best)
                continue;

            best = dist;
            target = other.Owner;
        }

        return target != null;
    }

    /// <summary>
    /// Finds the closest entity in front of <paramref name="user"/> with an unresolved swing.
    /// </summary>
    private bool TryFindOpposingSwing(
        EntityUid user,
        Angle facing,
        ClashAttackShape shape,
        float range,
        Angle angle,
        [NotNullWhen(true)] out EntityUid? defender)
    {
        defender = null;
        var best = float.MaxValue;
        var coords = _transform.GetMapCoordinates(user);
        var lookupRange = GetAttackLookupRange(shape, range);

        foreach (var other in _lookup.GetEntitiesInRange<ActiveSwingComponent>(coords, lookupRange))
        {
            if (other.Owner == user || other.Comp.Clashed || HasComp<ClashRollComponent>(other.Owner))
                continue;

            if (ShouldProtectAlly(user, other.Owner))
                continue;

            if (!InAttackArea(user, facing, other.Owner, shape, range, angle, out var dist) || dist >= best)
                continue;

            best = dist;
            defender = other.Owner;
        }

        return defender != null;
    }

    /// <summary>
    /// Finds the closest damageable, living entity in front of <paramref name="user"/>.
    /// </summary>
    private EntityUid? FindHitTarget(
        EntityUid user,
        EntityUid weapon,
        Angle facing,
        ClashAttackShape shape,
        float range,
        Angle angle)
    {
        EntityUid? target = null;
        var best = float.MaxValue;
        var coords = _transform.GetMapCoordinates(user);
        var lookupRange = GetAttackLookupRange(shape, range);

        foreach (var other in _lookup.GetEntitiesInRange<DamageableComponent>(coords, lookupRange))
        {
            if (other.Owner == user || other.Owner == weapon || _mobState.IsDead(other.Owner))
                continue;

            if (ShouldProtectAlly(user, other.Owner))
                continue;

            if (!InAttackArea(user, facing, other.Owner, shape, range, angle, out var dist) || dist >= best)
                continue;

            best = dist;
            target = other.Owner;
        }

        return target;
    }

    #endregion

    #region Uncontested Hits

    private void ResolveUncontestedHit(EntityUid user, ActiveSwingComponent swing)
    {
        if (TerminatingOrDeleted(user) || TerminatingOrDeleted(swing.Weapon) || _mobState.IsIncapacitated(user))
            return;

        // Weapon was dropped or swapped during the wind-up.
        if (swing.Weapon != user && GetWielder(swing.Weapon) != user)
            return;

        if (!TryComp<MeleeWeaponComponent>(swing.Weapon, out var melee))
            return;

        SwingTowards(user, swing.Weapon, melee, swing.Direction, range: swing.AttackRange);

        var target = FindHitTarget(user, swing.Weapon, swing.Direction, swing.AttackShape, swing.AttackRange, swing.AttackAngle);
        if (target == null)
        {
            _popup.PopupEntity(Loc.GetString("limbus-clash-miss"), user, user);
            return;
        }

        // Never deal free uncontested damage to a fighter already locked in a clash.
        if (HasComp<ClashRollComponent>(target.Value) || HasComp<ClashAssistComponent>(target.Value))
        {
            if (TryComp<ClashWeaponComponent>(swing.Weapon, out var weaponComp))
                TryJoinClash(user, (swing.Weapon, weaponComp), target.Value);
            else
                DeflectClashFull(user, target.Value);
            return;
        }

        var damage = _melee.GetDamage(swing.Weapon, user, melee);
        _damageable.TryChangeDamage(target.Value, damage, origin: user);
        _cityStatusEffects.RaiseStatusEffectClashHit(target.Value, user, isClashLoss: true);

        _audio.PlayPvs(melee.HitSound ?? melee.SwingSound, target.Value);
        _popup.PopupEntity(Loc.GetString("limbus-clash-strike-lands"), target.Value, PopupType.MediumCaution);
    }

    #endregion
}
