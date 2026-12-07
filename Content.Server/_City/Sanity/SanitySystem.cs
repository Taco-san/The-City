using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Sanity;
using Content.Shared.Damage.Systems;

namespace Content.Server._City.Sanity;

/// <summary>
/// Server-authoritative Sanity (SP) lifecycle: tracks combat activity from damage dealt,
/// and resets SP to 0 after 10 seconds out of combat.
/// </summary>
public sealed partial class SanitySystem : SharedSanitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SanityComponent, DamageDealtEvent>(OnDamageDealt);
    }

    private void OnDamageDealt(Entity<SanityComponent> ent, ref DamageDealtEvent args)
    {
        if (!args.Damage.AnyPositive() || args.Origin is not { } origin || origin == ent.Owner)
            return;

        MarkInCombat(ent.Owner, ent.Comp);
        MarkInCombat(origin);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = Timing.CurTime;
        var query = EntityQueryEnumerator<SanityComponent>();

        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Sanity == 0)
                continue;

            if (HasComp<ClashRollComponent>(uid) || HasComp<ClashAssistComponent>(uid) || HasComp<ActiveSwingComponent>(uid))
                continue;

            if (curTime < comp.LastCombatTime + comp.OutOfCombatResetDelay)
                continue;

            SetSanity(uid, 0, comp, refreshCombatTimer: false);
        }
    }
}
