using System.Numerics;
using Content.Shared._City.Combat.Clash;
using Content.Shared.Popups;
using Robust.Shared.Map;

namespace Content.Server._City.Combat.Clash;

public sealed partial class ClashSystem
{
    private bool TryInterceptWithAssister(
        EntityUid incomingAssister,
        Entity<ClashWeaponComponent> incomingWeapon,
        EntityUid initiator,
        ClashRollComponent initiatorRoll,
        EntityUid responder,
        ClashRollComponent responderRoll,
        EntityUid targetPrimary,
        ClashRollComponent targetRoll,
        TimeSpan curTime)
    {
        var incomingCoords = _transform.GetMapCoordinates(incomingAssister);
        if (!TryPickDisengagingAssister(
                targetRoll,
                incomingCoords.MapId,
                incomingCoords.Position,
                out var disengagedAssister,
                out var disengagedWeapon))
        {
            return false;
        }

        targetRoll.Assisters.Remove(disengagedAssister);
        RemComp<ClashAssistComponent>(disengagedAssister);

        RecalculateActiveClash(
            initiator,
            initiatorRoll,
            responder,
            responderRoll,
            curTime,
            new ClashAssisterChange(
                disengagedAssister,
                InitiatorSide: targetPrimary == initiator,
                Joined: false));

        if (BeginDirectClash(
                incomingAssister,
                incomingWeapon,
                disengagedAssister,
                disengagedWeapon,
                enforceSpacing: false))
        {
            PositionInterceptClash(incomingAssister, disengagedAssister, initiator, responder);
        }

        _popup.PopupEntity(Loc.GetString("city-clash-assist-intercept"), disengagedAssister, PopupType.MediumCaution);
        return true;
    }

    private bool TryPickDisengagingAssister(
        ClashRollComponent targetRoll,
        MapId incomingMapId,
        Vector2 incomingPos,
        out EntityUid disengagedAssister,
        out Entity<ClashWeaponComponent> disengagedWeapon)
    {
        disengagedAssister = default;
        disengagedWeapon = default;
        var bestDistSq = float.MaxValue;

        for (var i = 0; i < targetRoll.Assisters.Count; i++)
        {
            var candidate = targetRoll.Assisters[i];
            if (TerminatingOrDeleted(candidate) ||
                _mobState.IsIncapacitated(candidate) ||
                HasComp<ClashRollComponent>(candidate) ||
                !TryComp<ClashAssistComponent>(candidate, out var assistComp))
            {
                continue;
            }

            var candidateCoords = _transform.GetMapCoordinates(candidate);
            if (candidateCoords.MapId != incomingMapId)
                continue;

            var distSq = (candidateCoords.Position - incomingPos).LengthSquared();
            if (distSq >= bestDistSq)
                continue;

            if (!TryResolveAssisterClashWeapon(candidate, assistComp, out var candidateWeapon))
                continue;

            bestDistSq = distSq;
            disengagedAssister = candidate;
            disengagedWeapon = candidateWeapon;
        }

        return disengagedAssister.IsValid();
    }

    private bool TryResolveAssisterClashWeapon(
        EntityUid assister,
        ClashAssistComponent assistComp,
        out Entity<ClashWeaponComponent> weapon)
    {
        if (!TerminatingOrDeleted(assistComp.Weapon) &&
            TryComp<ClashWeaponComponent>(assistComp.Weapon, out var assistWeaponComp) &&
            (assistComp.Weapon == assister || GetWielder(assistComp.Weapon) == assister))
        {
            weapon = (assistComp.Weapon, assistWeaponComp);
            return true;
        }

        if (_melee.TryGetWeapon(assister, out var heldWeapon, out _) &&
            !TerminatingOrDeleted(heldWeapon) &&
            TryComp<ClashWeaponComponent>(heldWeapon, out var heldWeaponComp))
        {
            weapon = (heldWeapon, heldWeaponComp);
            return true;
        }

        weapon = default;
        return false;
    }
}
