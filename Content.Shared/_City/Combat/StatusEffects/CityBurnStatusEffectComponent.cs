using Content.Shared.Damage.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._City.Combat.StatusEffects;

/// <summary>
/// Marker component for the Burn clash status effect.
/// On a clash loss, deals Heat HP damage equal to Amount once for the lost clash and consumes 1 Count.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CityBurnStatusEffectComponent : Component
{
    [DataField]
    public ProtoId<DamageTypePrototype> DamageType = "Heat";
}
