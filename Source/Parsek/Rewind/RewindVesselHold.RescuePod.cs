using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The release half of the rescue pickup hold (owner ruling 2026-11-30, interview answer
    /// Q4; todo REWOUND-RESCUE-POD-STAYS-LIVE). A rewind past a committed rescue holds the
    /// stranded vessel the rescued kerbal came from (<see cref="ReFlyInvokeHold.EvidenceRescue"/>,
    /// <see cref="ReFlyInvokeHold.CollectRescuePickupClaims"/>): it leaves the world and the
    /// flight scene draws its hold ghost until the pickup. No committed recording flies it, so
    /// nothing would bring it back; once the clock reaches the pickup it returns as the real,
    /// empty derelict the committed timeline left behind: the rewind save's copy of it, with the
    /// same identity, minus every kerbal a committed rescue took out of it.
    /// </summary>
    internal static partial class RewindVesselHold
    {
        /// <summary>
        /// Pure: true when <paramref name="hold"/> is a rescue pickup hold the clock has
        /// reached: rescue evidence, a rewind-save copy to bring back, no committed recording
        /// flying the vessel (that recording's own end spawn brings it back) and the first
        /// claim at or before <paramref name="nowUT"/>.
        /// </summary>
        internal static bool IsRescuePodDue(Hold hold, double nowUT)
        {
            ReFlyHoldEntry entry = hold?.Entry;
            if (entry == null || entry.Pid == 0u || hold.Snapshot == null) return false;
            if (!string.Equals(entry.Evidence, ReFlyInvokeHold.EvidenceRescue, StringComparison.Ordinal))
                return false;
            if (entry.FlyingRecordingIds != null && entry.FlyingRecordingIds.Count > 0) return false;
            if (double.IsNaN(nowUT) || double.IsNaN(entry.FirstClaimUT)) return false;
            return entry.FirstClaimUT <= nowUT;
        }

        /// <summary>Pure: whether any of <paramref name="holds"/> <see cref="IsRescuePodDue"/>.</summary>
        internal static bool HasDueRescuePod(IReadOnlyList<Hold> holds, double nowUT)
        {
            if (holds == null) return false;
            for (int i = 0; i < holds.Count; i++)
                if (IsRescuePodDue(holds[i], nowUT)) return true;
            return false;
        }

        /// <summary>
        /// Pure: the kerbals seated in <paramref name="snapshot"/> (its PART <c>crew</c> values)
        /// that <paramref name="isRescued"/> names, the crew the released derelict leaves out.
        /// </summary>
        internal static HashSet<string> CollectRescuedCrew(ConfigNode snapshot, Func<string, bool> isRescued)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            if (snapshot == null || isRescued == null) return result;
            ConfigNode[] parts = snapshot.GetNodes("PART");
            for (int p = 0; p < parts.Length; p++)
            {
                string[] crew = parts[p].GetValues("crew");
                for (int c = 0; c < crew.Length; c++)
                    if (!string.IsNullOrEmpty(crew[c]) && isRescued(crew[c]))
                        result.Add(crew[c]);
            }
            return result;
        }

        /// <summary>
        /// Releases every due rescue pickup hold of <see cref="Holds"/>:
        /// <paramref name="prepare"/> lets the scene drop its hold ghost for the pid, then
        /// <paramref name="spawn"/> brings the rewind-save copy back without the rescued crew
        /// (returns the spawned pid, 0 on failure), and the hold is dropped either way, so a
        /// failed spawn is logged once and never retried every frame. Returns how many spawned.
        /// </summary>
        internal static int ReleaseDueRescuePods(
            double nowUT,
            Func<string, bool> isRescued,
            Action<uint> prepare,
            Func<Hold, HashSet<string>, uint> spawn)
        {
            IReadOnlyList<Hold> holds = Holds;
            if (spawn == null || !HasDueRescuePod(holds, nowUT)) return 0;
            var due = new List<Hold>();
            for (int i = 0; i < holds.Count; i++)
                if (IsRescuePodDue(holds[i], nowUT)) due.Add(holds[i]);

            int released = 0, failed = 0;
            for (int i = 0; i < due.Count; i++)
            {
                Hold hold = due[i];
                uint pid = hold.Entry.Pid;
                HashSet<string> leftOut = CollectRescuedCrew(hold.Snapshot, isRescued);
                prepare?.Invoke(pid);
                uint spawnedPid = 0u;
                try
                {
                    spawnedPid = spawn(hold, leftOut);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(RewindVesselHold.Tag, string.Format(ic,
                        "Rescue pod release: spawn of pid={0} threw {1}: {2}", pid, ex.GetType().Name, ex.Message));
                    spawnedPid = 0u;
                }
                string crewText = leftOut.Count > 0 ? string.Join(",", new List<string>(leftOut).ToArray()) : "(none)";
                if (spawnedPid != 0u)
                {
                    released++;
                    ParsekLog.Info(RewindVesselHold.Tag, string.Format(ic,
                        "Rescue pod released as its empty derelict: '{0}' pid={1} spawnedPid={2} pickupUT={3:F1} " +
                        "nowUT={4:F1} crewLeftOut={5} recording={6}",
                        hold.VesselName ?? "(unnamed)", pid, spawnedPid, hold.Entry.FirstClaimUT, nowUT,
                        crewText, hold.Entry.RecordingId ?? "(none)"));
                }
                else
                {
                    failed++;
                    ParsekLog.Warn(RewindVesselHold.Tag, string.Format(ic,
                        "Rescue pod release failed: '{0}' pid={1} pickupUT={2:F1} crewLeftOut={3}; the hold is " +
                        "dropped and the derelict is not brought back",
                        hold.VesselName ?? "(unnamed)", pid, hold.Entry.FirstClaimUT, crewText));
                }
                Remove(pid, spawnedPid != 0u ? "rescue-pod-released" : "rescue-pod-release-failed");
            }
            ParsekLog.Info(RewindVesselHold.Tag, string.Format(ic,
                "Rescue pod release pass: due={0} released={1} failed={2} nowUT={3:F1}",
                due.Count, released, failed, nowUT));
            return released;
        }
    }
}
