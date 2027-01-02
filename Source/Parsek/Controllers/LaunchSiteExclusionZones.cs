using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>One 50 m end-of-flight circle around a launch-site spawn point.</summary>
    internal struct LaunchSiteCircle
    {
        /// <summary>Internal site name ("Desert_Launch_Site"); "KSC" for the KSC pair.</summary>
        public string SiteName;
        /// <summary>The body the site stands on; null for the home world.</summary>
        public string BodyName;
        public KscExclusionZone Kind;
        public double Latitude;
        public double Longitude;
        /// <summary>"runtime" (read from PSystemSetup) or "fallback" (static table).</summary>
        public string Source;
    }

    /// <summary>Which launch-site circle a position fell in (Kind None = no circle).</summary>
    internal struct LaunchSiteZoneHit
    {
        public KscExclusionZone Kind;
        public string SiteName;
        public bool IsKsc;

        public bool IsHit => Kind != KscExclusionZone.None;

        internal static readonly LaunchSiteZoneHit None = new LaunchSiteZoneHit
        {
            Kind = KscExclusionZone.None,
            SiteName = null,
            IsKsc = false,
        };
    }

    /// <summary>
    /// The launch sites other than the KSC pair, for the end-of-flight retirement (owner ruling
    /// 2026-09-27: a flight that ends parked on ANY launch site is retired like the KSC
    /// pad / runway ending; extended to mod sites on every body, 2026-12-16 list, go 2026-12-22).
    /// The KSC pair follows <see cref="LiveHomeSpaceCenter.Current"/>; this class adds the Making
    /// History sites (Desert pad + airfield, Woomerang pad, Island airfield) and every site a mod
    /// registered with the game.
    ///
    /// <para>Positions come from the game's two site lists at runtime (see
    /// <see cref="LaunchSiteRegistry"/>): <c>PSystemSetup.LaunchSites</c> and the launch
    /// facilities in <c>PSystemSetup.SpaceCenterFacilities</c>, where Kerbal Konstructs puts its
    /// sites. One circle per spawn point, a facility's read from the transforms on its planet
    /// (<see cref="LiveHomeSpaceCenter.TryReadSpawnPoint"/>), a site's from its <c>latitude</c> /
    /// <c>longitude</c> when <c>latlonaltSet</c>, else (both) the spawn transform through
    /// <c>Body.GetLatLonAlt</c>; a site
    /// whose editor facility is the SPH is a runway, otherwise a pad (decompiled KSP 1.12.5). Any
    /// Making History site the runtime read cannot resolve uses the static fallback table
    /// below.</para>
    /// </summary>
    internal static class LaunchSiteExclusionZones
    {
        internal const string Tag = "LaunchSiteZones";
        internal const string KscSiteName = "KSC";

        /// <summary>
        /// Static fallback spawn points (home world only). Desert Launch Site is the measured
        /// PRELAUNCH position of a vessel rolled out there (MC-4 produced save, 2026-09-25);
        /// the other three are the published stock coordinates of the sites and are used only
        /// when the runtime read is unavailable.
        /// </summary>
        internal static readonly LaunchSiteCircle[] FallbackAltSiteCircles =
        {
            new LaunchSiteCircle { SiteName = "Desert_Launch_Site", Kind = KscExclusionZone.Pad,
                Latitude = -6.5604, Longitude = -143.9500, Source = "fallback" },
            new LaunchSiteCircle { SiteName = "Desert_Airfield", Kind = KscExclusionZone.Runway,
                Latitude = -6.5998, Longitude = -144.0406, Source = "fallback" },
            new LaunchSiteCircle { SiteName = "Woomerang_Launch_Site", Kind = KscExclusionZone.Pad,
                Latitude = 45.2897, Longitude = 136.1103, Source = "fallback" },
            new LaunchSiteCircle { SiteName = "Island_Airfield", Kind = KscExclusionZone.Runway,
                Latitude = -1.5178, Longitude = -71.9103, Source = "fallback" },
        };

        /// <summary>
        /// Where stock starts a plane while the KSC Runway stands at its first or second level.
        /// Not part of the KSC pair: on a higher level these are places in the middle of the
        /// runway, where a plane that taxied there is an ordinary parked ship, so each one counts
        /// only for a flight that began on it (<see cref="WithOwnRunwayStart"/>).
        /// </summary>
        private static readonly LaunchSiteCircle[] LowerLevelRunwayStarts =
        {
            new LaunchSiteCircle { SiteName = KscSiteName, Kind = KscExclusionZone.Runway,
                Latitude = HomeSpaceCenter.FirstLevelRunwayStartLatitude,
                Longitude = HomeSpaceCenter.FirstLevelRunwayStartLongitude, Source = "stock" },
            new LaunchSiteCircle { SiteName = KscSiteName, Kind = KscExclusionZone.Runway,
                Latitude = HomeSpaceCenter.SecondLevelRunwayStartLatitude,
                Longitude = HomeSpaceCenter.SecondLevelRunwayStartLongitude, Source = "stock" },
        };

        /// <summary>Test seam: replaces the runtime read + fallback merge.</summary>
        internal static Func<IList<LaunchSiteCircle>> AltSiteCirclesOverrideForTesting;

        /// <summary>Test seam: replaces the runtime read of the stock launch sites.</summary>
        internal static Func<List<LaunchSiteCircle>> RuntimeAltSiteReaderForTesting;

        /// <summary>Test seam: replaces the Making History install check.</summary>
        internal static Func<bool> MakingHistoryInstalledOverrideForTesting;

        private static readonly LaunchSiteCircle[] NoFallbackCircles = new LaunchSiteCircle[0];

        /// <summary>
        /// Whether the Making History expansion is installed (stock
        /// <c>Expansions.ExpansionsLoader.IsExpansionInstalled("MakingHistory")</c>, the check
        /// <c>PSystemSetup</c> itself uses before it sets up the expansion sites). Without it
        /// the four non-KSC sites do not exist, so their fallback circles must not retire a
        /// flight that merely ends where they would be. A failed read counts as not installed.
        /// </summary>
        internal static bool IsMakingHistoryInstalled()
        {
            var provider = MakingHistoryInstalledOverrideForTesting;
            if (provider != null)
                return provider();
            try
            {
                return ReadMakingHistoryInstalledCore();
            }
            catch (Exception)
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadMakingHistoryInstalledCore()
        {
            return Expansions.ExpansionsLoader.IsExpansionInstalled("MakingHistory");
        }

        /// <summary>
        /// The static fallback circles that apply: the table when Making History is installed,
        /// none otherwise (the KSC pad / runway are separate and always apply). Pure.
        /// </summary>
        internal static IList<LaunchSiteCircle> ResolveFallbackCircles(bool makingHistoryInstalled)
        {
            return makingHistoryInstalled ? (IList<LaunchSiteCircle>)FallbackAltSiteCircles : NoFallbackCircles;
        }

        private static IList<LaunchSiteCircle> cachedRuntimeCircles;

        /// <summary><see cref="HomeSpaceCenter.Version"/> the cached circles were read at.</summary>
        private static int cachedRuntimeCirclesHomeVersion;

        /// <summary><see cref="LaunchSiteRegistry.ListVersion"/> the cached circles were read at.</summary>
        private static int cachedRuntimeCirclesListVersion;

        /// <summary>
        /// Pure merge: every runtime circle, plus each fallback entry whose site the runtime
        /// read produced no circle for.
        /// </summary>
        internal static List<LaunchSiteCircle> MergeWithFallback(
            IList<LaunchSiteCircle> runtime, IList<LaunchSiteCircle> fallback)
        {
            var merged = new List<LaunchSiteCircle>();
            var covered = new HashSet<string>(StringComparer.Ordinal);
            if (runtime != null)
            {
                for (int i = 0; i < runtime.Count; i++)
                {
                    merged.Add(runtime[i]);
                    if (!string.IsNullOrEmpty(runtime[i].SiteName))
                        covered.Add(runtime[i].SiteName);
                }
            }
            if (fallback != null)
            {
                for (int i = 0; i < fallback.Count; i++)
                {
                    if (!covered.Contains(fallback[i].SiteName))
                        merged.Add(fallback[i]);
                }
            }
            return merged;
        }

        /// <summary>Whether a circle stands on the given body.</summary>
        internal static bool IsOnBody(in LaunchSiteCircle circle, string bodyName, bool bodyIsHomeWorld)
        {
            return circle.BodyName == null
                ? bodyIsHomeWorld
                : string.Equals(circle.BodyName, bodyName, StringComparison.Ordinal);
        }

        /// <summary>Whether any circle stands on the given body; the KSC pair is on the home world.</summary>
        internal static bool HasSiteOnBody(
            IList<LaunchSiteCircle> altCircles, string bodyName, bool bodyIsHomeWorld)
        {
            if (bodyIsHomeWorld)
                return true;
            for (int i = 0; altCircles != null && i < altCircles.Count; i++)
            {
                if (IsOnBody(altCircles[i], bodyName, false))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// <paramref name="circles"/> plus the lower-level runway start spot
        /// <paramref name="rec"/>'s flight began on, when <paramref name="rec"/> itself began on one
        /// too; the same list otherwise. Where the flight began decides, not the level that
        /// stands now: the runway may have been upgraded since, and the answer for a committed flight
        /// must not change with it. Only while the KSC stands at its stock position: on a moved one
        /// these spots are open ground.
        /// </summary>
        internal static IList<LaunchSiteCircle> WithOwnRunwayStart(
            IList<LaunchSiteCircle> circles, Recording rec, bool bodyIsHomeWorld, string bodyName, double bodyRadius)
        {
            if (!bodyIsHomeWorld || LiveHomeSpaceCenter.Current.Version != 0)
                return circles;
            if (LowerLevelRunwayStartOf(rec, bodyName, bodyRadius) < 0)
                return circles;
            // The last recording of a flight can begin in mid-flight (an EVA, an undock): a plane that
            // taxied to one of these spots and let a kerbal out there began somewhere else.
            int own = LowerLevelRunwayStartOf(FlightStartRecording(rec), bodyName, bodyRadius);
            if (own < 0)
                return circles;
            var extended = new List<LaunchSiteCircle>((circles?.Count ?? 0) + 1) { LowerLevelRunwayStarts[own] };
            if (circles != null)
                extended.AddRange(circles);
            return extended;
        }

        /// <summary>
        /// <paramref name="circles"/> plus the start spots of the KSC Runway's lower levels, whatever level stands now:
        /// for a question about what may stand in sight at the start of the runway, not about where a flight ended.
        /// They lie within 150 m of the full runway's own spot, and a plane that starts there rolls over them. Only while the KSC stands
        /// at its stock position, as in <see cref="WithOwnRunwayStart"/>.
        /// </summary>
        internal static IList<LaunchSiteCircle> WithEveryRunwayStart(IList<LaunchSiteCircle> circles)
        {
            if (LiveHomeSpaceCenter.Current.Version != 0)
                return circles;
            var extended = new List<LaunchSiteCircle>(LowerLevelRunwayStarts);
            if (circles != null)
                extended.AddRange(circles);
            return extended;
        }

        /// <summary>
        /// The circles a launch from the site stock calls <paramref name="siteName"/> starts in. On the KSC
        /// Runway that is the one start of the level it stands at, <paramref name="runwayLevel"/>
        /// (<see cref="RunwayLevel"/>): the starts of its other levels are ordinary parking there. Empty for a name
        /// that is no launch site, a building's for one. <paramref name="altCircles"/>: <see cref="GetAltSiteCircles"/>.
        /// </summary>
        internal static List<LaunchSiteCircle> CirclesOfSite(
            string siteName, IList<LaunchSiteCircle> altCircles, float runwayLevel = 1f)
        {
            var own = new List<LaunchSiteCircle>();
            if (string.IsNullOrEmpty(siteName))
                return own;
            bool pad = string.Equals(siteName, "LaunchPad", StringComparison.Ordinal);
            bool runway = string.Equals(siteName, "Runway", StringComparison.Ordinal);
            HomeSpaceCenter home = LiveHomeSpaceCenter.Current;
            // The measured lower-level starts are the stock KSC's; on a moved one they are open ground.
            if (runway && home.Version == 0 && runwayLevel < 0.75f)
                own.Add(LowerLevelRunwayStarts[runwayLevel < 0.25f ? 0 : 1]);
            else if (pad || runway)
                own.Add(new LaunchSiteCircle
                {
                    SiteName = KscSiteName, Kind = pad ? KscExclusionZone.Pad : KscExclusionZone.Runway,
                    Latitude = pad ? home.PadLatitude : home.RunwayStartLatitude,
                    Longitude = pad ? home.PadLongitude : home.RunwayStartLongitude,
                });
            foreach (LaunchSiteCircle c in altCircles ?? NoFallbackCircles)
                if (string.Equals(c.SiteName, siteName, StringComparison.Ordinal))
                    own.Add(c);
            return own;
        }

        /// <summary>
        /// The level the KSC Runway stands at, 0 (first) to 1 (fully built), as stock keeps it:
        /// <c>ScenarioUpgradeableFacilities.GetFacilityLevel</c> reads a static list that outlives the scenario
        /// module between two scenes, and answers 1 where a game has no levels (decompiled KSP 1.12.5).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float RunwayLevel() => ScenarioUpgradeableFacilities.GetFacilityLevel(SpaceCenterFacility.Runway);

        /// <summary>
        /// The recording <paramref name="rec"/>'s flight began with, its committed tree's root.
        /// Without a tree it is <paramref name="rec"/> itself, or null when that one continues
        /// another recording.
        /// </summary>
        private static Recording FlightStartRecording(Recording rec)
        {
            RecordingTree tree = RecordingStore.FindCommittedTreeOf(rec);
            if (tree == null)
                return string.IsNullOrEmpty(rec.ParentBranchPointId) && rec.ChainIndex <= 0 ? rec : null;
            return tree.Recordings != null && !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording root) ? root : null;
        }

        /// <summary>
        /// Index of the lower-level runway start spot <paramref name="rec"/> began on, or -1. The
        /// nearest one: the two circles overlap (the spots are 32 m apart).
        /// </summary>
        private static int LowerLevelRunwayStartOf(Recording rec, string bodyName, double bodyRadius)
        {
            // The first flat point of a parent-anchored recording is an offset in metres.
            if (rec == null || rec.Points == null || rec.Points.Count == 0
                || FlatPointFrameDispatch.Classify(rec.TrackSections, rec.Points[0], out TrajectoryPoint start)
                    == FlatPointFrame.RelativeNoShadow
                || !string.Equals(start.bodyName, bodyName, StringComparison.Ordinal))
                return -1;
            int nearest = -1;
            double nearestDistance = SpawnCollisionDetector.DefaultKscExclusionRadiusMeters;
            for (int i = 0; i < LowerLevelRunwayStarts.Length; i++)
            {
                double distance = LaunchAreaGeometry.SurfaceDistanceMeters(
                    start.latitude, start.longitude,
                    LowerLevelRunwayStarts[i].Latitude, LowerLevelRunwayStarts[i].Longitude, bodyRadius);
                if (distance < nearestDistance)
                {
                    nearest = i;
                    nearestDistance = distance;
                }
            }
            return nearest;
        }

        /// <summary>
        /// Classification of a position on one body: on the home world the KSC pad / runway
        /// circles first (<see cref="SpawnCollisionDetector.ClassifyKscExclusionZone"/>), then the
        /// other circles standing on that body in list order.
        /// </summary>
        internal static LaunchSiteZoneHit ClassifyOnBody(
            string bodyName,
            bool bodyIsHomeWorld,
            double latitude,
            double longitude,
            double bodyRadius,
            double exclusionRadiusMeters,
            IList<LaunchSiteCircle> altCircles)
        {
            KscExclusionZone ksc = bodyIsHomeWorld
                ? SpawnCollisionDetector.ClassifyKscExclusionZone(
                    latitude, longitude, bodyRadius, exclusionRadiusMeters)
                : KscExclusionZone.None;
            if (ksc != KscExclusionZone.None)
                return new LaunchSiteZoneHit { Kind = ksc, SiteName = KscSiteName, IsKsc = true };
            if (altCircles == null)
                return LaunchSiteZoneHit.None;
            for (int i = 0; i < altCircles.Count; i++)
            {
                LaunchSiteCircle c = altCircles[i];
                if (c.Kind == KscExclusionZone.None || !IsOnBody(c, bodyName, bodyIsHomeWorld))
                    continue;
                LaunchArea area = LaunchArea.Circle(c.Latitude, c.Longitude, exclusionRadiusMeters);
                if (LaunchAreaGeometry.Contains(area, latitude, longitude, bodyRadius))
                    return new LaunchSiteZoneHit
                    {
                        Kind = c.Kind,
                        SiteName = c.SiteName,
                        IsKsc = string.Equals(c.SiteName, KscSiteName, StringComparison.Ordinal),
                    };
            }
            return LaunchSiteZoneHit.None;
        }

        /// <summary>Human-readable site name ("Desert Launch Site"), or "KSC".</summary>
        internal static string DescribeSite(string siteName)
        {
            if (string.IsNullOrEmpty(siteName))
                return "?";
            return siteName.Replace('_', ' ');
        }

        /// <summary>
        /// Whether a runtime read may be kept for the process: it must have produced at least
        /// one circle, and no fallback row may have been merged in. A site whose transform is
        /// not built yet when the first read runs is missing from it; keeping that read would
        /// hold the fallback coordinates for that site until the game restarts. Pure.
        /// </summary>
        internal static bool ShouldCacheRuntimeRead(int runtimeCount, int fallbackMerged)
        {
            return runtimeCount > 0 && fallbackMerged == 0;
        }

        /// <summary>
        /// The non-KSC circles: runtime positions merged over the fallback table (the table
        /// only when Making History is installed). Headless or before PSystemSetup exists this
        /// is the fallback table, or nothing without the expansion. A complete runtime read is
        /// cached (site spawn points are body-fixed) until the home space center's version or the
        /// game's site list changes (a mod registered a site) or the game returns to the main menu
        /// (<see cref="InvalidateCachedCircles"/>); a partial one (some site filled from the
        /// fallback table) is used but not cached, so a later read can pick up the game's own
        /// position for that site.
        /// </summary>
        internal static IList<LaunchSiteCircle> GetAltSiteCircles()
        {
            if (AltSiteCirclesOverrideForTesting != null)
                return AltSiteCirclesOverrideForTesting();
            int homeVersion = LiveHomeSpaceCenter.Current.Version;
            int listVersion = LaunchSiteRegistry.ListVersion;
            if (cachedRuntimeCircles != null)
            {
                bool sameHome = cachedRuntimeCirclesHomeVersion == homeVersion;
                if (sameHome && cachedRuntimeCirclesListVersion == listVersion)
                    return cachedRuntimeCircles;
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "launch-site circle cache dropped reason={0} old={1} new={2}",
                    sameHome ? "site-list" : "home-version",
                    sameHome ? cachedRuntimeCirclesListVersion : cachedRuntimeCirclesHomeVersion,
                    sameHome ? listVersion : homeVersion));
                ClearCachedCircles();
            }

            List<LaunchSiteCircle> runtime = null;
            try
            {
                var reader = RuntimeAltSiteReaderForTesting;
                runtime = reader != null ? reader() : ReadRuntimeAltSiteCirclesCore();
            }
            catch (Exception)
            {
                runtime = null;
            }
            bool makingHistory = IsMakingHistoryInstalled();
            List<LaunchSiteCircle> merged = MergeWithFallback(
                runtime, ResolveFallbackCircles(makingHistory));
            if (!makingHistory)
            {
                ParsekLog.VerboseRateLimited(Tag, "no-making-history",
                    "Making History not installed: no fallback launch-site circles (KSC pad / runway only"
                    + (runtime != null && runtime.Count > 0 ? ", plus the runtime sites)" : ")"));
            }
            if (runtime != null && runtime.Count > 0)
            {
                int fallbackCount = 0;
                string missing = string.Empty;
                for (int i = 0; i < merged.Count; i++)
                {
                    if (merged[i].Source != "fallback")
                        continue;
                    fallbackCount++;
                    missing = missing.Length == 0 ? merged[i].SiteName : missing + "," + merged[i].SiteName;
                }
                if (ShouldCacheRuntimeRead(runtime.Count, fallbackCount))
                {
                    cachedRuntimeCircles = merged;
                    cachedRuntimeCirclesHomeVersion = homeVersion;
                    cachedRuntimeCirclesListVersion = listVersion;
                    ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                        "Launch-site retirement circles resolved: runtime={0} fallback={1} offHome={2}",
                        runtime.Count, fallbackCount, CountOffHome(runtime)));
                }
                else
                {
                    ParsekLog.InfoRateLimited(Tag, "partial-read|" + missing,
                        string.Format(CultureInfo.InvariantCulture,
                            "Launch-site retirement circles partial read: runtime={0} fallback={1} missing={2}; not cached, the next read retries",
                            runtime.Count, fallbackCount, missing));
                }
            }
            return merged;
        }

        /// <summary>
        /// Drops the cached runtime read, so the next <see cref="GetAltSiteCircles"/> reads the
        /// sites again. Silent when nothing is cached.
        /// </summary>
        internal static void InvalidateCachedCircles(string reason)
        {
            if (cachedRuntimeCircles == null)
                return;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "launch-site circle cache dropped reason={0} had={1}",
                reason, cachedRuntimeCircles.Count));
            ClearCachedCircles();
        }

        private static void ClearCachedCircles()
        {
            cachedRuntimeCircles = null;
            cachedRuntimeCirclesHomeVersion = 0;
            cachedRuntimeCirclesListVersion = 0;
        }

        private static int CountOffHome(IList<LaunchSiteCircle> circles)
        {
            int n = 0;
            for (int i = 0; i < circles.Count; i++)
            {
                if (circles[i].BodyName != null)
                    n++;
            }
            return n;
        }

        /// <summary>
        /// Whether a site of the game's lists gets its own circle here. The KSC's own pad and
        /// runway are the KSC pair (<see cref="HomeSpaceCenter"/>); their entries in the
        /// facility list are always left to it, and their entries in the site list too once a mod
        /// moved the KSC, because stock never refreshes the position it stored there. Pure.
        /// </summary>
        internal static bool TakesOwnCircle(string siteName, bool onHomeWorld, bool fromFacilityList, bool kscMoved)
        {
            bool kscPair = onHomeWorld
                && (string.Equals(siteName, "LaunchPad", StringComparison.Ordinal)
                    || string.Equals(siteName, "Runway", StringComparison.Ordinal));
            return !kscPair || (!fromFacilityList && !kscMoved);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<LaunchSiteCircle> ReadRuntimeAltSiteCirclesCore()
        {
            PSystemSetup setup = PSystemSetup.Instance;
            if (setup == null || setup.LaunchSites == null)
                return null;
            bool kscMoved = LiveHomeSpaceCenter.Current.Version != 0;
            var result = new List<LaunchSiteCircle>();
            List<LaunchSite> sites = setup.LaunchSites;
            for (int i = 0; i < sites.Count; i++)
            {
                LaunchSite site = sites[i];
                if (site == null || string.IsNullOrEmpty(site.name) || site.spawnPoints == null)
                    continue;
                CelestialBody body = site.Body;
                if (body == null || !TakesOwnCircle(site.name, body.isHomeWorld, false, kscMoved))
                    continue;
                for (int s = 0; s < site.spawnPoints.Length; s++)
                {
                    LaunchSite.SpawnPoint sp = site.spawnPoints[s];
                    if (sp != null)
                        AddCircle(result, site.name, body, site.editorFacility,
                            sp.latlonaltSet, sp.latitude, sp.longitude, sp.GetSpawnPointTransform);
                }
            }
            PSystemSetup.SpaceCenterFacility[] facilities = setup.SpaceCenterFacilities;
            for (int i = 0; facilities != null && i < facilities.Length; i++)
            {
                PSystemSetup.SpaceCenterFacility f = facilities[i];
                if (f == null || string.IsNullOrEmpty(f.name) || !f.IsLaunchFacility())
                    continue;
                CelestialBody body = f.hostBody;
                if (body == null || !TakesOwnCircle(f.name, body.isHomeWorld, true, kscMoved))
                    continue;
                for (int s = 0; s < f.spawnPoints.Length; s++)
                {
                    PSystemSetup.SpaceCenterFacility.SpawnPoint sp = f.spawnPoints[s];
                    if (sp == null)
                        continue;
                    // The stored position is only the fallback: on another planet it is tens to
                    // hundreds of metres off (LiveHomeSpaceCenter.TryReadSpawnPoint).
                    bool local = LiveHomeSpaceCenter.TryReadSpawnPoint(f, sp, out double lat, out double lon);
                    AddCircle(result, f.name, body, f.editorFacility,
                        local || sp.latlonaltSet, local ? lat : sp.latitude, local ? lon : sp.longitude,
                        sp.GetSpawnPointTransform);
                }
            }
            return result;
        }

        private static void AddCircle(
            List<LaunchSiteCircle> result, string siteName, CelestialBody body, EditorFacility facility,
            bool latLonSet, double lat, double lon, Func<UnityEngine.Transform> spawnTransform)
        {
            if (!latLonSet)
            {
                // GetSpawnPointTransform dereferences the site transform, which a site not yet
                // built into the scene lacks; that site falls back.
                try
                {
                    UnityEngine.Transform t = spawnTransform();
                    if (t == null)
                        return;
                    body.GetLatLonAlt(t.position, out lat, out lon, out _);
                }
                catch (Exception)
                {
                    return;
                }
            }
            if (double.IsNaN(lat) || double.IsNaN(lon))
                return;
            result.Add(new LaunchSiteCircle
            {
                SiteName = siteName,
                BodyName = body.isHomeWorld ? null : body.name,
                Kind = facility == EditorFacility.SPH ? KscExclusionZone.Runway : KscExclusionZone.Pad,
                Latitude = lat,
                Longitude = lon,
                Source = "runtime",
            });
        }

        internal static void ResetForTesting()
        {
            AltSiteCirclesOverrideForTesting = null;
            RuntimeAltSiteReaderForTesting = null;
            MakingHistoryInstalledOverrideForTesting = null;
            ClearCachedCircles();
        }
    }
}
