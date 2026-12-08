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
        /// <summary>One ghost map vessel as the carrier decision sees it.</summary>
        internal struct Member
        {
            public uint Pid;

            /// <summary>The committed index of the recording behind the vessel.</summary>
            public int RecordingIndex;

            /// <summary>The replayed vessel the member belongs to (<see cref="ResolveGroupKey"/>),
            /// null when it is its own group.</summary>
            public string GroupKey;

            /// <summary>False when the loop clock hides the member this frame.</summary>
            public bool InWindow;
        }

        /// <summary>
        /// PURE: the group a recording's map vessel shares its icon with. Only a loop replay
        /// groups (a non-looped chain already keeps one map vessel, re-pointed at each seam, map
        /// icons step 9): its chain when it has one, else, for a descent-set member of a mission
        /// loop unit, that unit's descent set. Null for every other recording.
        /// </summary>
        internal static string ResolveGroupKey(
            bool loopReplay, string chainId, bool descentSetMember, int unitOwnerIndex)
        {
            if (!loopReplay)
                return null;
            if (!string.IsNullOrEmpty(chainId))
                return "chain:" + chainId;
            if (descentSetMember)
                return "descent:" + unitOwnerIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return null;
        }

        /// <summary>
        /// PURE: the visibility of every member, written into <paramref name="result"/> (cleared
        /// first). A member outside its window is <see cref="GhostIconGroupVisibility.LoopHidden"/>;
        /// an in-window member with no group is shown; in a group of in-window members exactly one
        /// is shown, the one at <paramref name="descentCarrierIndex"/> when it is among them, else
        /// the one with the highest committed index, and the others are
        /// <see cref="GhostIconGroupVisibility.CarrierHidden"/>. The carrier pid of every group with
        /// an in-window member goes to <paramref name="carrierByGroup"/> (cleared first, may be
        /// null). Returns the number of groups that had more than one in-window member.
        /// </summary>
        internal static int Decide(
            IList<Member> members,
            int descentCarrierIndex,
            Dictionary<uint, GhostIconGroupVisibility> result,
            Dictionary<string, uint> carrierByGroup)
        {
            if (result == null)
                throw new ArgumentNullException(nameof(result));
            result.Clear();
            carrierByGroup?.Clear();
            if (members == null)
                return 0;

            // Pass 1: the carrier per group (index into members).
            var carrier = new Dictionary<string, int>(StringComparer.Ordinal);
            var inWindowCount = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < members.Count; i++)
            {
                Member m = members[i];
                if (!m.InWindow || m.GroupKey == null)
                    continue;
                inWindowCount.TryGetValue(m.GroupKey, out int n);
                inWindowCount[m.GroupKey] = n + 1;
                if (!carrier.TryGetValue(m.GroupKey, out int best)
                    || IsBetterCarrier(m, members[best], descentCarrierIndex))
                    carrier[m.GroupKey] = i;
            }

            // Pass 2: every member's visibility.
            for (int i = 0; i < members.Count; i++)
            {
                Member m = members[i];
                GhostIconGroupVisibility visibility;
                if (!m.InWindow)
                    visibility = GhostIconGroupVisibility.LoopHidden;
                else if (m.GroupKey == null || carrier[m.GroupKey] == i)
                    visibility = GhostIconGroupVisibility.Shown;
                else
                    visibility = GhostIconGroupVisibility.CarrierHidden;
                result[m.Pid] = visibility;
            }

            int contested = 0;
            foreach (var kv in carrier)
            {
                carrierByGroup?.Add(kv.Key, members[kv.Value].Pid);
                if (inWindowCount[kv.Key] > 1)
                    contested++;
            }
            return contested;
        }

        // The descent carrier beats any other member; otherwise the higher committed index wins
        // (ties keep the first, so the answer does not depend on the walk order of equal indices).
        private static bool IsBetterCarrier(Member candidate, Member current, int descentCarrierIndex)
        {
            bool candidateIsDescent = descentCarrierIndex >= 0 && candidate.RecordingIndex == descentCarrierIndex;
            bool currentIsDescent = descentCarrierIndex >= 0 && current.RecordingIndex == descentCarrierIndex;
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
