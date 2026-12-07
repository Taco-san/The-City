using System.Diagnostics.CodeAnalysis;
using Content.Shared._City.Input;
using Content.Shared.ActionBlocker;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// Handles predicted stance switching on clash weapons and resolves effective clash stats
/// (combining the weapon's fixed base power with its active stance).
/// </summary>
public sealed partial class SharedClashStanceSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();

        CommandBinds.Builder
            .Bind(
                CityKeyFunctions.SwitchClashStance,
                InputCmdHandler.FromDelegate(HandleSwitchStance, handle: false, outsidePrediction: false))
            .Register<SharedClashStanceSystem>();

        SubscribeLocalEvent<ClashWeaponComponent, ExaminedEvent>(OnExamined);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<SharedClashStanceSystem>();
    }

    private void HandleSwitchStance(ICommonSession? session)
    {
        if (session?.AttachedEntity is not { Valid: true } user || !Exists(user))
            return;

        if (_mobState.IsIncapacitated(user))
            return;

        // Disallow stance changes while committed to a wind-up or an active clash.
        if (HasComp<ActiveSwingComponent>(user) || HasComp<ClashRollComponent>(user) || HasComp<ClashAssistComponent>(user))
            return;

        if (!_hands.TryGetActiveItem(user, out var weapon))
            return;

        if (!_actionBlocker.CanInteract(user, weapon.Value))
            return;

        if (!HasComp<ClashWeaponComponent>(weapon.Value) ||
            !TryComp<ClashStancesComponent>(weapon.Value, out var stances) ||
            stances.Stances.Count <= 1)
        {
            return;
        }

        var current = Math.Clamp(stances.ActiveStanceIndex, 0, stances.Stances.Count - 1);
        stances.ActiveStanceIndex = (current + 1) % stances.Stances.Count;
        Dirty(weapon.Value, stances);

        if (stances.SwitchSound != null)
            _audio.PlayPredicted(stances.SwitchSound, user, user);
    }

    /// <summary>
    /// Gets the active <see cref="ClashStance"/> for <paramref name="weapon"/>, if it has any stances configured.
    /// </summary>
    public bool TryGetActiveStance(
        EntityUid weapon,
        [NotNullWhen(true)] out ClashStance? stance,
        ClashStancesComponent? comp = null)
    {
        stance = null;
        if (!Resolve(weapon, ref comp, false) || comp.Stances.Count == 0)
            return false;

        var index = Math.Clamp(comp.ActiveStanceIndex, 0, comp.Stances.Count - 1);
        stance = comp.Stances[index];
        return true;
    }

    /// <summary>
    /// Formats non-zero combat assist modifiers for HUD/overlay/examine display.
    /// </summary>
    public static string FormatAssistSummary(ClashAssistStats assist)
    {
        return FormatAssistSummary(
            assist.BasePower,
            assist.CoinPower,
            assist.CoinCount,
            assist.EnemyPowerPenalty + assist.FlankEnemyPowerPenalty);
    }

    public static string FormatAssistSummary(int basePower, int coinPower, int coinCount, int enemyPenalty)
    {
        var parts = new List<string>(4);

        if (basePower != 0)
            parts.Add(Robust.Shared.Localization.Loc.GetString("city-clash-assist-stat-base", ("value", basePower)));

        if (coinPower != 0)
            parts.Add(Robust.Shared.Localization.Loc.GetString("city-clash-assist-stat-coin", ("value", coinPower)));

        if (coinCount != 0)
            parts.Add(Robust.Shared.Localization.Loc.GetString("city-clash-assist-stat-coins", ("value", coinCount)));

        if (enemyPenalty != 0)
            parts.Add(Robust.Shared.Localization.Loc.GetString("city-clash-assist-stat-penalty", ("value", enemyPenalty)));

        return string.Join(", ", parts);
    }

    /// <summary>
    /// Resolves the effective clash stats for <paramref name="weapon"/>, keeping <see cref="ClashWeaponComponent.BasePower"/>
    /// constant across all stances and applying any active stance overrides.
    /// </summary>
    public EffectiveClashStats GetEffectiveStats(
        EntityUid weapon,
        ClashWeaponComponent weaponComp,
        ClashStancesComponent? stancesComp = null)
    {
        if (Resolve(weapon, ref stancesComp, false) && stancesComp.Stances.Count > 0)
        {
            var index = Math.Clamp(stancesComp.ActiveStanceIndex, 0, stancesComp.Stances.Count - 1);
            var stance = stancesComp.Stances[index];
            var damageType = stance.ClashDamageType ?? weaponComp.ClashDamageType;

            return new EffectiveClashStats(
                BasePower: weaponComp.BasePower,
                CoinPower: stance.CoinPower,
                CoinCount: stance.CoinCount,
                WindupDuration: stance.WindupDuration ?? weaponComp.WindupDuration,
                SinAffinity: stance.SinAffinity ?? weaponComp.SinAffinity,
                MaxDamage: stance.MaxDamage ?? weaponComp.MaxDamage,
                ClashDamageType: damageType,
                StanceName: stance.Name,
                ActiveStanceIndex: index,
                StanceCount: stancesComp.Stances.Count,
                Assist: stance.Assist ?? weaponComp.Assist,
                CoinStatusEffects: stance.CoinStatusEffects ?? weaponComp.CoinStatusEffects);
        }

        return new EffectiveClashStats(
            BasePower: weaponComp.BasePower,
            CoinPower: weaponComp.CoinPower,
            CoinCount: weaponComp.CoinCount,
            WindupDuration: weaponComp.WindupDuration,
            SinAffinity: weaponComp.SinAffinity,
            MaxDamage: weaponComp.MaxDamage,
            ClashDamageType: weaponComp.ClashDamageType,
            StanceName: null,
            ActiveStanceIndex: 0,
            StanceCount: 0,
            Assist: weaponComp.Assist,
            CoinStatusEffects: weaponComp.CoinStatusEffects);
    }

    private void OnExamined(Entity<ClashWeaponComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var stats = GetEffectiveStats(ent.Owner, ent.Comp);
        if (stats.StanceName is { } stanceName)
        {
            args.PushMarkup(Loc.GetString(
                "city-clash-examine-stance",
                ("stance", Loc.GetString(stanceName))));
        }

        args.PushMarkup(Loc.GetString(
            "city-clash-examine-stats",
            ("base", stats.BasePower),
            ("coin", stats.CoinPower),
            ("coins", stats.CoinCount)));

        if (stats.Assist.HasAnyStat)
        {
            var summary = FormatAssistSummary(stats.Assist);
            if (!string.IsNullOrEmpty(summary))
            {
                args.PushMarkup(Loc.GetString(
                    "city-clash-examine-assist",
                    ("stats", summary)));
            }
        }
    }
}
