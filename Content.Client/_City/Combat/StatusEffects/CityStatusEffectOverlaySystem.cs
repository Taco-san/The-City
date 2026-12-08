using Robust.Client.Graphics;

namespace Content.Client._City.Combat.StatusEffects;

/// <summary>
/// Registers the world-to-screen status effect overlay beneath entities.
/// </summary>
public sealed partial class CityStatusEffectOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new CityStatusEffectOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<CityStatusEffectOverlay>();
    }
}
