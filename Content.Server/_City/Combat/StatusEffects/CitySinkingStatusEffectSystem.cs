using Content.Server._City.Sanity;
using Content.Shared._City.Combat.StatusEffects;

namespace Content.Server._City.Combat.StatusEffects;

/// <summary>
/// Handles the Sinking status effect: on a clash loss, each hit taken deals Sanity (SP) damage
/// equal to Amount (if Count > 0) and removes 1 Count.
/// </summary>
public sealed class CitySinkingStatusEffectSystem : EntitySystem
{
    [Dependency] private readonly SanitySystem _sanity = default!;
    [Dependency] private readonly SharedCityStatusEffectSystem _cityStatusEffects = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CitySinkingStatusEffectComponent, CityStatusEffectClashHitEvent>(OnClashHit);
    }

    private void OnClashHit(Entity<CitySinkingStatusEffectComponent> ent, ref CityStatusEffectClashHitEvent args)
    {
        if (!args.IsClashLoss)
            return;

        if (!TryComp<CityStatusEffectComponent>(ent.Owner, out var status) ||
            status.Count <= 0 ||
            status.Amount <= 0)
        {
            return;
        }

        _sanity.AdjustSanity(args.Target, -status.Amount);
        _cityStatusEffects.TryConsumeCount(ent.Owner, 1);
    }
}
