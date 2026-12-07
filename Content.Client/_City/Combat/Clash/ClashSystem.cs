using Robust.Client.Graphics;

namespace Content.Client._City.Combat.Clash;

/// <summary>
/// Client half of the clash system. The shared base predicts the AttemptMeleeEvent cancellation;
/// this adds the wind-up telegraph, clash roll overlays, and defender guard animation.
/// </summary>
public sealed partial class ClashSystem : Content.Shared._City.Combat.Clash.SharedClashSystem
{
    [Dependency] private IOverlayManager _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new ClashHighlightOverlay());
        _overlay.AddOverlay(new ClashTelegraphOverlay());
        _overlay.AddOverlay(new ClashRollOverlay());

        InitializeAnimations();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ClashHighlightOverlay>();
        _overlay.RemoveOverlay<ClashTelegraphOverlay>();
        _overlay.RemoveOverlay<ClashRollOverlay>();
    }
}
