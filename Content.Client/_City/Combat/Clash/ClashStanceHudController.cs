using Content.Client.Gameplay;
using Content.Client.Hands.Systems;
using Content.Client.UserInterface.Systems.Gameplay;
using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Content.Shared._City.Combat.Clash;
using Content.Shared._City.Input;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Mounts <see cref="ClashStanceHudControl"/> and <see cref="ClashRollHudControl"/> directly above the hands hotbar.
/// During an active clash involving the local player, swaps the stance HUD out to show the live clash rolling HUD.
/// </summary>
public sealed partial class ClashStanceHudController : UIController, IOnStateEntered<GameplayState>, IOnStateExited<GameplayState>
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IComponentFactory _components = default!;

    [UISystemDependency] private readonly HandsSystem? _hands = default;
    [UISystemDependency] private readonly SharedClashStanceSystem? _stances = default;

    private BoxContainer? _rootContainer;
    private ClashCoinEffectHudControl? _effectHud;
    private ClashStanceHudControl? _hud;
    private ClashRollHudControl? _clashHud;

    private EntityUid? _lastEntity;
    private EffectiveClashStats? _lastStats;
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

        if (_hud == null)
        {
            _hud = new ClashStanceHudControl();
            _hud.OnCoinHoverChanged += HandleCoinHoverChanged;
        }

        _effectHud ??= new ClashCoinEffectHudControl(_entities, _prototypes, _components);
        _clashHud ??= new ClashRollHudControl();

        if (_rootContainer == null)
        {
            _rootContainer = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                HorizontalAlignment = Control.HAlignment.Center,
                MouseFilter = Control.MouseFilterMode.Ignore,
            };
        }

        if (_effectHud.Parent != _rootContainer)
        {
            _effectHud.Orphan();
            _rootContainer.AddChild(_effectHud);
        }

        if (_hud.Parent != _rootContainer)
        {
            _hud.Orphan();
            _rootContainer.AddChild(_hud);
        }

        if (_clashHud.Parent != _rootContainer)
        {
            _clashHud.Orphan();
            _rootContainer.AddChild(_clashHud);
        }

        if (_rootContainer.Parent != container)
        {
            _rootContainer.Orphan();
            container.AddChild(_rootContainer);
        }

        // Place immediately above Hotbar (the last child) and below storage containers.
        if (container.ChildCount >= 2)
            _rootContainer.SetPositionInParent(container.ChildCount - 2);

        ResetCache();
    }

    private void UnmountHud()
    {
        _hud?.ClearHover();
        if (_effectHud != null)
            _effectHud.Visible = false;
        _rootContainer?.Orphan();
        ResetCache();
    }

    private void HandleCoinHoverChanged(int? coinIndex)
    {
        if (_effectHud == null)
            return;

        if (coinIndex is { } index && _lastStats is { } stats && _hud is { Visible: true })
        {
            _effectHud.UpdateCoin(stats, index);
            _effectHud.Visible = true;
        }
        else
        {
            _effectHud.Visible = false;
        }
    }

    private void ResetCache()
    {
        _lastEntity = null;
        _lastStats = null;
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

        if (_rootContainer?.Parent == null)
        {
            MountHud();
            if (_rootContainer?.Parent == null)
                return;
        }

        var viewer = _player.LocalSession?.AttachedEntity;
        if (ClashVisualHelper.TryGetLocalClash(_entities, viewer, out var localClash))
        {
            if (_hud != null && (_lastVisible || _hud.Visible))
            {
                _hud.ClearHover();
                _hud.Visible = false;
                ResetCache();
            }

            if (_effectHud != null && _effectHud.Visible)
                _effectHud.Visible = false;

            if (_clashHud != null)
            {
                _clashHud.UpdateClash(_entities, localClash, _timing.CurTime);
                _clashHud.Visible = true;
            }
            return;
        }

        if (_clashHud != null && _clashHud.Visible)
            _clashHud.Visible = false;

        var held = _hands.GetActiveHandEntity();
        if (held == null || !_entities.TryGetComponent<ClashWeaponComponent>(held.Value, out var weaponComp))
        {
            if (_lastVisible && _hud != null)
            {
                _hud.ClearHover();
                _hud.Visible = false;
                ResetCache();
            }

            if (_effectHud != null && _effectHud.Visible)
                _effectHud.Visible = false;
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
        _lastStats = stats;
        _lastStanceName = stats.StanceName;
        _lastStanceIndex = stats.ActiveStanceIndex;
        _lastStanceCount = stats.StanceCount;
        _lastBasePower = stats.BasePower;
        _lastCoinPower = stats.CoinPower;
        _lastCoinCount = stats.CoinCount;
        _lastKeyHint = keyHint;
        _lastVisible = true;

        if (_hud != null)
        {
            _hud.UpdateStats(stats, keyHint);
            _hud.Visible = true;
        }
    }
}
