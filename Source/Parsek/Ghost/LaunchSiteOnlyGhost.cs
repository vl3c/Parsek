using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Owner ruling 2026-10-25 (todo PAD-VESSEL-GHOST-HOLDS-THE-PAD): a vessel whose whole
    /// recorded flight stays inside a launch-site circle and ends parked there (retired by the
    /// 2026-09-23 end-of-flight rule) never shows a ghost. Typical case: a rocket on the pad
    /// that a kerbal steps out of and never launches; its ghost would otherwise sit on the pad
    /// for as long as the player waited there. The kerbal's own EVA recording is untouched.
    ///
    /// <para>Visual-only, the same contract as <see cref="Recording.PlaybackEnabled"/> = false
    /// (bug #433): the hidden recording still completes at past-end, so the retirement, crew and
    /// ledger paths run exactly as for a visible one. The rule is DERIVED from the committed
    /// trees, never stored, so a later commit that takes the same vessel off the pad (a visit
    /// that launches it) shows every one of its recordings again, and the player's own
    /// visibility toggle is never written.</para>
    /// </summary>
    internal static class LaunchSiteOnlyGhost
    {
        internal const string Tag = "LaunchSiteGhost";

        /// <summary>Retirement decision source; tests replace it.</summary>
        internal static Func<Recording, VesselSpawner.KscRetirementDecision> RetirementForTesting;

        /// <summary>Body radius by body name, null when the body is unknown; tests replace it.</summary>
        internal static Func<string, double?> BodyRadiusForTesting;

        /// <summary>Highest climb above the vessel's lowest recorded point that still counts as
        /// never having left the ground; a hop that lands back on the pad keeps its ghost.</summary>
        internal const double GroundBandMeters = 15.0;

        private static int cachedStateVersion = int.MinValue;
        private static int cachedTreeCount = -1;
        private static int cachedHomeVersion;
        private static int cachedSiteListVersion;
        private static HashSet<string> hiddenRecordingIds = new HashSet<string>(StringComparer.Ordinal);
        private static string lastHiddenSignature = string.Empty;

        /// <summary>
        /// Installs <see cref="IsHidden"/> as <see cref="Recording.GhostHiddenRule"/> on first
        /// touch of this type. The committed store's type initialiser also calls
        /// <see cref="EnsureGhostHiddenRuleInstalled"/>, because the rule reads only the
        /// committed trees and a ghost host can read <see cref="Recording.GhostVisible"/>
        /// before anything mentions this type.
        /// </summary>
        static LaunchSiteOnlyGhost()
        {
            EnsureGhostHiddenRuleInstalled();
        }

        /// <summary>Idempotent installer for <see cref="Recording.GhostHiddenRule"/>.
        /// Returns true so a static field initialiser can call it.</summary>
        internal static bool EnsureGhostHiddenRuleInstalled()
        {
            Recording.GhostHiddenRule = IsHidden;
            return true;
        }

        internal static void ResetForTesting()
        {
            RetirementForTesting = null;
            BodyRadiusForTesting = null;
            InvalidateCache();
            lastHiddenSignature = string.Empty;
        }

        internal static void InvalidateCache()
        {
            cachedStateVersion = int.MinValue;
            cachedTreeCount = -1;
            hiddenRecordingIds = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>True when this committed recording's ghost is hidden by the rule.</summary>
        internal static bool IsHidden(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || string.IsNullOrEmpty(rec.TreeId))
                return false;
            EnsureCache();
            return hiddenRecordingIds.Contains(rec.RecordingId);
        }

        private static void EnsureCache()
        {
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            int treeCount = trees?.Count ?? 0;
            int homeVersion = LiveHomeSpaceCenter.Current.Version;
            int siteListVersion = LaunchSiteRegistry.ListVersion;
            if (cachedStateVersion == RecordingStore.StateVersion && cachedTreeCount == treeCount
                && cachedHomeVersion == homeVersion && cachedSiteListVersion == siteListVersion)
                return;
            cachedHomeVersion = homeVersion;
            cachedSiteListVersion = siteListVersion;
            cachedStateVersion = RecordingStore.StateVersion;
            cachedTreeCount = treeCount;
            hiddenRecordingIds = ComputeHiddenRecordingIds(
                trees,
                RetirementForTesting ?? VesselSpawner.EvaluateKscEndOfFlightRetirement,
                BodyRadiusForTesting ?? ResolveBodyRadius,
                SafeAltSiteCircles(),
                logChanges: true);
        }

        private static IList<LaunchSiteCircle> SafeAltSiteCircles()
        {
            try
            {
                return LaunchSiteExclusionZones.GetAltSiteCircles();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static double? ResolveBodyRadius(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return null;
            try
            {
                if (!LiveVesselSnapshot.TryResolveBodyByName(bodyName, out CelestialBody body)
                    || object.ReferenceEquals(body, null))
                    return null;
                return body.Radius;
            }
            catch (Exception ex)
            {
                if (!IsHeadlessAccessFailure(ex))
                    throw;
                return null;
            }
        }

        private static bool IsHeadlessAccessFailure(Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
            {
                if (current is System.Security.SecurityException
                    || current is MethodAccessException
                    || current is MissingMethodException)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Every recording id the rule hides across <paramref name="trees"/>. A vessel is one
        /// tree's non-EVA recordings sharing a vessel pid. Logs one Info line per hidden vessel
        /// and a summary, only when the hidden set changed since the last call.
        /// </summary>
        internal static HashSet<string> ComputeHiddenRecordingIds(
            IList<RecordingTree> trees,
            Func<Recording, VesselSpawner.KscRetirementDecision> retirement,
            Func<string, double?> bodyRadius,
            IList<LaunchSiteCircle> altCircles,
            bool logChanges)
        {
            var hidden = new HashSet<string>(StringComparer.Ordinal);
            var lines = new List<string>();
            int vesselsChecked = 0;
            int vesselsHidden = 0;
            if (trees != null)
            {
                for (int t = 0; t < trees.Count; t++)
                {
                    RecordingTree tree = trees[t];
                    if (tree?.Recordings == null)
                        continue;
                    var groups = new Dictionary<uint, List<Recording>>();
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        if (rec == null || rec.VesselPersistentId == 0
                            || !string.IsNullOrEmpty(rec.EvaCrewName)
                            || string.IsNullOrEmpty(rec.RecordingId))
                            continue;
                        if (!groups.TryGetValue(rec.VesselPersistentId, out List<Recording> list))
                        {
                            list = new List<Recording>();
                            groups[rec.VesselPersistentId] = list;
                        }
                        list.Add(rec);
                    }
                    foreach (KeyValuePair<uint, List<Recording>> g in groups)
                    {
                        vesselsChecked++;
                        if (!IsLaunchSiteOnlyVessel(g.Value, retirement, bodyRadius, altCircles,
                                out string site))
                            continue;
                        vesselsHidden++;
                        var ids = new List<string>();
                        for (int i = 0; i < g.Value.Count; i++)
                        {
                            hidden.Add(g.Value[i].RecordingId);
                            ids.Add(g.Value[i].RecordingId);
                        }
                        ids.Sort(StringComparer.Ordinal);
                        lines.Add(string.Format(CultureInfo.InvariantCulture,
                            "Ghost hidden: vessel '{0}' pid={1} never left the launch site ({2}) " +
                            "tree='{3}' recordings={4} ids=[{5}]",
                            g.Value[0].VesselName, g.Key, site, tree.TreeName, ids.Count,
                            string.Join(",", ids.ToArray())));
                    }
                }
            }

            if (logChanges)
            {
                lines.Sort(StringComparer.Ordinal);
                string signature = string.Join("\n", lines.ToArray());
                if (!string.Equals(signature, lastHiddenSignature, StringComparison.Ordinal))
                {
                    lastHiddenSignature = signature;
                    for (int i = 0; i < lines.Count; i++)
                        ParsekLog.Info(Tag, lines[i]);
                    ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                        "Launch-site ghost rule: vesselsChecked={0} vesselsHidden={1} recordingsHidden={2}",
                        vesselsChecked, vesselsHidden, hidden.Count));
                }
            }
            return hidden;
        }

        /// <summary>
        /// Pure: one vessel's recordings never left a launch-site circle and the flight ended
        /// parked there. Every recording: no orbit segment, only Absolute track sections, at
        /// least one point, and every point inside a launch-site circle of its own body and
        /// within <see cref="GroundBandMeters"/> of the vessel's lowest point. At
        /// least one recording carries a terminal state, and every recording that carries one
        /// is retired at a launch site (so a vessel that docked, was boarded, was destroyed or
        /// recovered keeps its ghost).
        /// </summary>
        internal static bool IsLaunchSiteOnlyVessel(
            IList<Recording> vesselRecordings,
            Func<Recording, VesselSpawner.KscRetirementDecision> retirement,
            Func<string, double?> bodyRadius,
            IList<LaunchSiteCircle> altCircles,
            out string site)
        {
            site = null;
            if (vesselRecordings == null || vesselRecordings.Count == 0
                || retirement == null || bodyRadius == null)
                return false;

            bool anyTerminal = false;
            double minAlt = double.MaxValue;
            double maxAlt = double.MinValue;
            for (int r = 0; r < vesselRecordings.Count; r++)
            {
                Recording rec = vesselRecordings[r];
                if (rec == null || rec.Points == null || rec.Points.Count == 0)
                    return false;
                if (rec.OrbitSegments != null && rec.OrbitSegments.Count > 0)
                    return false;
                if (rec.TrackSections != null)
                {
                    for (int s = 0; s < rec.TrackSections.Count; s++)
                    {
                        if (rec.TrackSections[s].referenceFrame != ReferenceFrame.Absolute)
                            return false;
                    }
                }
                string startBody = rec.Points[0].bodyName;
                IList<LaunchSiteCircle> circles = LaunchSiteExclusionZones.WithOwnRunwayStart(
                    altCircles, rec, HomeWorld.IsHomeBodyName(startBody), startBody,
                    bodyRadius(startBody) ?? double.NaN);
                // What the walk asks of a body, asked once per run of points on it: resolving a
                // body by name reads every body's name from Unity.
                string readBody = null;
                bool onHomeWorld = false;
                bool hasSite = false;
                double? radius = null;
                for (int p = 0; p < rec.Points.Count; p++)
                {
                    TrajectoryPoint pt = rec.Points[p];
                    if (pt.altitude < minAlt)
                        minAlt = pt.altitude;
                    if (pt.altitude > maxAlt)
                        maxAlt = pt.altitude;
                    if (maxAlt - minAlt > GroundBandMeters)
                        return false;
                    if (p == 0 || !string.Equals(pt.bodyName, readBody, StringComparison.Ordinal))
                    {
                        readBody = pt.bodyName;
                        onHomeWorld = HomeWorld.IsHomeBodyName(readBody);
                        hasSite = LaunchSiteExclusionZones.HasSiteOnBody(circles, readBody, onHomeWorld);
                        radius = hasSite ? bodyRadius(readBody) : null;
                    }
                    if (!hasSite || !radius.HasValue)
                        return false;
                    LaunchSiteZoneHit hit = LaunchSiteExclusionZones.ClassifyOnBody(
                        pt.bodyName, onHomeWorld, pt.latitude, pt.longitude, radius.Value,
                        SpawnCollisionDetector.DefaultKscExclusionRadiusMeters, circles);
                    if (!hit.IsHit)
                        return false;
                    if (site == null)
                        site = LaunchSiteExclusionZones.DescribeSite(hit.SiteName) + " "
                            + SpawnCollisionDetector.DescribeKscExclusionZone(hit.Kind);
                }
                if (rec.TerminalStateValue.HasValue)
                {
                    anyTerminal = true;
                    if (!retirement(rec).Retire)
                        return false;
                }
            }
            if (!anyTerminal)
                site = null;
            return anyTerminal;
        }
    }
}
