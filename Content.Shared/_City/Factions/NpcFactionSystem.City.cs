#pragma warning disable IDE0130

using Content.Shared.NPC.Components;

namespace Content.Shared.NPC.Systems;

public sealed partial class NpcFactionSystem
{
    /// <summary>
    /// Returns true if either entity's cached hostile factions overlap with the other entity's factions,
    /// provided they are not friendly to one another.
    /// </summary>
    public bool IsEntityHostile(Entity<NpcFactionMemberComponent?> ent, Entity<NpcFactionMemberComponent?> other)
    {
        if (!Resolve(ent, ref ent.Comp, false) || !Resolve(other, ref other.Comp, false))
            return false;

        if (IsEntityFriendly(ent, other))
            return false;

        return ent.Comp.HostileFactions.Overlaps(other.Comp.Factions) ||
               other.Comp.HostileFactions.Overlaps(ent.Comp.Factions);
    }
}
