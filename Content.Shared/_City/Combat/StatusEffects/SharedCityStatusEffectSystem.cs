using Content.Shared.StatusEffectNew;
using Content.Shared.StatusEffectNew.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Combat.StatusEffects;

/// <summary>
/// Central system for managing _City status effects' Amount and Count.
/// Automatically removes any status effect when its Count reaches 0, and defaults to a 1-minute expiration.
/// </summary>
public sealed class SharedCityStatusEffectSystem : EntitySystem
{
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly StatusEffectsSystem _statusEffects = default!;

    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Applies or stacks <paramref name="amount"/> and <paramref name="count"/> onto <paramref name="target"/>
    /// and refreshes the status effect's duration (defaults to 1 minute).
    /// If the effect is not yet present and <paramref name="count"/> &lt;= 0, does nothing.
    /// If stacking causes Count to reach 0 or below, the effect is removed completely.
    /// </summary>
    public bool TryApplyStatusEffect(
        EntityUid target,
        EntProtoId effectProto,
        int amount,
        int count,
        TimeSpan? duration = null)
    {
        if (string.IsNullOrWhiteSpace(effectProto.Id) || (amount <= 0 && count <= 0))
            return false;

        var resolvedDuration = duration ?? DefaultDuration;

        if (_statusEffects.TryGetStatusEffect(target, effectProto, out var existing))
        {
            if (!TryComp<CityStatusEffectComponent>(existing, out var existingComp))
                return false;

            existingComp.Amount = Math.Max(0, existingComp.Amount + amount);
            existingComp.Count = Math.Max(0, existingComp.Count + count);

            if (existingComp.Count <= 0)
            {
                _statusEffects.TryRemoveStatusEffect(target, effectProto);
                return false;
            }

            Dirty(existing.Value, existingComp);
            _statusEffects.TrySetStatusEffectDuration(target, effectProto, resolvedDuration);
            return true;
        }

        if (count <= 0)
            return false;

        if (!_statusEffects.TryAddStatusEffect(target, effectProto, out var created, resolvedDuration))
            return false;

        if (!TryComp<CityStatusEffectComponent>(created, out var createdComp))
        {
            _statusEffects.TryRemoveStatusEffect(target, effectProto);
            return false;
        }

        createdComp.Amount = Math.Max(0, amount);
        createdComp.Count = count;
        Dirty(created.Value, createdComp);
        return true;
    }

    /// <summary>
    /// Sets exact <paramref name="amount"/> and <paramref name="count"/> on <paramref name="target"/>.
    /// If <paramref name="count"/> &lt;= 0, removes the status effect completely.
    /// </summary>
    public bool TrySetStatusEffect(
        EntityUid target,
        EntProtoId effectProto,
        int amount,
        int count,
        TimeSpan? duration = null)
    {
        if (string.IsNullOrWhiteSpace(effectProto.Id))
            return false;

        if (count <= 0)
        {
            _statusEffects.TryRemoveStatusEffect(target, effectProto);
            return false;
        }

        var resolvedDuration = duration ?? DefaultDuration;

        if (!_statusEffects.TryGetStatusEffect(target, effectProto, out var effectEnt))
        {
            if (!_statusEffects.TryAddStatusEffect(target, effectProto, out effectEnt, resolvedDuration))
                return false;
        }
        else
        {
            _statusEffects.TrySetStatusEffectDuration(target, effectProto, resolvedDuration);
        }

        if (!TryComp<CityStatusEffectComponent>(effectEnt, out var comp))
            return false;

        comp.Amount = Math.Max(0, amount);
        comp.Count = count;
        Dirty(effectEnt.Value, comp);
        return true;
    }

    /// <summary>
    /// Decrements <see cref="CityStatusEffectComponent.Count"/> on <paramref name="effectEntity"/>.
    /// If Count reaches 0, the status effect entity is removed completely from its target.
    /// </summary>
    public bool TryConsumeCount(EntityUid effectEntity, int countToRemove = 1)
    {
        if (countToRemove <= 0 || !TryComp<CityStatusEffectComponent>(effectEntity, out var comp))
            return false;

        comp.Count = Math.Max(0, comp.Count - countToRemove);
        if (comp.Count <= 0)
        {
            RemoveStatusEffectEntity(effectEntity);
            return true;
        }

        Dirty(effectEntity, comp);
        return true;
    }

    /// <summary>
    /// Decrements Count for <paramref name="effectProto"/> on <paramref name="target"/>, removing it if Count reaches 0.
    /// </summary>
    public bool TryConsumeCount(EntityUid target, EntProtoId effectProto, int countToRemove = 1)
    {
        if (!_statusEffects.TryGetStatusEffect(target, effectProto, out var effectEntity))
            return false;

        return TryConsumeCount(effectEntity.Value, countToRemove);
    }

    /// <summary>
    /// Queries the current Amount and Count of <paramref name="effectProto"/> on <paramref name="target"/>.
    /// </summary>
    public bool TryGetStatusEffectData(EntityUid target, EntProtoId effectProto, out int amount, out int count)
    {
        amount = 0;
        count = 0;

        if (!_statusEffects.TryGetStatusEffect(target, effectProto, out var effectEntity) ||
            !TryComp<CityStatusEffectComponent>(effectEntity, out var comp))
        {
            return false;
        }

        amount = comp.Amount;
        count = comp.Count;
        return true;
    }

    /// <summary>
    /// Dispatches <see cref="CityStatusEffectClashHitEvent"/> on the server to only the status effects
    /// currently active on <paramref name="target"/>.
    /// </summary>
    public void RaiseStatusEffectClashHit(EntityUid target, EntityUid attacker, bool isClashLoss)
    {
        if (_net.IsClient)
            return;

        if (!HasComp<StatusEffectContainerComponent>(target))
            return;

        if (!_statusEffects.TryEffectsWithComp<CityStatusEffectComponent>(target, out var effects))
            return;

        var ev = new CityStatusEffectClashHitEvent(target, attacker, isClashLoss);
        foreach (var effect in effects)
        {
            RaiseLocalEvent(effect.Owner, ref ev);
        }
    }

    private void RemoveStatusEffectEntity(EntityUid effectEntity)
    {
        if (TryComp<StatusEffectComponent>(effectEntity, out var statusComp) &&
            statusComp.AppliedTo is { } target &&
            MetaData(effectEntity).EntityPrototype is { } proto)
        {
            _statusEffects.TryRemoveStatusEffect(target, proto.ID);
            return;
        }

        QueueDel(effectEntity);
    }
}
