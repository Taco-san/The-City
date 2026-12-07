using Robust.Shared.Serialization;

namespace Content.Shared._City.Combat.Clash;

/// <summary>
/// Sent by the server when a fighter loses a non-final clash round and braces their blade in a guard stance.
/// </summary>
[Serializable, NetSerializable]
public sealed class ClashGuardEvent : EntityEventArgs
{
    public NetEntity Defender;
    public NetEntity Weapon;
    public Angle Direction;
    public bool Flip;
    public float Duration;

    public ClashGuardEvent(NetEntity defender, NetEntity weapon, Angle direction, bool flip, float duration)
    {
        Defender = defender;
        Weapon = weapon;
        Direction = direction;
        Flip = flip;
        Duration = duration;
    }
}
