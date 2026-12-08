using Content.Shared._City.Combat.Clash;
using Content.Shared.Alert;
using Content.Shared.Rejuvenate;
using Robust.Shared.Timing;

namespace Content.Shared._City.Sanity;

/// <summary>
/// Shared API and alert lifecycle for the Limbus-style Sanity (SP) system (-45 to +45).
/// </summary>
public abstract partial class SharedSanitySystem : EntitySystem
{
    [Dependency] protected IGameTiming Timing = default!;
    [Dependency] private AlertsSystem _alerts = default!;

    public const float BaseHeadsProbability = 0.5f;
    public const float MaxSanityAdvantage = 0.2f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SanityComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SanityComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SanityComponent, RejuvenateEvent>(OnRejuvenate);
    }

    private void OnStartup(Entity<SanityComponent> ent, ref ComponentStartup args)
    {
        ent.Comp.Sanity = Math.Clamp(ent.Comp.Sanity, ent.Comp.MinSanity, ent.Comp.MaxSanity);
        _alerts.ShowAlert(ent.Owner, ent.Comp.SanityAlert);
    }

    private void OnShutdown(Entity<SanityComponent> ent, ref ComponentShutdown args)
    {
        _alerts.ClearAlert(ent.Owner, ent.Comp.SanityAlert);
    }

    private void OnRejuvenate(Entity<SanityComponent> ent, ref RejuvenateEvent args)
    {
        SetSanity(ent.Owner, 0, ent.Comp, refreshCombatTimer: false);
    }

    public int GetSanity(EntityUid uid, SanityComponent? comp = null)
    {
        return Resolve(uid, ref comp, false) ? comp.Sanity : 0;
    }

    public bool SetSanity(EntityUid uid, int value, SanityComponent? comp = null, bool refreshCombatTimer = true)
    {
        if (!Resolve(uid, ref comp, false))
            return false;

        var clamped = Math.Clamp(value, comp.MinSanity, comp.MaxSanity);
        var changed = comp.Sanity != clamped;
        comp.Sanity = clamped;

        var timerUpdated = false;
        if (refreshCombatTimer && clamped != 0)
        {
            comp.LastCombatTime = Timing.CurTime;
            timerUpdated = true;
        }

        if (changed || timerUpdated)
            Dirty(uid, comp);

        return changed;
    }

    public bool AdjustSanity(EntityUid uid, int delta, SanityComponent? comp = null, bool refreshCombatTimer = true)
    {
        if (!Resolve(uid, ref comp, false))
            return false;

        return SetSanity(uid, comp.Sanity + delta, comp, refreshCombatTimer);
    }

    public void MarkInCombat(EntityUid uid, SanityComponent? comp = null)
    {
        if (!Resolve(uid, ref comp, false))
            return;

        comp.LastCombatTime = Timing.CurTime;
        Dirty(uid, comp);
    }

    public bool IsInActiveCombat(EntityUid uid, SanityComponent? comp = null)
    {
        if (!Resolve(uid, ref comp, false))
            return false;

        if (HasComp<ClashRollComponent>(uid) || HasComp<ClashAssistComponent>(uid) || HasComp<ActiveSwingComponent>(uid))
            return true;

        return comp.LastCombatTime > TimeSpan.Zero &&
               Timing.CurTime < comp.LastCombatTime + comp.OutOfCombatResetDelay;
    }

    public float GetHeadsProbability(EntityUid user, EntityUid opponent)
    {
        return CalculateHeadsProbability(GetSanity(user), GetSanity(opponent));
    }

    /// <summary>
    /// Computes coin heads chance for <paramref name="selfSp"/> facing <paramref name="opponentSp"/>:
    /// BaseHeadsProbability + (MaxSanityAdvantage / 85f) * max(0, selfSp - opponentSp), clamped to [0, 1].
    /// </summary>
    public static float CalculateHeadsProbability(int selfSp, int opponentSp)
    {
        var deviation = Math.Max(0, selfSp - opponentSp);
        var chance = BaseHeadsProbability + (MaxSanityAdvantage / 85f) * deviation;
        return Math.Clamp(chance, 0f, 1f);
    }
}
