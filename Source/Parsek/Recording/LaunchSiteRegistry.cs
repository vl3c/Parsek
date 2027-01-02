using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Which launch sites the running game has, and on which body each one stands.
    ///
    /// <para>Stock keeps two lists on <c>PSystemSetup</c> (decompiled KSP 1.12.5):
    /// <c>LaunchSites</c> (the stock and Making History sites) and <c>SpaceCenterFacilities</c>
    /// (the KSC buildings; one with a spawn point is a launch facility,
    /// <c>SpaceCenterFacility.IsLaunchFacility</c>). Kerbal Konstructs registers every site of its
    /// packs in the second one, on any body, and replaces the array each time, so the array's
    /// identity and the two lengths tell when the list changed
    /// (<see cref="ListVersion"/>).</para>
    ///
    /// <para>Headless, or before the game built its planets, the list is empty: only stock's own
    /// names are known, and those stand on the home world.</para>
    /// </summary>
    internal static class LaunchSiteRegistry
    {
        internal const string Tag = "LaunchSites";

        /// <summary>One registered site: its internal name and its body's name.</summary>
        internal struct Entry
        {
            public string Name;
            public string BodyName;
        }

        /// <summary>
        /// Every stock launch-site / facility name a vessel's <c>landedAt</c> or
        /// <c>FlightDriver.LaunchSiteName</c> can carry. All of them stand on the home world.
        /// </summary>
        internal static readonly string[] StockNames =
        {
            "LaunchPad", "Runway",
            "Desert_Launch_Site", "Desert_Airfield", "Woomerang_Launch_Site", "Island_Airfield",
        };

        private const string RunwayPieceTagPrefix = "KSC_Runway";

        /// <summary>One spawn point of a site a mod added.</summary>
        internal struct SpawnSpot
        {
            public string Name;
            public string BodyName;
            public double Latitude;
            public double Longitude;
        }

        /// <summary>
        /// How near a vessel must stand to a site's spawn point to be on that site: the radius of
        /// the put-away circles (<c>LaunchSiteExclusionZones</c>).
        /// </summary>
        internal const double SiteRadiusMeters = 50.0;

        /// <summary>Test seam (this thread only): replaces the read of the mod sites' spawn points.</summary>
        [ThreadStatic]
        internal static Func<List<SpawnSpot>> SpotReaderForTesting;

        /// <summary>Test seam (this thread only): replaces the read of the game's two lists.</summary>
        [ThreadStatic]
        internal static Func<List<Entry>> ReaderForTesting;

        private static List<Entry> cached;
        private static object cachedFacilities;
        private static int cachedFacilityCount = -1;
        private static int cachedSiteCount = -1;
        private static int listVersion;

        /// <summary>
        /// A number that changes when the game's list of launch sites changed; the cache key for
        /// anything derived from it. Allocation-free: ghost visibility reads it every frame.
        /// </summary>
        internal static int ListVersion
        {
            get
            {
                RefreshKey();
                return listVersion;
            }
        }

        internal static bool IsStockName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            for (int i = 0; i < StockNames.Length; i++)
            {
                if (string.Equals(StockNames[i], name, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The stock site a vessel's <c>landedAt</c> names: a stock name itself, or "Runway" for a
        /// part of the Space Center's runway. The second level of a career's Runway writes the Unity
        /// tag of the piece the wheels touch (<c>KSC_Runway_09</c>, measured in game); the other
        /// levels write "Runway". Stock reads both as the Runway
        /// (<c>MiniBiome.ConvertTagtoLandedAt</c>, decompiled KSP 1.12.5). Null for any other name.
        /// </summary>
        internal static string StockSiteOfLandedAt(string landedAt)
        {
            if (IsStockName(landedAt))
                return landedAt;
            return landedAt != null && landedAt.StartsWith(RunwayPieceTagPrefix, StringComparison.Ordinal)
                ? "Runway"
                : null;
        }

        /// <summary>
        /// The site name as recordings store and windows show it. KSP's internal names are
        /// "LaunchPad" and "Runway"; the Making History names carry underscores
        /// ("Woomerang_Launch_Site"). A mod site's name is already readable.
        /// </summary>
        internal static string Humanize(string siteName)
        {
            if (string.IsNullOrEmpty(siteName))
                return null;
            return string.Equals(siteName, "LaunchPad", StringComparison.Ordinal)
                ? "Launch Pad"
                : siteName.Replace('_', ' ');
        }

        /// <summary>
        /// The body a launch site stands on, by its internal name or the name a recording stores
        /// (<see cref="Humanize"/>). A stock name is always the home world. False for a site the
        /// game does not have now (a removed site pack).
        /// </summary>
        internal static bool TryGetBody(string siteName, out string bodyName)
        {
            bodyName = null;
            if (string.IsNullOrEmpty(siteName))
                return false;
            string shown = Humanize(siteName);
            for (int i = 0; i < StockNames.Length; i++)
            {
                if (string.Equals(Humanize(StockNames[i]), shown, StringComparison.Ordinal))
                {
                    bodyName = HomeWorld.HomeBodyName;
                    return true;
                }
            }
            List<Entry> entries = Entries();
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(Humanize(entries[i].Name), shown, StringComparison.Ordinal))
                {
                    bodyName = entries[i].BodyName;
                    return !string.IsNullOrEmpty(bodyName);
                }
            }
            return false;
        }

        /// <summary>
        /// True when <paramref name="siteName"/> is known to stand on another body than
        /// <paramref name="bodyName"/>, so a recording that pairs the two carries a stale site
        /// name. False for an unknown site or body: no evidence either way.
        /// </summary>
        internal static bool StandsElsewhere(string siteName, string bodyName)
        {
            return !string.IsNullOrEmpty(bodyName)
                && TryGetBody(siteName, out string siteBody)
                && !string.Equals(siteBody, bodyName, StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether a flight that starts on <paramref name="bodyName"/> from
        /// <paramref name="siteName"/> started from a launch site, on any body: the site is
        /// named, and it is not known to stand on another body. On the home world every name
        /// counts, as it always did.
        /// </summary>
        internal static bool IsLaunchSiteStart(string siteName, string bodyName)
        {
            if (string.IsNullOrEmpty(siteName) || string.IsNullOrEmpty(bodyName))
                return false;
            return HomeWorld.IsHomeBodyName(bodyName) || !StandsElsewhere(siteName, bodyName);
        }

        /// <summary>
        /// The site a mod added that a vessel at this position stands on: the one with the nearest
        /// spawn point within <see cref="SiteRadiusMeters"/>, or null. Kerbal Konstructs copies of
        /// the stock pad and runway carry the stock ones' Unity tags, which stock writes into
        /// <c>landedAt</c> on contact (<c>Vessel.SetLandedAt</c>, decompiled KSP 1.12.5), so on a
        /// copied runway only the position tells which one it is.
        /// </summary>
        internal static string AddedSiteAt(string bodyName, double latitude, double longitude, double bodyRadius)
        {
            Func<List<SpawnSpot>> reader = SpotReaderForTesting;
            return NearestSite(reader != null ? reader() : ReadAddedSpotsCore(),
                bodyName, latitude, longitude, bodyRadius);
        }

        /// <summary>Pure: <see cref="AddedSiteAt"/> over a list of spawn points.</summary>
        internal static string NearestSite(
            List<SpawnSpot> spots, string bodyName, double latitude, double longitude, double bodyRadius)
        {
            string nearest = null;
            double nearestMeters = SiteRadiusMeters;
            for (int i = 0; spots != null && i < spots.Count; i++)
            {
                if (!string.Equals(spots[i].BodyName, bodyName, StringComparison.Ordinal))
                    continue;
                double meters = LaunchAreaGeometry.SurfaceDistanceMeters(
                    latitude, longitude, spots[i].Latitude, spots[i].Longitude, bodyRadius);
                if (meters < nearestMeters)
                {
                    nearest = spots[i].Name;
                    nearestMeters = meters;
                }
            }
            return nearest;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<SpawnSpot> ReadAddedSpotsCore()
        {
            PSystemSetup setup = PSystemSetup.Instance;
            if (object.ReferenceEquals(setup, null) || setup.SpaceCenterFacilities == null)
                return null;
            var result = new List<SpawnSpot>();
            foreach (PSystemSetup.SpaceCenterFacility f in setup.SpaceCenterFacilities)
            {
                if (f == null || string.IsNullOrEmpty(f.name) || f.hostBody == null
                    || IsStockName(f.name) || !f.IsLaunchFacility())
                    continue;
                for (int s = 0; s < f.spawnPoints.Length; s++)
                {
                    if (f.spawnPoints[s] != null && LiveHomeSpaceCenter.TryReadSpawnPoint(
                            f, f.spawnPoints[s], out double lat, out double lon))
                        result.Add(new SpawnSpot
                        {
                            Name = f.name, BodyName = f.hostBody.name, Latitude = lat, Longitude = lon,
                        });
                }
            }
            return result;
        }

        /// <summary>
        /// Every launch site of the home world by the name stock looks for in a vessel's <c>landedAt</c>:
        /// the KSC pair and those the running game has on the home world. Those of Making History are on its list
        /// only with the expansion (<c>PSystemSetup.SetupLaunchSites</c>, decompiled KSP 1.12.5); without it the
        /// island airfield is scenery.
        /// </summary>
        internal static List<string> HomeSiteNames()
        {
            var names = new List<string> { "LaunchPad", "Runway" };
            List<Entry> entries = Entries();
            for (int i = 0; i < entries.Count; i++)
                if (HomeWorld.IsHomeBodyName(entries[i].BodyName) && !names.Contains(entries[i].Name))
                    names.Add(entries[i].Name);
            return names;
        }

        private static List<Entry> Entries()
        {
            Func<List<Entry>> reader = ReaderForTesting;
            if (reader != null)
                return reader() ?? new List<Entry>();
            RefreshKey();
            if (cached != null)
                return cached;
            List<Entry> read = ReadGameCore(out int skipped);
            if (read == null)
                return NoEntries;
            cached = read;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Launch site list read: sites={0} offHome={1} skipped={2} version={3}",
                read.Count, CountOffHome(read), skipped, listVersion));
            return cached;
        }

        private static readonly List<Entry> NoEntries = new List<Entry>();

        private static int CountOffHome(List<Entry> entries)
        {
            int n = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!HomeWorld.IsHomeBodyName(entries[i].BodyName))
                    n++;
            }
            return n;
        }

        private static void RefreshKey()
        {
            ReadKeyCore(out object facilities, out int facilityCount, out int siteCount);
            if (object.ReferenceEquals(facilities, cachedFacilities)
                && facilityCount == cachedFacilityCount && siteCount == cachedSiteCount)
                return;
            cachedFacilities = facilities;
            cachedFacilityCount = facilityCount;
            cachedSiteCount = siteCount;
            cached = null;
            listVersion++;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadKeyCore(out object facilities, out int facilityCount, out int siteCount)
        {
            facilities = null;
            facilityCount = 0;
            siteCount = 0;
            PSystemSetup setup = PSystemSetup.Instance;
            if (object.ReferenceEquals(setup, null))
                return;
            PSystemSetup.SpaceCenterFacility[] array = setup.SpaceCenterFacilities;
            facilities = array;
            facilityCount = array != null ? array.Length : 0;
            List<LaunchSite> sites = setup.LaunchSites;
            siteCount = sites != null ? sites.Count : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Entry> ReadGameCore(out int skipped)
        {
            skipped = 0;
            PSystemSetup setup = PSystemSetup.Instance;
            if (object.ReferenceEquals(setup, null))
                return null;
            var result = new List<Entry>();
            List<LaunchSite> sites = setup.LaunchSites;
            for (int i = 0; sites != null && i < sites.Count; i++)
            {
                LaunchSite site = sites[i];
                if (site == null || string.IsNullOrEmpty(site.name) || site.Body == null)
                {
                    skipped++;
                    continue;
                }
                result.Add(new Entry { Name = site.name, BodyName = site.Body.name });
            }
            PSystemSetup.SpaceCenterFacility[] facilities = setup.SpaceCenterFacilities;
            for (int i = 0; facilities != null && i < facilities.Length; i++)
            {
                PSystemSetup.SpaceCenterFacility f = facilities[i];
                if (f == null || !f.IsLaunchFacility())
                    continue;
                if (string.IsNullOrEmpty(f.name) || f.hostBody == null)
                {
                    skipped++;
                    continue;
                }
                result.Add(new Entry { Name = f.name, BodyName = f.hostBody.name });
            }
            return result;
        }

        internal static void ResetForTesting()
        {
            ReaderForTesting = null;
            SpotReaderForTesting = null;
            cached = null;
            cachedFacilities = null;
            cachedFacilityCount = -1;
            cachedSiteCount = -1;
            listVersion = 0;
        }
    }
}
