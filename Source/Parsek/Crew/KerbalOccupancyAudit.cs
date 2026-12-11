using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// One audit pass after a restored-world load (a plain rewind or a Re-Fly start, todo
    /// REWIND-RESTORED-WORLD-PHASE-3 item 2): a kerbal named in the crew of two or more
    /// vessels in the world is a defect (the restored save's copy and a Parsek spawn both
    /// carry him). The audit only reports: one Warn per such kerbal and one summary line.
    /// </summary>
    internal static class KerbalOccupancyAudit
    {
        internal const string Tag = "RestoredWorld";
        internal const float DelaySeconds = 10f;
        internal const int MaxWarnings = 20;

        private static bool armed;
        private static float armedAtRealtime = -1f;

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

        /// <summary>Runs the pure finder and logs: one Warn per kerbal (capped), one summary.</summary>
        internal static int Report(IList<VesselCrew> vessels, string context)
        {
            List<KeyValuePair<string, List<string>>> doubled = FindKerbalsOnSeveralVessels(vessels);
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
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Kerbal occupancy audit ({0}): vessels={1} crewSeats={2} onSeveralVessels={3}{4}",
                context ?? "(none)", vessels?.Count ?? 0, crewSeats, doubled.Count,
                doubled.Count > MaxWarnings ? " (warnings capped at " + MaxWarnings.ToString(CultureInfo.InvariantCulture) + ")" : ""));
            return doubled.Count;
        }

        /// <summary>Arms the audit for the restored-world load now in progress; the delay
        /// counts from the first tick after it.</summary>
        internal static void Arm()
        {
            armed = true;
            armedAtRealtime = -1f;
        }

        /// <summary>Every load starts disarmed; a restored-world load arms it afterwards.</summary>
        internal static void ResetForLoad()
        {
            armed = false;
            armedAtRealtime = -1f;
        }

        internal static bool IsArmedForTesting => armed;

        /// <summary>Per-frame: runs the audit once, <see cref="DelaySeconds"/> of real time after
        /// the first tick of an armed restored-world load (the spawns of its first frames are in).</summary>
        internal static void TickAfterRestoredWorldLoad(float realtimeNow)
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
            List<VesselCrew> vessels;
            try
            {
                vessels = ReadLiveVesselCrewCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Kerbal occupancy audit could not read the vessels: "
                    + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            if (vessels == null)
                return;
            Report(vessels, "restored world");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<VesselCrew> ReadLiveVesselCrewCore()
        {
            if (FlightGlobals.Vessels == null)
                return null;
            var result = new List<VesselCrew>();
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                // A ghost map vessel is one crewless sensor part, so it never adds a name.
                if (v == null)
                    continue;
                List<ProtoCrewMember> crew = v.loaded ? v.GetVesselCrew() : v.protoVessel?.GetVesselCrew();
                if (crew == null || crew.Count == 0)
                    continue;
                var names = new List<string>(crew.Count);
                for (int c = 0; c < crew.Count; c++)
                    if (crew[c] != null) names.Add(crew[c].name);
                result.Add(new VesselCrew
                {
                    VesselLabel = string.Format(CultureInfo.InvariantCulture, "'{0}' pid={1}", v.vesselName, v.persistentId),
                    CrewNames = names,
                });
            }
            return result;
        }
    }
}
