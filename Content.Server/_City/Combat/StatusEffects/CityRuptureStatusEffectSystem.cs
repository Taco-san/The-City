using Content.Shared._City.Combat.StatusEffects;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._City.Combat.StatusEffects;

/// <summary>
/// Handles the Rupture status effect: on a clash loss, each hit taken deals bonus HP damage
/// equal to Amount (if Count > 0) and removes 1 Count.
/// </summary>
public sealed class CityRuptureStatusEffectSystem : EntitySystem
{
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedCityStatusEffectSystem _cityStatusEffects = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CityRuptureStatusEffectComponent, CityStatusEffectClashHitEvent>(OnClashHit);
    }

    private void OnClashHit(Entity<CityRuptureStatusEffectComponent> ent, ref CityStatusEffectClashHitEvent args)
    {
        if (!args.IsClashLoss)
            return;

        if (!TryComp<CityStatusEffectComponent>(ent.Owner, out var status) ||
            status.Count <= 0 ||
            status.Amount <= 0)
        {
            return;
        }

        if (_proto.TryIndex(ent.Comp.DamageType, out DamageTypePrototype? damageType))
        {
            var damage = new DamageSpecifier(damageType, status.Amount);
            _damageable.TryChangeDamage(args.Target, damage, ignoreResistances: true, origin: args.Attacker);
        }

        _cityStatusEffects.TryConsumeCount(ent.Owner, 1);
    }
}
