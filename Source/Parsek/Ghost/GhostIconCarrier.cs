using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Why the placement pass keeps a ghost map vessel Hidden on purpose (map icons plan step 10):
    /// the vessel is kept, not removed, so it is not rebuilt every loop cycle, and while it is
    /// Hidden it leaves stock's lists (the Tracking Station rows and the filter counts).
    /// </summary>
    internal enum GhostIconGroupVisibility
    {
        /// <summary>The ghost shows as its own mode decides (the carrier of its group, or not in
        /// a group).</summary>
        Shown = 0,

        /// <summary>A looped member outside its loop window this cycle: nothing of it replays
        /// now.</summary>
        LoopHidden = 1,

        /// <summary>Another member of the same replayed vessel carries the group's one icon this
        /// frame.</summary>
        CarrierHidden = 2,
    }

    /// <summary>
    /// The icon-carrier decision of the map icons plan, step 10: one map icon per replayed vessel.
    /// A looped recording chain, and a mission loop unit's descent set, replay one vessel through
    /// several recordings, each with its own ghost map vessel; at a seam, and across overlapping
    /// descent windows, two of them are in their windows on the same frame. The decision picks one
    /// carrier per group (the in-window descent carrier, else the in-window member with the highest
    /// committed index: the rule the plain markers' chain-tip dedupe already reads) and hides the
    /// rest; a member outside its loop window is hidden whatever its group. Pure: no Unity, no
    /// store reads.
    /// </summary>
    internal static class GhostIconCarrier
    {
        /// <summary>What a group key groups by.</summary>
        internal enum GroupKind : byte
        {
            /// <summary>Not in a group: the member keeps its own icon.</summary>
            None = 0,

            /// <summary>A looped recording chain (<see cref="GroupKey.ChainId"/>).</summary>
            Chain = 1,

            /// <summary>A mission loop unit's descent set (<see cref="GroupKey.UnitOwnerIndex"/>).</summary>
            Descent = 2,
        }

        /// <summary>
        /// The replayed vessel a member shares its icon with. A value, so the per-frame carrier
        /// decision builds no string to key its groups by (the chain id is the recording's own
        /// string); <see cref="ToString"/> spells it <c>chain:&lt;id&gt;</c> /
        /// <c>descent:&lt;owner&gt;</c> for the log lines that name a group.
        /// </summary>
        internal readonly struct GroupKey : IEquatable<GroupKey>
        {
            public readonly GroupKind Kind;
            public readonly string ChainId;
            public readonly int UnitOwnerIndex;

            private GroupKey(GroupKind kind, string chainId, int unitOwnerIndex)
            {
                Kind = kind;
                ChainId = chainId;
                UnitOwnerIndex = unitOwnerIndex;
            }

            /// <summary>The key of a member in no group.</summary>
            public static readonly GroupKey None = default(GroupKey);

            public static GroupKey Chain(string chainId) => new GroupKey(GroupKind.Chain, chainId, -1);

            public static GroupKey Descent(int unitOwnerIndex) => new GroupKey(GroupKind.Descent, null, unitOwnerIndex);

            public bool IsNone => Kind == GroupKind.None;

            public bool Equals(GroupKey other)
            {
                if (Kind != other.Kind)
                    return false;
                switch (Kind)
                {
                    case GroupKind.Chain: return string.Equals(ChainId, other.ChainId, StringComparison.Ordinal);
                    case GroupKind.Descent: return UnitOwnerIndex == other.UnitOwnerIndex;
                    default: return true;
                }
            }

            public override bool Equals(object obj) => obj is GroupKey other && Equals(other);

            public override int GetHashCode()
            {
                switch (Kind)
                {
                    case GroupKind.Chain: return StringComparer.Ordinal.GetHashCode(ChainId ?? string.Empty) * 31 + 1;
                    case GroupKind.Descent: return UnitOwnerIndex * 31 + 2;
                    default: return 0;
                }
            }

            public static bool operator ==(GroupKey a, GroupKey b) => a.Equals(b);

            public static bool operator !=(GroupKey a, GroupKey b) => !a.Equals(b);

            public override string ToString()
            {
                switch (Kind)
                {
                    case GroupKind.Chain: return "chain:" + ChainId;
                    case GroupKind.Descent:
                        return "descent:" + UnitOwnerIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    default: return "-";
                }
            }
        }

        /// <summary>The comparer the carrier decision's group dictionaries use (no boxing).</summary>
        internal sealed class GroupKeyComparer : IEqualityComparer<GroupKey>
        {
            public static readonly GroupKeyComparer Instance = new GroupKeyComparer();

            public bool Equals(GroupKey x, GroupKey y) => x.Equals(y);

            public int GetHashCode(GroupKey key) => key.GetHashCode();
        }

        /// <summary>One ghost map vessel as the carrier decision sees it.</summary>
        internal struct Member
        {
            public uint Pid;

            /// <summary>The committed index of the recording behind the vessel.</summary>
            public int RecordingIndex;

            /// <summary>The replayed vessel the member belongs to (<see cref="ResolveGroupKey"/>),
            /// <see cref="GroupKey.None"/> when it is its own group.</summary>
            public GroupKey GroupKey;

            /// <summary>False when the loop clock hides the member this frame.</summary>
            public bool InWindow;

            /// <summary>The row of a further ship of a looped flight that carries that ship's descent
            /// icon (<see cref="GhostPlaybackLogic.IsDescentIconCarrierOfItsShip"/>): it beats the other
            /// rows of its ship as the descent carrier index beats the recorded flight's.</summary>
            public bool CarriesShipDescent;
        }

        /// <summary>
        /// The per-group tally <see cref="Decide"/> keeps while it walks the members: the index
        /// (into the member list) of the group's carrier so far and its in-window member count.
        /// The caller owns the dictionary so a per-frame decision allocates nothing.
        /// </summary>
        internal struct GroupTally
        {
            public int Carrier;
            public int InWindowCount;
        }

        /// <summary>
        /// PURE: the group a recording's map vessel shares its icon with. Only a loop replay
        /// groups (a non-looped chain already keeps one map vessel, re-pointed at each seam, map
        /// icons step 9): its chain when it has one, else, for a descent-set member of a mission
        /// loop unit, that unit's descent set. <see cref="GroupKey.None"/> for every other
        /// recording.
        /// </summary>
        internal static GroupKey ResolveGroupKey(
            bool loopReplay, string chainId, bool descentSetMember, int unitOwnerIndex)
        {
            if (!loopReplay)
                return GroupKey.None;
            if (!string.IsNullOrEmpty(chainId))
                return GroupKey.Chain(chainId);
            if (descentSetMember)
                return GroupKey.Descent(unitOwnerIndex);
            return GroupKey.None;
        }

        /// <summary>
        /// PURE: the visibility of every member, written into <paramref name="result"/> (cleared
        /// first). A member outside its window is <see cref="GhostIconGroupVisibility.LoopHidden"/>;
        /// an in-window member with no group is shown; in a group of in-window members exactly one
        /// is shown, the one at <paramref name="descentCarrierIndex"/> when it is among them, else
        /// the one with the highest committed index, and the others are
        /// <see cref="GhostIconGroupVisibility.CarrierHidden"/>. The carrier pid of every group with
        /// an in-window member goes to <paramref name="carrierByGroup"/> (cleared first, may be
        /// null). <paramref name="tallyScratch"/> is the caller's working dictionary (cleared
        /// first; build it with <see cref="GroupKeyComparer.Instance"/>), so a per-frame call
        /// allocates nothing once the dictionaries have grown. Returns the number of groups that
        /// had more than one in-window member.
        /// </summary>
        internal static int Decide(
            IList<Member> members,
            int descentCarrierIndex,
            Dictionary<uint, GhostIconGroupVisibility> result,
            Dictionary<GroupKey, uint> carrierByGroup,
            Dictionary<GroupKey, GroupTally> tallyScratch)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));
            if (tallyScratch == null)
                throw new ArgumentNullException(nameof(tallyScratch));
            result.Clear();
            carrierByGroup?.Clear();
            tallyScratch.Clear();
            if (members == null)
                return 0;

            // Pass 1: the carrier per group (index into members) and its in-window count.
            for (int i = 0; i < members.Count; i++)
            {
                Member m = members[i];
                if (!m.InWindow || m.GroupKey.IsNone)
                    continue;
                if (tallyScratch.TryGetValue(m.GroupKey, out GroupTally tally))
                {
                    tally.InWindowCount++;
                    if (IsBetterCarrier(m, members[tally.Carrier], descentCarrierIndex))
                        tally.Carrier = i;
                }
                else
                {
                    tally = new GroupTally { Carrier = i, InWindowCount = 1 };
                }
                tallyScratch[m.GroupKey] = tally;
            }

            // Pass 2: every member's visibility.
            for (int i = 0; i < members.Count; i++)
            {
                Member m = members[i];
                GhostIconGroupVisibility visibility;
                if (!m.InWindow)
                    visibility = GhostIconGroupVisibility.LoopHidden;
                else if (m.GroupKey.IsNone || tallyScratch[m.GroupKey].Carrier == i)
                    visibility = GhostIconGroupVisibility.Shown;
                else
                    visibility = GhostIconGroupVisibility.CarrierHidden;
                result[m.Pid] = visibility;
            }

            int contested = 0;
            foreach (var kv in tallyScratch)
            {
                carrierByGroup?.Add(kv.Key, members[kv.Value.Carrier].Pid);
                if (kv.Value.InWindowCount > 1)
                    contested++;
            }
            return contested;
        }

        // The descent carrier beats any other member; otherwise the higher committed index wins
        // (ties keep the first, so the answer does not depend on the walk order of equal indices).
        private static bool IsBetterCarrier(Member candidate, Member current, int descentCarrierIndex)
        {
            bool candidateIsDescent = candidate.CarriesShipDescent
                || (descentCarrierIndex >= 0 && candidate.RecordingIndex == descentCarrierIndex);
            bool currentIsDescent = current.CarriesShipDescent
                || (descentCarrierIndex >= 0 && current.RecordingIndex == descentCarrierIndex);
            if (candidateIsDescent != currentIsDescent)
                return candidateIsDescent;
            return candidate.RecordingIndex > current.RecordingIndex;
        }

        /// <summary>
        /// PURE: is a ghost with this visibility dropped from stock's lists (the Tracking Station
        /// rows and the map filter counts)? Every visibility but <see cref="GhostIconGroupVisibility.Shown"/>.
        /// </summary>
        internal static bool IsListHidden(GhostIconGroupVisibility visibility)
        {
            return visibility != GhostIconGroupVisibility.Shown;
        }

        /// <summary>
        /// PURE: removes from <paramref name="rows"/> every entry <paramref name="isListHidden"/>
        /// names and returns how many went. The Tracking Station list filter
        /// (<c>SpaceTracking.ConstructUIList</c>'s Prefix) runs it over <c>trackedVessels</c>.
        /// </summary>
        internal static int RemoveListHidden<T>(List<T> rows, Func<T, bool> isListHidden)
        {
            if (rows == null || isListHidden == null)
                return 0;
            return rows.RemoveAll(r => isListHidden(r));
        }

        /// <summary>What happens to the navigation target or the map camera when the ghost it is on
        /// becomes Hidden.</summary>
        internal enum HiddenHandoff
        {
            /// <summary>It is not on the ghost: nothing moves.</summary>
            None = 0,

            /// <summary>It moves to the vessel that carries the group's icon now (the same
            /// replayed vessel).</summary>
            ToCarrier = 1,

            /// <summary>No carrier is shown: the target is cleared, the camera moves off.</summary>
            Clear = 2,
        }

        /// <summary>
        /// PURE: the hand-off of a target or camera focus that is on a ghost entering Hidden. It
        /// follows the replayed vessel to its group's carrier when one is shown (a different
        /// vessel), else it is cleared.
        /// </summary>
        internal static HiddenHandoff DecideHiddenHandoff(bool onHiddenGhost, uint carrierPid, uint hiddenPid)
        {
            if (!onHiddenGhost)
                return HiddenHandoff.None;
            return carrierPid != 0u && carrierPid != hiddenPid ? HiddenHandoff.ToCarrier : HiddenHandoff.Clear;
        }

        /// <summary>
        /// PURE: the map filter bucket stock's <c>MapViewFiltering.CountVessels</c> counts a vessel
        /// in, by its <c>VesselType</c> as an int (decompiled, KSP 1.12.5: the switch over
        /// Debris, SpaceObject, Unknown, Probe, Relay, Rover, Lander, Ship, Plane, Station, Base,
        /// EVA, Flag, DeployedScienceController; a DeployedSciencePart counts nowhere; any other
        /// value, and a vessel whose type is not known yet, counts as Unknown). Returns the
        /// <c>MapViewFiltering.VesselTypeFilter</c> value as an int, 0 for none.
        /// </summary>
        internal static int ResolveFilterBucket(int vesselType, bool typeKnown)
        {
            if (!typeKnown)
                return FilterUnknown;
            switch (vesselType)
            {
                case 0: return 0x0001;   // Debris -> Debris
                case 1: return 0x0004;   // SpaceObject -> SpaceObjects
                case 2: return FilterUnknown;
                case 3: return 0x0008;   // Probe -> Probes
                case 4: return 0x1000;   // Relay -> Relay
                case 5: return 0x0010;   // Rover -> Rovers
                case 6: return 0x0020;   // Lander -> Landers
                case 7: return 0x0040;   // Ship -> Ships
                case 8: return 0x0800;   // Plane -> Plane
                case 9: return 0x0080;   // Station -> Stations
                case 10: return 0x0100;  // Base -> Bases
                case 11: return 0x0200;  // EVA -> EVAs
                case 12: return 0x0400;  // Flag -> Flags
                case 13: return 0x4000;  // DeployedScienceController
                case 14: return 0;       // DeployedSciencePart: not counted
                default: return FilterUnknown;
            }
        }

        /// <summary>PURE: a filter count with <paramref name="hidden"/> list-hidden ghosts taken
        /// out, never below zero.</summary>
        internal static int SubtractHidden(int count, int hidden)
        {
            if (hidden <= 0)
                return count;
            int left = count - hidden;
            return left < 0 ? 0 : left;
        }

        private const int FilterUnknown = 0x0002;
    }
}
