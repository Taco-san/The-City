using Content.Client.Gameplay;
using Content.Client.Hands.Systems;
using Content.Client.UserInterface.Systems.Gameplay;
using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Content.Shared._City.Combat;
using Content.Shared._City.Input;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Timing;

namespace Content.Client._City.Combat;

/// <summary>
/// Mounts <see cref="ClashStanceHudControl"/> directly above the hands hotbar and updates it
/// whenever the player's active held clash weapon or its active stance changes.
/// </summary>
public sealed class ClashStanceHudController : UIController, IOnStateEntered<GameplayState>, IOnStateExited<GameplayState>
{
    [Dependency] private readonly IEntityManager _entities = default!;
    [Dependency] private readonly IInputManager _input = default!;

    [UISystemDependency] private readonly HandsSystem? _hands = default;
    [UISystemDependency] private readonly SharedClashStanceSystem? _stances = default;

    private ClashStanceHudControl? _hud;

    private EntityUid? _lastEntity;
    private LocId? _lastStanceName;
    private int _lastStanceIndex;
    private int _lastStanceCount;
    private int _lastBasePower;
    private int _lastCoinPower;
    private int _lastCoinCount;
    private string? _lastKeyHint;
    private bool _lastVisible;

    public override void Initialize()
    {
        base.Initialize();

        var gameplayLoad = UIManager.GetUIController<GameplayStateLoadController>();
        gameplayLoad.OnScreenLoad += MountHud;
        gameplayLoad.OnScreenUnload += UnmountHud;
    }

    public void OnStateEntered(GameplayState state)
    {
        MountHud();
    }

    public void OnStateExited(GameplayState state)
    {
        UnmountHud();
    }

    private void MountHud()
    {
        var hotbar = UIManager.GetActiveUIWidgetOrNull<HotbarGui>();
        var container = hotbar?.SingleStorageContainer.Parent;
        if (container == null)
            return;

        _hud ??= new ClashStanceHudControl();
        if (_hud.Parent != container)
        {
            _hud.Orphan();
            container.AddChild(_hud);
        }

        // Place immediately above Hotbar (the last child) and below storage containers.
        if (container.ChildCount >= 2)
            _hud.SetPositionInParent(container.ChildCount - 2);

        ResetCache();
    }

    private void UnmountHud()
    {
        _hud?.Orphan();
        ResetCache();
    }

    private void ResetCache()
    {
        _lastEntity = null;
        _lastStanceName = null;
        _lastStanceIndex = -1;
        _lastStanceCount = -1;
        _lastBasePower = -1;
        _lastCoinPower = -1;
        _lastCoinCount = -1;
        _lastKeyHint = null;
        _lastVisible = false;
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_hands == null || _stances == null)
            return;

        if (_hud?.Parent == null)
        {
            MountHud();
            if (_hud?.Parent == null)
                return;
        }

        var held = _hands.GetActiveHandEntity();
        if (held == null || !_entities.TryGetComponent<ClashWeaponComponent>(held.Value, out var weaponComp))
        {
            if (_lastVisible)
            {
                _hud.Visible = false;
                ResetCache();
            }
            return;
        }

        _entities.TryGetComponent<ClashStancesComponent>(held.Value, out var stancesComp);
        var stats = _stances.GetEffectiveStats(held.Value, weaponComp, stancesComp);
        var keyHint = stats.StanceCount > 1 && _input.TryGetKeyBinding(CityKeyFunctions.SwitchClashStance, out _)
            ? _input.GetKeyFunctionButtonString(CityKeyFunctions.SwitchClashStance)
            : null;

        if (_lastVisible &&
            _lastEntity == held &&
            _lastStanceName == stats.StanceName &&
            _lastStanceIndex == stats.ActiveStanceIndex &&
            _lastStanceCount == stats.StanceCount &&
            _lastBasePower == stats.BasePower &&
            _lastCoinPower == stats.CoinPower &&
            _lastCoinCount == stats.CoinCount &&
            _lastKeyHint == keyHint)
        {
            return;
        }

        _lastEntity = held;
        _lastStanceName = stats.StanceName;
        _lastStanceIndex = stats.ActiveStanceIndex;
        _lastStanceCount = stats.StanceCount;
        _lastBasePower = stats.BasePower;
        _lastCoinPower = stats.CoinPower;
        _lastCoinCount = stats.CoinCount;
        _lastKeyHint = keyHint;
        _lastVisible = true;

        _hud.UpdateStats(stats, keyHint);
        _hud.Visible = true;
    }
}
