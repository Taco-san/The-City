# _City Combat Status Effects

All combat status effects in The-City are built on top of SS14's `StatusEffectNew` (`StatusEffectsSystem`) and routed through the central `SharedCityStatusEffectSystem` (`CityStatusEffectComponent`).

## Core Rules

1. **Amount & Count**: Every status effect has an **Amount** (potency/intensity) and a **Count** (remaining charges/stacks).
2. **Central Management**: All status effects direct to `SharedCityStatusEffectSystem` (`TryApplyStatusEffect`, `TrySetStatusEffect`, `TryConsumeCount`, `TryGetStatusEffectData`) for modifying and reading `Amount` and `Count`.
3. **Zero Count = Full Removal**: In all cases, if a status effect's **Count reaches 0** (or below), the status effect disappears completely from the target entity.
4. **1-Minute Expiration**: By default, status effects expire after **1 minute** (`SharedCityStatusEffectSystem.DefaultDuration`) if not re-applied/refreshed.
5. **Active-Only Dispatch**: On clash hits, `RaiseStatusEffectClashHit` only inspects the status effects currently active on the target (`StatusEffectContainerComponent`), never iterating all defined status effect prototypes.

## Clash Status Effects

- **Burn (`CityStatusEffectBurn`)**: On a clash loss, deals Heat HP damage equal to `Amount` once for the lost clash (not per coin, when `Count > 0`) and consumes `1` Count.
- **Bleed (`CityStatusEffectBleed`)**: Registered and open/placeholder for future implementation.
- **Rupture (`CityStatusEffectRupture`)**: On a clash loss, each hit taken deals bonus HP damage equal to `Amount` (when `Count > 0`) and consumes `1` Count.
- **Sinking (`CityStatusEffectSinking`)**: On a clash loss, each hit taken deals Sanity (SP) damage equal to `Amount` via `SanitySystem` (when `Count > 0`) and consumes `1` Count.

## Per-Coin Weapon / Stance Triggers

In `ClashWeapon` / `ClashStances` YAML, `coinStatusEffects` uses 1-based coin keys (`1`, `2`, ...). Each entry supports:
- **Base `amount` / `count`**: Applied by default on both heads and tails.
- **`onHeads` / `onTails` overrides**: Optional `{ amount, count }` block that replaces the base `amount` / `count` when the coin rolls heads or tails (leave base `amount`/`count` omitted or `0` to apply *only* on heads or tails).
