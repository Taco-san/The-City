using Content.Shared.Damage.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Combat.StatusEffects;

/// <summary>
/// Marker component for the Rupture clash status effect.
/// On a clash loss, each hit taken deals bonus HP damage equal to Amount and consumes 1 Count.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CityRuptureStatusEffectComponent : Component
{
    [DataField]
    public ProtoId<DamageTypePrototype> DamageType = "Cellular";
}
