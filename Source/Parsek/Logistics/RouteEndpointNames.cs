using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek.Logistics
{
    /// <summary>
    /// The two lookups behind the name a player reads for a route depot or stop
    /// (<see cref="RouteCreationFormatters.EndpointVesselName"/>): the live vessel's name and
    /// the one a recording of that vessel holds. Kept apart from the composition so this type
    /// names neither the formatter nor the name store (the architecture residue ratchet).
    ///
    /// <para>A dock window stores the endpoint's pid and place but no name. The pid stops naming
    /// a live vessel when the other half of a dock was the dominant one, because stock then
    /// gives the endpoint a fresh vessel at the undock; its own recording still carries the pid
    /// the window stored.</para>
    ///
    /// <para>Every match follows the launch identity rules: a root part flightID or a launch
    /// guid names one vessel, a pid is craft-baked and is refused when both guids are known and
    /// differ. A pid that recordings of different launches carry under different names answers
    /// nothing rather than a guess. Never the resolver's proximity step: that one is positional
    /// and rebinds the route.</para>
    ///
    /// Callers run on a press or on the window's once-a-second refresh, never per frame.
    /// </summary>
    internal static class RouteEndpointNames
    {
        private const string Tag = "Logistics";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Test seam: stands in for the live vessel lookup.</summary>
        internal static Func<RouteEndpoint, string> LiveNameForTesting;

        /// <summary>The live name of a vessel known by its pid alone, or null: a history row
        /// that has only a pid holds a stronger recorded name of its own (the held token's, or
        /// its stop's).</summary>
        internal static string LiveNameByPid(uint pid)
        {
            return LiveName(new RouteEndpoint { VesselPersistentId = pid });
        }

        /// <summary>The name a committed recording holds for the endpoint's vessel, or null.
        /// The recordings' names follow the player's renames.</summary>
        internal static string FromRecordings(RouteEndpoint endpoint)
        {
            if (endpoint.VesselPersistentId == 0u && endpoint.RootPartUId == 0u
                && string.IsNullOrEmpty(endpoint.LaunchGuid))
                return null;
            string source = "none";
            string name = OrNull(CurrentIndex()?.Find(endpoint, out source));
            if (name != null)
                ParsekLog.VerboseRateLimited(Tag,
                    "endpoint-recorded-name-" + RouteEndpointResolver.EndpointLogKey(endpoint) + "-" + source + "-" + name,
                    "Endpoint named by a recording: pid=" + endpoint.VesselPersistentId.ToString(IC)
                    + " root=" + endpoint.RootPartUId.ToString(IC) + " name='" + name + "' source=" + source);
            return name;
        }

        private static string OrNull(string text)
        {
            return string.IsNullOrEmpty(text) ? null : text;
        }

        /// <summary>The live vessel's name, matched by identity
        /// (<see cref="RouteEndpointResolver.FindByIdentity"/>), or null.</summary>
        internal static string LiveName(RouteEndpoint endpoint)
        {
            if (LiveNameForTesting != null)
                return OrNull(LiveNameForTesting(endpoint));
            if (endpoint.VesselPersistentId == 0u && endpoint.RootPartUId == 0u)
                return null;
            try
            {
                return OrNull(ReadLiveNameCore(endpoint));
            }
            catch (Exception ex)
            {
                // No live vessel list (headless, or a scene mid-teardown): the recorded name covers it.
                ParsekLog.VerboseRateLimited(Tag, "endpoint-live-name-threw-" + ex.GetType().Name,
                    "Endpoint live name lookup threw " + ex.GetType().Name + "; using the recorded name");
                return null;
            }
        }

        // Mono runs FlightGlobals' failing initializer when it compiles the method that reads it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadLiveNameCore(RouteEndpoint endpoint)
        {
            Vessel vessel = RouteEndpointResolver.FindByIdentity(endpoint);
            return vessel != null ? vessel.vesselName : null;
        }

        // The index is rebuilt when the effective recording list is a new instance (ComputeERS
        // hands back the same one until a state version moves) or a name decision changed (that
        // rewrites VesselName in place and moves no state version).
        private static IReadOnlyList<Recording> indexSource;
        private static int indexNamesVersion;
        private static RecordedNameIndex index;

        private static RecordedNameIndex CurrentIndex()
        {
            IReadOnlyList<Recording> ers = RouteOrchestrator.SafeComputeErs();
            if (ers == null)
                return null;
            if (index == null || !ReferenceEquals(ers, indexSource) || indexNamesVersion != DisplayNames.Version)
            {
                index = new RecordedNameIndex(ers);
                indexSource = ers;
                indexNamesVersion = DisplayNames.Version;
                ParsekLog.Verbose(Tag, "Endpoint name index built: " + index.Describe());
            }
            return index;
        }

        /// <summary>Test seam: drops the index and the live stand-in.</summary>
        internal static void ResetForTesting()
        {
            LiveNameForTesting = null;
            indexSource = null;
            index = null;
        }

        /// <summary>Vessel names by launch guid, root part flightID and pid over a recording list. Pure.</summary>
        internal sealed class RecordedNameIndex
        {
            private struct Entry
            {
                public string Guid;
                public string Name;
                public double StartUT;
            }

            private readonly Dictionary<string, Entry> byGuid =
                new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<uint, Entry> byRoot = new Dictionary<uint, Entry>();
            private readonly Dictionary<uint, List<Entry>> byPid = new Dictionary<uint, List<Entry>>();

            internal RecordedNameIndex(IReadOnlyList<Recording> recordings)
            {
                for (int i = 0; recordings != null && i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec == null)
                        continue;
                    double startUT = rec.StartUT;
                    AddDockedHalf(rec.RouteOriginProof?.StartDockedPair?.HalfA, startUT);
                    AddDockedHalf(rec.RouteOriginProof?.StartDockedPair?.HalfB, startUT);
                    if (string.IsNullOrEmpty(rec.VesselName))
                        continue;
                    var entry = new Entry
                    {
                        Guid = VesselLaunchIdentity.KnownGuidOrNull(rec.RecordedVesselGuid),
                        Name = Recording.ResolveLocalizedName(rec.VesselName),
                        StartUT = startUT,
                    };
                    if (entry.Guid != null)
                        KeepLatest(byGuid, entry.Guid, entry);
                    if (rec.VesselPersistentId == 0u)
                        continue;
                    if (!byPid.TryGetValue(rec.VesselPersistentId, out List<Entry> list))
                        byPid[rec.VesselPersistentId] = list = new List<Entry>();
                    list.Add(entry);
                }
            }

            private void AddDockedHalf(StartDockedSeamHalf half, double startUT)
            {
                if (half == null || half.RootPartUId == 0u || string.IsNullOrEmpty(half.VesselName))
                    return;
                KeepLatest(byRoot, half.RootPartUId,
                    new Entry { Name = Recording.ResolveLocalizedName(half.VesselName), StartUT = startUT });
            }

            private static void KeepLatest<TKey>(Dictionary<TKey, Entry> map, TKey key, Entry entry)
            {
                if (!map.TryGetValue(key, out Entry have) || entry.StartUT >= have.StartUT)
                    map[key] = entry;
            }

            /// <summary>The recorded name, or null. <paramref name="source"/> says which
            /// identity matched: <c>recording-guid</c>, <c>docked-root</c>, <c>recording-pid</c>
            /// or <c>none</c>.</summary>
            internal string Find(RouteEndpoint endpoint, out string source)
            {
                string guid = VesselLaunchIdentity.KnownGuidOrNull(endpoint.LaunchGuid);
                if (guid != null && byGuid.TryGetValue(guid, out Entry own))
                {
                    source = "recording-guid";
                    return own.Name;
                }
                if (endpoint.RootPartUId != 0u && byRoot.TryGetValue(endpoint.RootPartUId, out Entry half))
                {
                    source = "docked-root";
                    return half.Name;
                }
                string name = endpoint.VesselPersistentId != 0u ? FindByPid(endpoint.VesselPersistentId, guid) : null;
                source = name != null ? "recording-pid" : "none";
                return name;
            }

            private string FindByPid(uint pid, string guid)
            {
                if (!byPid.TryGetValue(pid, out List<Entry> list))
                    return null;
                string name = null;
                string launch = null;
                double latest = double.NegativeInfinity;
                bool severalNames = false, severalLaunches = false;
                for (int i = 0; i < list.Count; i++)
                {
                    Entry e = list[i];
                    if (VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(guid, e.Guid))
                        continue;
                    if (e.Guid != null)
                    {
                        if (launch != null && VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(launch, e.Guid))
                            severalLaunches = true;
                        launch = launch ?? e.Guid;
                    }
                    if (name != null && !string.Equals(name, e.Name, StringComparison.Ordinal))
                        severalNames = true;
                    if (name == null || e.StartUT >= latest)
                    {
                        name = e.Name;
                        latest = e.StartUT;
                    }
                }
                return severalNames && severalLaunches ? null : name;
            }

            internal string Describe()
            {
                return string.Format(CultureInfo.InvariantCulture, "guids={0} roots={1} pids={2}",
                    byGuid.Count, byRoot.Count, byPid.Count);
            }
        }
    }
}
