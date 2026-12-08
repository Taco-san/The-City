using Content.Shared._City.Combat.StatusEffects;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._City.Combat.StatusEffects;

/// <summary>
/// Handles the Burn status effect: on a clash loss, deals Heat damage
/// equal to Amount (if Count > 0) once for the lost clash and removes 1 Count.
/// </summary>
public sealed partial class CityBurnStatusEffectSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedCityStatusEffectSystem _cityStatusEffects = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CityBurnStatusEffectComponent, CityStatusEffectClashLossEvent>(OnClashLoss);
    }

    private void OnClashLoss(Entity<CityBurnStatusEffectComponent> ent, ref CityStatusEffectClashLossEvent args)
    {
        if (!TryComp<CityStatusEffectComponent>(ent.Owner, out var status) ||
            status.Count <= 0 ||
            status.Amount <= 0)
        {
            return;
        }

        if (_proto.TryIndex(ent.Comp.DamageType, out DamageTypePrototype? damageType))
        {
            var damage = new DamageSpecifier(damageType, status.Amount);
            _damageable.TryChangeDamage(args.Target, damage, ignoreResistances: true, origin: args.Winner);
        }

        _cityStatusEffects.TryConsumeCount(ent.Owner, 1);
    }
}
