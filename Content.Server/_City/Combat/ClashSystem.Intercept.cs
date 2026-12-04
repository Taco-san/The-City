using Content.Shared._City.Combat;
using Content.Shared.Popups;
using Robust.Shared.Map;

namespace Content.Server._City.Combat;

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
        var incomingMapId = _transform.GetMapId(incomingAssister);
        if (!TryPickDisengagingAssister(targetRoll, incomingMapId, out var disengagedAssister, out var disengagedWeapon))
            return false;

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

        BeginDirectClash(incomingAssister, incomingWeapon, disengagedAssister, disengagedWeapon);
        _popup.PopupEntity(Loc.GetString("city-clash-assist-intercept"), disengagedAssister, PopupType.MediumCaution);
        return true;
    }

    private bool TryPickDisengagingAssister(
        ClashRollComponent targetRoll,
        MapId incomingMapId,
        out EntityUid disengagedAssister,
        out Entity<ClashWeaponComponent> disengagedWeapon)
    {
        for (var i = 0; i < targetRoll.Assisters.Count; i++)
        {
            var candidate = targetRoll.Assisters[i];
            if (TerminatingOrDeleted(candidate) ||
                _mobState.IsIncapacitated(candidate) ||
                HasComp<ClashRollComponent>(candidate) ||
                !TryComp<ClashAssistComponent>(candidate, out var assistComp) ||
                _transform.GetMapId(candidate) != incomingMapId)
            {
                continue;
            }

            if (!TryResolveAssisterClashWeapon(candidate, assistComp, out var candidateWeapon))
                continue;

            disengagedAssister = candidate;
            disengagedWeapon = candidateWeapon;
            return true;
        }

        disengagedAssister = default;
        disengagedWeapon = default;
        return false;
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
