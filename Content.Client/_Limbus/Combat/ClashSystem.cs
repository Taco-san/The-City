using Content.Shared._Limbus.Combat;
using Robust.Client.Graphics;

namespace Content.Client._Limbus.Combat;

/// <summary>
/// Client half of the clash system. The shared base predicts the AttemptMeleeEvent cancellation;
/// this adds the wind-up telegraph and clash roll overlays.
/// </summary>
public sealed partial class ClashSystem : SharedClashSystem
{
    [Dependency] private IOverlayManager _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new ClashTelegraphOverlay());
        _overlay.AddOverlay(new ClashRollOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ClashTelegraphOverlay>();
        _overlay.RemoveOverlay<ClashRollOverlay>();
    }
}
