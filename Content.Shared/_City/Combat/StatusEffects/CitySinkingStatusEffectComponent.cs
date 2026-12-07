using Robust.Shared.GameStates;

namespace Content.Shared._City.Combat.StatusEffects;

/// <summary>
/// Marker component for the Sinking clash status effect.
/// On a clash loss, each hit taken deals Sanity (SP) damage equal to Amount and consumes 1 Count.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CitySinkingStatusEffectComponent : Component;
