using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One audit pass after a restored-world load (a plain rewind, a Re-Fly start or a Discard
    /// Re-fly, todo REWIND-RESTORED-WORLD-PHASE-3 item 2): a kerbal named in the crew of two or
    /// more vessels in the world is a defect (the restored save's copy and a Parsek spawn both
    /// carry him), and so is a crew kerbal the roster calls Assigned whom no vessel carries (a
    /// removal or copy that moved crew without freeing him). The audit only reports: one Warn
    /// per such kerbal and one summary line. A scene change inside its delay carries it to the
    /// next scene; a cold load (another world) skips it with an Info.
    /// </summary>
    internal static class KerbalOccupancyAudit
    {
        internal const string Tag = "RestoredWorld";
        internal const float DelaySeconds = 10f;
        internal const int MaxWarnings = 20;

        private static bool armed;
        private static float armedAtRealtime = -1f;
        private static string armedContext;
        private static int carriedScenes;

        /// <summary>One vessel's crew, as the audit reads it.</summary>
        internal struct VesselCrew
        {
            public string VesselLabel;
            public IList<string> CrewNames;
        }

        /// <summary>
        /// Pure: every kerbal named on two or more distinct vessels, with the labels of the
        /// vessels that name him, in first-seen order. A name repeated within one vessel's
        /// list counts once.
        /// </summary>
        internal static List<KeyValuePair<string, List<string>>> FindKerbalsOnSeveralVessels(
            IList<VesselCrew> vessels)
        {
            var byName = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var order = new List<string>();
            if (vessels != null)
            {
                for (int v = 0; v < vessels.Count; v++)
                {
                    IList<string> crew = vessels[v].CrewNames;
                    if (crew == null) continue;
                    string label = vessels[v].VesselLabel ?? "(unnamed)";
                    var seenHere = new HashSet<string>(StringComparer.Ordinal);
                    for (int c = 0; c < crew.Count; c++)
                    {
                        string name = crew[c];
                        if (string.IsNullOrEmpty(name) || !seenHere.Add(name)) continue;
                        if (!byName.TryGetValue(name, out List<string> labels))
                        {
                            labels = new List<string>();
                            byName[name] = labels;
                            order.Add(name);
                        }
                        labels.Add(label);
                    }
                }
            }
            var result = new List<KeyValuePair<string, List<string>>>();
            for (int i = 0; i < order.Count; i++)
                if (byName[order[i]].Count >= 2)
                    result.Add(new KeyValuePair<string, List<string>>(order[i], byName[order[i]]));
            return result;
        }

        /// <summary>
        /// Pure: whether the no-seat check reads a roster kerbal: an Assigned kerbal of type
        /// Crew. Stock makes the kerbal of a rescue or tourism contract Unowned or Tourist and
        /// Assigned with no seat when it generates the contract (KSP 1.12.5
        /// <c>Contracts.Templates.RecoverAsset</c>), and Parsek defers a rescue kerbal's vessel
        /// to the next Space Center or Tracking Station visit, so only Crew is a finding.
        /// </summary>
        internal static bool IsAuditedForNoSeat(
            string name, ProtoCrewMember.KerbalType type, ProtoCrewMember.RosterStatus status)
        {
            return !string.IsNullOrEmpty(name)
                && type == ProtoCrewMember.KerbalType.Crew
                && status == ProtoCrewMember.RosterStatus.Assigned;
        }

        /// <summary>
        /// Pure: every name in <paramref name="assignedNames"/> (the roster's Assigned crew)
        /// that no vessel's crew names, in the given order, without repeats.
        /// </summary>
        internal static List<string> FindAssignedWithoutSeat(IList<string> assignedNames, IList<VesselCrew> vessels)
        {
            var aboard = new HashSet<string>(StringComparer.Ordinal);
            if (vessels != null)
                for (int v = 0; v < vessels.Count; v++)
                {
                    IList<string> crew = vessels[v].CrewNames;
                    for (int c = 0; crew != null && c < crew.Count; c++)
                        if (!string.IsNullOrEmpty(crew[c]))
                            aboard.Add(crew[c]);
                }
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (assignedNames != null)
                for (int i = 0; i < assignedNames.Count; i++)
                {
                    string name = assignedNames[i];
                    if (string.IsNullOrEmpty(name) || !seen.Add(name) || aboard.Contains(name))
                        continue;
                    result.Add(name);
                }
            return result;
        }

        /// <summary>Runs the pure finders and logs: one Warn per kerbal (capped per finding),
        /// one summary. Returns the number of findings.</summary>
        internal static int Report(IList<VesselCrew> vessels, string context, IList<string> assignedNames = null)
        {
            List<KeyValuePair<string, List<string>>> doubled = FindKerbalsOnSeveralVessels(vessels);
            List<string> noSeat = FindAssignedWithoutSeat(assignedNames, vessels);
            int crewSeats = 0;
            if (vessels != null)
                for (int i = 0; i < vessels.Count; i++)
                    crewSeats += vessels[i].CrewNames?.Count ?? 0;
            for (int i = 0; i < doubled.Count && i < MaxWarnings; i++)
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Kerbal on several vessels after a restored-world load ({0}): '{1}' is crew of {2} vessels: {3}",
                    context ?? "(none)", doubled[i].Key, doubled[i].Value.Count, string.Join(", ", doubled[i].Value.ToArray())));
            }
            for (int i = 0; i < noSeat.Count && i < MaxWarnings; i++)
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Kerbal Assigned with no seat after a restored-world load ({0}): '{1}' is Assigned on the roster " +
                    "and no vessel carries him",
                    context ?? "(none)", noSeat[i]));
            }
            bool capped = doubled.Count > MaxWarnings || noSeat.Count > MaxWarnings;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Kerbal occupancy audit ({0}): vessels={1} crewSeats={2} onSeveralVessels={3} assignedNoSeat={4}{5}",
                context ?? "(none)", vessels?.Count ?? 0, crewSeats, doubled.Count, noSeat.Count,
                capped ? " (warnings capped at " + MaxWarnings.ToString(CultureInfo.InvariantCulture) + " each)" : ""));
            return doubled.Count + noSeat.Count;
        }

        /// <summary>Arms the audit for the restored-world load now in progress; the delay
        /// counts from the first tick after it. <paramref name="context"/> names the load.</summary>
        internal static void Arm(string context = null)
        {
            armed = true;
            armedAtRealtime = -1f;
            armedContext = context ?? "restored world";
            carriedScenes = 0;
        }

        /// <summary>Disarmed, nothing pending: a load the audit is not carried across, and tests.</summary>
        internal static void ResetForLoad()
        {
            armed = false;
            armedAtRealtime = -1f;
            armedContext = null;
            carriedScenes = 0;
        }

        /// <summary>What a load does with an audit still waiting for its delay.</summary>
        internal enum PendingAtLoad
        {
            /// <summary>Nothing was waiting.</summary>
            None,
            /// <summary>A scene change of the same world: the audit runs in the next scene.</summary>
            Carried,
            /// <summary>A cold load replaced the world: the audit is skipped, with an Info.</summary>
            Skipped,
            /// <summary>The load is itself a restored-world load: its own audit replaces it.</summary>
            Replaced
        }

        /// <summary>Pure: the fate of a waiting audit at a load.</summary>
        internal static PendingAtLoad DecidePendingAtLoad(bool pending, bool restoredWorldLoad, bool coldLoad)
        {
            if (!pending)
                return PendingAtLoad.None;
            if (restoredWorldLoad)
                return PendingAtLoad.Replaced;
            return coldLoad ? PendingAtLoad.Skipped : PendingAtLoad.Carried;
        }

        /// <summary>
        /// Every <c>ParsekScenario.OnLoad</c> calls this: an audit still waiting for its delay is
        /// carried to the next scene (a scene change) or skipped with an Info (a cold load: the
        /// world is not the restored one); then a restored-world load
        /// (<paramref name="restoredWorldContext"/> non-null) arms its own.
        /// </summary>
        internal static PendingAtLoad OnScenarioLoad(string restoredWorldContext, bool coldLoad)
        {
            PendingAtLoad fate = DecidePendingAtLoad(armed, restoredWorldContext != null, coldLoad);
            switch (fate)
            {
                case PendingAtLoad.Carried:
                    ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                        "Kerbal occupancy audit ({0}) carried to the next scene: a scene change came inside its delay " +
                        "(carried={1})", armedContext ?? "(none)", carriedScenes + 1));
                    break;
                case PendingAtLoad.Skipped:
                    ParsekLog.Info(Tag, "Kerbal occupancy audit (" + (armedContext ?? "(none)") + ") skipped: a cold " +
                        "load replaced the restored world before its delay ended");
                    break;
                case PendingAtLoad.Replaced:
                    ParsekLog.Verbose(Tag, "Kerbal occupancy audit (" + (armedContext ?? "(none)") + ") replaced by the " +
                        "audit of the restored-world load now starting (" + restoredWorldContext + ")");
                    break;
            }
            if (fate == PendingAtLoad.Carried)
            {
                carriedScenes++;
                armedAtRealtime = -1f;
            }
            else
            {
                ResetForLoad();
            }
            if (restoredWorldContext != null)
                Arm(restoredWorldContext);
            return fate;
        }

        internal static bool IsArmedForTesting => armed;

        /// <summary>Per-frame: runs the audit once, <see cref="DelaySeconds"/> of real time after
        /// the first tick of an armed restored-world load (the spawns of its first frames are in).
        /// <paramref name="readVesselCrew"/> is the live read (<c>ParsekScenario</c>'s, which
        /// leaves ghost map vessels out); it is called only when the audit runs.</summary>
        internal static void TickAfterRestoredWorldLoad(float realtimeNow, Func<List<VesselCrew>> readVesselCrew,
            Func<List<string>> readAssignedNames = null)
        {
            if (!armed)
                return;
            if (armedAtRealtime < 0f)
            {
                armedAtRealtime = realtimeNow;
                return;
            }
            if (realtimeNow - armedAtRealtime < DelaySeconds)
                return;
            armed = false;
            armedAtRealtime = -1f;
            string context = armedContext ?? "restored world";
            if (carriedScenes > 0)
                context += string.Format(CultureInfo.InvariantCulture, ", after {0} scene change(s)", carriedScenes);
            armedContext = null;
            carriedScenes = 0;
            List<VesselCrew> vessels;
            List<string> assigned = null;
            try
            {
                vessels = readVesselCrew != null ? readVesselCrew() : null;
                assigned = readAssignedNames != null ? readAssignedNames() : null;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Kerbal occupancy audit could not read the vessels: "
                    + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            if (vessels == null)
                return;
            Report(vessels, context, assigned);
        }
    }
}
