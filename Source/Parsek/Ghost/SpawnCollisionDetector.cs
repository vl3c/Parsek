using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>Which KSC exclusion circle a position falls in.</summary>
    internal enum KscExclusionZone
    {
        None = 0,
        Pad = 1,
        Runway = 2,
    }

    /// <summary>
    /// Pure static methods for computing vessel bounding boxes and detecting
    /// spawn-time overlap with loaded vessels. Used by the chain-tip spawn path
    /// to prevent physics explosions from overlapping vessel placement.
    /// </summary>
    internal static partial class SpawnCollisionDetector
    {
        private const string Tag = "SpawnCollision";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Returns true for vessel types that are no obstacle for a spawn: Debris, EVA, Flag,
        /// SpaceObject. For a <paramref name="surfaceReturn"/> (a ship or kerbal that comes back
        /// standing or afloat) wreckage and standing kerbals are obstacles like any ship.
        /// </summary>
        internal static bool ShouldSkipVesselType(VesselType type, bool surfaceReturn = false)
        {
            if (type == VesselType.Debris || type == VesselType.EVA)
                return !surfaceReturn;
            return type == VesselType.Flag || type == VesselType.SpaceObject;
        }

        /// <summary>What a part-owned overlap hit on a vessel means for a spawn.</summary>
        internal enum LoadedVesselHitVerdict
        {
            Blocker = 0,
            NotLoaded = 1,
            GhostMapVessel = 2,
            ExemptParent = 3,
            SkippedVesselType = 4,
            IgnoredPart = 5,
        }

        /// <summary>
        /// Pure per-hit filter of <see cref="CheckOverlapAgainstLoadedVessels"/>, checked in
        /// this order: an unloaded vessel, a ghost map vessel, the exempt vessel (an EVA's
        /// parent, T57) and a skipped vessel type do not block; anything else does. There is
        /// deliberately no active-vessel input: the vessel the player flies blocks a spawn like
        /// any other loaded vessel (todo GC9-SPAWN-IGNORES-ACTIVE-VESSEL). A hit on the one part the
        /// caller names as ignored (<paramref name="isIgnoredPart"/>: the rock a push-out has just
        /// cleared, held by another vessel's Klaw) does not block either.
        /// </summary>
        internal static LoadedVesselHitVerdict ClassifyLoadedVesselHit(
            bool loaded, bool isGhostMapVessel, uint vesselPid, uint exemptVesselPid,
            VesselType vesselType, bool isIgnoredPart = false, bool surfaceReturn = false)
        {
            if (!loaded) return LoadedVesselHitVerdict.NotLoaded;
            if (isIgnoredPart) return LoadedVesselHitVerdict.IgnoredPart;
            if (isGhostMapVessel) return LoadedVesselHitVerdict.GhostMapVessel;
            if (exemptVesselPid != 0 && vesselPid == exemptVesselPid)
                return LoadedVesselHitVerdict.ExemptParent;
            if (ShouldSkipVesselType(vesselType, surfaceReturn)) return LoadedVesselHitVerdict.SkippedVesselType;
            return LoadedVesselHitVerdict.Blocker;
        }

        /// <summary>Default half-extent per part when actual size is unknown.</summary>
        private const float DefaultPartHalfExtent = 1.25f;

        /// <summary>Fallback bounds size (full side length) when snapshot has no parts.</summary>
        private const float FallbackBoundsSize = 2f;

        // ────────────────────────────────────────────────────────────
        //  Pure methods (unit-testable)
        // ────────────────────────────────────────────────────────────

        /// <summary>
        /// Computes an axis-aligned bounding box that encloses all parts.
        /// Each part contributes a cube of side 2*halfExtent centered at localPos.
        /// Empty list returns zero-size bounds at origin.
        /// </summary>
        internal static Bounds ComputeBoundsFromParts(List<(Vector3 localPos, float halfExtent)> parts)
        {
            if (parts == null || parts.Count == 0)
            {
                ParsekLog.Verbose(Tag, "ComputeBoundsFromParts: empty part list — returning zero bounds");
                return new Bounds(Vector3.zero, Vector3.zero);
            }

            var first = parts[0];
            Bounds bounds = new Bounds(first.localPos, Vector3.one * first.halfExtent * 2f);

            for (int i = 1; i < parts.Count; i++)
            {
                var part = parts[i];
                Bounds partBounds = new Bounds(part.localPos, Vector3.one * part.halfExtent * 2f);
                bounds.Encapsulate(partBounds);
            }

            // Runs on every retry of a held spawn, and once per vessel standing near a landed one.
            ParsekLog.VerboseRateLimited(Tag,
                "bounds-from-parts|" + parts.Count.ToString(IC) + "|" + bounds.size.sqrMagnitude.ToString("F1", IC),
                $"ComputeBoundsFromParts: {parts.Count} parts — center=({bounds.center.x.ToString("F2", IC)},{bounds.center.y.ToString("F2", IC)},{bounds.center.z.ToString("F2", IC)}) " +
                $"size=({bounds.size.x.ToString("F2", IC)},{bounds.size.y.ToString("F2", IC)},{bounds.size.z.ToString("F2", IC)})");

            return bounds;
        }

        /// <summary>
        /// Reads PART subnodes from a vessel snapshot ConfigNode and computes
        /// an enclosing bounding box. Each PART must have a pos=x,y,z value.
        /// Uses <see cref="DefaultPartHalfExtent"/> per part, and an asteroid or comet part's
        /// own size (<see cref="ResolvePartHalfExtent"/>). Returns a 2m
        /// fallback bounds if snapshot is null or has no parseable parts.
        /// </summary>
        internal static Bounds ComputeVesselBounds(ConfigNode vesselSnapshot)
        {
            if (vesselSnapshot == null)
            {
                ParsekLog.Verbose(Tag, "ComputeVesselBounds: null snapshot — returning fallback 2m bounds");
                return new Bounds(Vector3.zero, Vector3.one * FallbackBoundsSize);
            }

            ConfigNode[] partNodes = vesselSnapshot.GetNodes("PART");
            if (partNodes == null || partNodes.Length == 0)
            {
                ParsekLog.Verbose(Tag, "ComputeVesselBounds: no PART subnodes — returning fallback 2m bounds");
                return new Bounds(Vector3.zero, Vector3.one * FallbackBoundsSize);
            }

            var parts = ParsePartPositions(partNodes, vesselSnapshot);

            if (parts.Count == 0)
            {
                ParsekLog.Verbose(Tag, "ComputeVesselBounds: no parseable PART positions — returning fallback 2m bounds");
                return new Bounds(Vector3.zero, Vector3.one * FallbackBoundsSize);
            }

            // Runs on every retry of a spawn-blocked chain tip: rate-limited, keyed by the
            // part counts so a different vessel still prints at once.
            ParsekLog.VerboseRateLimited(Tag,
                "vessel-bounds|" + parts.Count.ToString(IC) + "|" + partNodes.Length.ToString(IC),
                $"ComputeVesselBounds: parsed {parts.Count}/{partNodes.Length} parts");
            return ComputeBoundsFromParts(parts);
        }

        /// <summary>
        /// Parses PART ConfigNodes to extract local positions. Each PART must have a
        /// pos=x,y,z value. Returns a list of (localPos, halfExtent) tuples, the half
        /// extent from <see cref="ResolvePartHalfExtent"/>. Parts with missing or
        /// unparseable positions are skipped. <paramref name="vesselSnapshot"/> (optional)
        /// lets a bare rock fall back to its vessel's discovery size class.
        /// </summary>
        internal static List<(Vector3 localPos, float halfExtent)> ParsePartPositions(
            ConfigNode[] partNodes, ConfigNode vesselSnapshot = null)
        {
            var parts = new List<(Vector3 localPos, float halfExtent)>();
            int rockParts = 0;
            for (int i = 0; i < partNodes.Length; i++)
            {
                if (!TryParsePartPosition(partNodes[i], out Vector3 position))
                    continue;

                string source;
                float halfExtent = ResolvePartHalfExtent(partNodes[i], vesselSnapshot, out source);
                if (source != PartExtentSourceDefault)
                {
                    rockParts++;
                    string partName = partNodes[i].GetValue("name") ?? "<unnamed>";
                    string line =
                        $"ParsePartPositions: rock part '{partName}' half extent " +
                        $"{halfExtent.ToString("F1", IC)}m source={source}";
                    // Runs on every retry of a spawn-blocked chain tip: rate-limited, keyed
                    // by the part and the source so a different rock still prints at once.
                    if (source == PartExtentSourceFallbackLargest)
                        ParsekLog.InfoRateLimited(Tag, "rock-extent|" + partName + "|" + source,
                            line + " (size class unreadable: largest stock class assumed)");
                    else
                        ParsekLog.VerboseRateLimited(Tag, "rock-extent|" + partName + "|" + source, line);
                }
                parts.Add((position, halfExtent));
            }

            ParsekLog.VerboseRateLimited(Tag,
                "part-positions|" + parts.Count.ToString(IC) + "|" + partNodes.Length.ToString(IC),
                $"ParsePartPositions: parsed {parts.Count}/{partNodes.Length} parts from snapshot" +
                (rockParts > 0 ? $" ({rockParts.ToString(IC)} asteroid / comet)" : ""));
            return parts;
        }

        /// <summary>A PART node's position in the root part's axes; false when missing or unreadable.</summary>
        internal static bool TryParsePartPosition(ConfigNode part, out Vector3 position)
        {
            position = Vector3.zero;
            string[] components = (part.GetValue("pos") ?? part.GetValue("position") ?? "").Split(',');
            if (components.Length < 3
                || !float.TryParse(components[0].Trim(), NumberStyles.Float, IC, out float x)
                || !float.TryParse(components[1].Trim(), NumberStyles.Float, IC, out float y)
                || !float.TryParse(components[2].Trim(), NumberStyles.Float, IC, out float z))
                return false;
            position = new Vector3(x, y, z);
            return true;
        }

        internal const string PartExtentSourceDefault = "default";
        internal const string PartExtentSourcePrefab = "prefab";
        internal const string PartExtentSourceDiscovery = "discovery";
        internal const string PartExtentSourceFallbackLargest = "fallback-largest";

        /// <summary>
        /// Margin over a rock's nominal sphere for the procedural surface relief stock adds
        /// (PQS mods scaled by the radius, so the highest point sits above the sphere).
        /// </summary>
        internal const float RockSurfaceReliefFactor = 1.25f;

        /// <summary>
        /// Stock's largest random factor on a rock's prefab radius (decompiled
        /// ModuleAsteroid / ModuleComet <c>maxRadiusMultiplier</c> default 1.25).
        /// </summary>
        internal const float RockMaxRadiusMultiplier = 1.25f;

        /// <summary>
        /// Half extent (metres) of an asteroid or comet of a size class: the class's nominal
        /// radius (<see cref="VesselSnapshotOps.NominalRadiusForClass"/>) times the largest
        /// radius multiplier times the relief margin. An out-of-range class reads as the
        /// largest. Pure.
        /// </summary>
        internal static float RockHalfExtentForClass(int sizeClass)
        {
            return VesselSnapshotOps.NominalRadiusForClass(sizeClass)
                * RockMaxRadiusMultiplier * RockSurfaceReliefFactor;
        }

        /// <summary>
        /// Half extent of one snapshot PART for the spawn bounds (ROCK-SPAWN-BOUNDS-TOO-SMALL).
        /// An ordinary part is <see cref="DefaultPartHalfExtent"/>, grown when the part was enlarged
        /// with a resize mod (<see cref="GhostPartScale.SpawnHalfExtent"/>). An asteroid or comet part
        /// (<see cref="VesselSnapshotOps.IsRockPartNode"/>) uses its size class: from its rock
        /// module's persisted <c>prefabBaseURL</c> (<c>source=prefab</c>); else, for a bare
        /// rock vessel, the VESSEL's <c>DISCOVERY size</c> (<c>source=discovery</c>); else the
        /// largest stock class (<c>source=fallback-largest</c>). Never below the default.
        /// </summary>
        internal static float ResolvePartHalfExtent(
            ConfigNode partNode, ConfigNode vesselSnapshot, out string source)
        {
            if (!VesselSnapshotOps.IsRockPartNode(partNode))
            {
                source = PartExtentSourceDefault;
                float extent = GhostPartScale.SpawnHalfExtent(
                    DefaultPartHalfExtent, GhostPartScale.ResolveFactor(partNode)
                        * GhostTestWeightSize.LargestFactor(GhostTestWeightSize.Resolve(partNode)));
                // A procedural part's own size, never below the default.
                return ProceduralPartShape.TryReadReach(partNode, out float reach) && reach > extent ? reach : extent;
            }

            int sizeClass;
            string url;
            string why;
            if (VesselSnapshotOps.TryReadPartSizeClass(partNode, out sizeClass, out url))
            {
                source = PartExtentSourcePrefab + ":" + VesselSnapshotOps.SizeClassLetter(sizeClass);
            }
            else if (vesselSnapshot != null
                && VesselSnapshotOps.IsSpaceObjectOnlySnapshot(vesselSnapshot, out why)
                && VesselSnapshotOps.TryReadDiscoverySizeClass(vesselSnapshot, out sizeClass))
            {
                source = PartExtentSourceDiscovery + ":" + VesselSnapshotOps.SizeClassLetter(sizeClass);
            }
            else
            {
                sizeClass = VesselSnapshotOps.RockLargestSizeClass;
                source = PartExtentSourceFallbackLargest;
            }
            return Math.Max(DefaultPartHalfExtent, RockHalfExtentForClass(sizeClass));
        }

        /// <summary>
        /// Pure AABB overlap test with world-space offsets and padding.
        /// Offsets bounds a/b to world positions aCenter/bCenter, expands each
        /// by padding on all sides, then checks axis-aligned overlap on all three axes.
        /// NOTE: padding is applied to BOTH bounds, so effective clearance is 2*padding.
        /// This is intentional for safety margin.
        /// </summary>
        internal static bool BoundsOverlap(Bounds a, Vector3d aCenter, Bounds b, Vector3d bCenter, float padding)
        {
            // Compute world-space min/max for each bounds, expanded by padding
            double aMinX = aCenter.x + a.min.x - padding;
            double aMaxX = aCenter.x + a.max.x + padding;
            double aMinY = aCenter.y + a.min.y - padding;
            double aMaxY = aCenter.y + a.max.y + padding;
            double aMinZ = aCenter.z + a.min.z - padding;
            double aMaxZ = aCenter.z + a.max.z + padding;

            double bMinX = bCenter.x + b.min.x - padding;
            double bMaxX = bCenter.x + b.max.x + padding;
            double bMinY = bCenter.y + b.min.y - padding;
            double bMaxY = bCenter.y + b.max.y + padding;
            double bMinZ = bCenter.z + b.min.z - padding;
            double bMaxZ = bCenter.z + b.max.z + padding;

            // AABB overlap: must overlap on ALL three axes
            bool overlapX = aMinX <= bMaxX && aMaxX >= bMinX;
            bool overlapY = aMinY <= bMaxY && aMaxY >= bMinY;
            bool overlapZ = aMinZ <= bMaxZ && aMaxZ >= bMinZ;

            return overlapX && overlapY && overlapZ;
        }

        // ────────────────────────────────────────────────────────────
        //  KSC exclusion zone (pure, unit-testable)
        // ────────────────────────────────────────────────────────────

        /// <summary>Stock KSC launch pad latitude in degrees (<see cref="HomeSpaceCenter.StockPadLatitude"/>).</summary>
        internal const double KscPadLatitude = HomeSpaceCenter.StockPadLatitude;

        /// <summary>Stock KSC launch pad longitude in degrees (<see cref="HomeSpaceCenter.StockPadLongitude"/>).</summary>
        internal const double KscPadLongitude = HomeSpaceCenter.StockPadLongitude;

        /// <summary>Stock KSC runway start spot latitude in degrees (<see cref="HomeSpaceCenter.StockRunwayStartLatitude"/>).</summary>
        internal const double KscRunwayLatitude = HomeSpaceCenter.StockRunwayStartLatitude;

        /// <summary>Stock KSC runway start spot longitude in degrees (<see cref="HomeSpaceCenter.StockRunwayStartLongitude"/>).</summary>
        internal const double KscRunwayLongitude = HomeSpaceCenter.StockRunwayStartLongitude;

        /// <summary>
        /// Default exclusion radius in meters around KSC infrastructure points.
        /// 50m covers the immediate pad/runway structure without blocking
        /// legitimate nearby spawns. (#170)
        /// </summary>
        internal const double DefaultKscExclusionRadiusMeters = 50.0;

        /// <summary>
        /// Pure decision: is the given lat/lon within any KSC exclusion zone?
        /// Checks the launch pad and the runway start spot.
        /// Uses flat-Earth surface distance approximation (valid for short distances).
        /// Only meaningful on the home world (Kerbin) — caller must check body.isHomeWorld.
        /// </summary>
        internal static bool IsWithinKscExclusionZone(
            double latitude, double longitude, double bodyRadius, double exclusionRadiusMeters)
        {
            HomeSpaceCenter home = LiveHomeSpaceCenter.Current;
            double padDist = LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude, home.PadLatitude, home.PadLongitude, bodyRadius);
            double runwayDist = LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude, home.RunwayStartLatitude, home.RunwayStartLongitude, bodyRadius);

            bool withinPad = padDist < exclusionRadiusMeters;
            bool withinRunway = runwayDist < exclusionRadiusMeters;
            bool withinZone = withinPad || withinRunway;

            string nearest = withinPad ? "pad" : withinRunway ? "runway" : "none";
            ParsekLog.Verbose(Tag,
                string.Format(IC,
                    "IsWithinKscExclusionZone: lat={0} lon={1} padDist={2}m runwayDist={3}m radius={4}m nearest={5} → {6}",
                    latitude.ToString("F4", IC),
                    longitude.ToString("F4", IC),
                    padDist.ToString("F1", IC),
                    runwayDist.ToString("F1", IC),
                    exclusionRadiusMeters.ToString("F0", IC),
                    nearest,
                    withinZone));

            return withinZone;
        }

        /// <summary>
        /// Pure, silent classification of a lat/lon against the two KSC exclusion
        /// circles (same geometry as <see cref="IsWithinKscExclusionZone"/>). The pad
        /// wins if both circles contain the point (they are kilometres apart, so that
        /// cannot happen at the default radius).
        /// </summary>
        internal static KscExclusionZone ClassifyKscExclusionZone(
            double latitude, double longitude, double bodyRadius, double exclusionRadiusMeters)
        {
            HomeSpaceCenter home = LiveHomeSpaceCenter.Current;
            LaunchArea pad = LaunchArea.Circle(home.PadLatitude, home.PadLongitude, exclusionRadiusMeters);
            if (LaunchAreaGeometry.Contains(pad, latitude, longitude, bodyRadius))
                return KscExclusionZone.Pad;
            LaunchArea runway = LaunchArea.Circle(
                home.RunwayStartLatitude, home.RunwayStartLongitude, exclusionRadiusMeters);
            if (LaunchAreaGeometry.Contains(runway, latitude, longitude, bodyRadius))
                return KscExclusionZone.Runway;
            return KscExclusionZone.None;
        }

        /// <summary>Log / reason token for a zone: "pad", "runway" or "none".</summary>
        internal static string DescribeKscExclusionZone(KscExclusionZone zone)
        {
            switch (zone)
            {
                case KscExclusionZone.Pad: return "pad";
                case KscExclusionZone.Runway: return "runway";
                default: return "none";
            }
        }

        /// <summary>
        /// THE KSC end-of-flight retirement predicate (operator ruling 2026-09-23). A
        /// vessel that ENDS its flight parked in a KSC exclusion zone has ended its flight
        /// and is retired: it never becomes a real vessel in any scene. Returns the zone
        /// the flight ended in, or <see cref="KscExclusionZone.None"/> when it is not
        /// retired.
        ///
        /// <para>Rules: a non-EVA vessel (an EVA kerbal has no vessel to park and its pad
        /// spawn was never blocked) whose effective terminal state is Landed or Splashed
        /// (<see cref="VesselSpawner.IsSurfaceTerminal"/>, "at rest on the surface"; a
        /// Splashed end inside a 50 m circle on the pad or the runway start spot is not
        /// physically reachable and is accepted only so there is one surface-terminal
        /// definition), on the home world, whose end position lies inside the pad or
        /// runway start circle of <see cref="DefaultKscExclusionRadiusMeters"/>. Any
        /// other terminal (Orbiting, SubOrbital, Destroyed, Recovered, Docked, Boarded, or
        /// no evidence) is not a parked vessel and is never retired. Whether the recording
        /// is the FINAL segment of its flight is the caller's gate: the spawn entry points
        /// reach this only for a spawn-eligible final segment, and the crew rule applies
        /// <see cref="GhostPlaybackLogic.IsFinalSpawnSegment"/> first.</para>
        ///
        /// <para>Parked for a while, then moved (operator edge-case ruling 2026-09-23): when
        /// the position is the vessel snapshot's (<paramref name="positionIsSnapshot"/>) and
        /// the recording's resolved trajectory endpoint is known, the endpoint must ALSO lie
        /// in a circle. A stale start-of-flight snapshot on the pad of a flight whose
        /// trajectory ended elsewhere is not retired. A NaN endpoint means none is known,
        /// and the snapshot position decides alone.</para>
        /// </summary>
        internal static KscExclusionZone DecideKscEndOfFlightRetirement(
            TerminalState? effectiveTerminal,
            bool isEva,
            bool bodyIsHomeWorld,
            double latitude,
            double longitude,
            double bodyRadius,
            bool positionIsSnapshot = false,
            double endpointLatitude = double.NaN,
            double endpointLongitude = double.NaN)
        {
            return DecideLaunchSiteEndOfFlightRetirement(
                effectiveTerminal, isEva, bodyIsHomeWorld, latitude, longitude, bodyRadius,
                altSiteCircles: null,
                positionIsSnapshot: positionIsSnapshot,
                endpointLatitude: endpointLatitude,
                endpointLongitude: endpointLongitude).Kind;
        }

        /// <summary>
        /// The end-of-flight retirement predicate over EVERY launch site (owner ruling
        /// 2026-09-27; mod sites on every body 2026-12-22): the same rules as
        /// <see cref="DecideKscEndOfFlightRetirement"/> (which is this with no non-KSC circles),
        /// with the KSC pad / runway circles checked first on the home world, then the
        /// <paramref name="altSiteCircles"/> standing on <paramref name="bodyName"/> (the Making
        /// History sites and every site a mod registered,
        /// <see cref="LaunchSiteExclusionZones.GetAltSiteCircles"/>). A snapshot-sourced position retires only when the known trajectory
        /// endpoint also lies in a launch-site circle.
        /// </summary>
        internal static LaunchSiteZoneHit DecideLaunchSiteEndOfFlightRetirement(
            TerminalState? effectiveTerminal,
            bool isEva,
            bool bodyIsHomeWorld,
            double latitude,
            double longitude,
            double bodyRadius,
            IList<LaunchSiteCircle> altSiteCircles,
            bool positionIsSnapshot = false,
            double endpointLatitude = double.NaN,
            double endpointLongitude = double.NaN,
            string bodyName = null)
        {
            if (isEva)
                return LaunchSiteZoneHit.None;
            if (!VesselSpawner.IsSurfaceTerminal(effectiveTerminal))
                return LaunchSiteZoneHit.None;
            LaunchSiteZoneHit hit = LaunchSiteExclusionZones.ClassifyOnBody(
                bodyName, bodyIsHomeWorld, latitude, longitude, bodyRadius, DefaultKscExclusionRadiusMeters, altSiteCircles);
            if (!hit.IsHit)
                return hit;
            if (positionIsSnapshot
                && !double.IsNaN(endpointLatitude) && !double.IsNaN(endpointLongitude)
                && !LaunchSiteExclusionZones.ClassifyOnBody(
                    bodyName, bodyIsHomeWorld, endpointLatitude, endpointLongitude, bodyRadius,
                    DefaultKscExclusionRadiusMeters, altSiteCircles).IsHit)
                return LaunchSiteZoneHit.None;
            return hit;
        }

        /// <summary>
        /// Flat-Earth surface distance between two lat/lon points on a sphere.
        /// Valid for distances much smaller than body radius.
        /// </summary>
        internal static double SurfaceDistance(
            double lat1, double lon1, double lat2, double lon2, double bodyRadius)
        {
            double dLat = (lat1 - lat2) * Math.PI / 180.0;
            double dLon = (lon1 - lon2) * Math.PI / 180.0;
            double avgLat = (lat1 + lat2) * 0.5 * Math.PI / 180.0;
            double dx = dLon * Math.Cos(avgLat) * bodyRadius;
            double dy = dLat * bodyRadius;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        // ────────────────────────────────────────────────────────────
        //  Landed-spawn de-overlap (pure, unit-testable)
        // ────────────────────────────────────────────────────────────

        /// <summary>
        /// Minimum lateral separation (metres) enforced between a newly-materialized
        /// surface vessel and any existing same-body landed vessel. Multiple committed
        /// leaf recordings of the SAME craft delivered to the SAME ground base land
        /// within a few metres of each other; without de-overlap they stack and explode
        /// when the player loads them into physics range. 15m clears a typical small/medium
        /// rover footprint plus margin without scattering deliveries across the map. A pair of
        /// larger ships is kept apart by the ground they cover (<see cref="LandedFootprint"/>).
        /// </summary>
        internal const double DefaultLandedSpawnSeparationMeters = 15.0;

        /// <summary>Max outward spiral steps before giving up and spawning at the last candidate.</summary>
        internal const int MaxDeOverlapSpiralSteps = 64;

        /// <summary>Result of <see cref="ComputeDeOverlappedLandedSpawn"/>.</summary>
        internal struct DeOverlapResult
        {
            /// <summary>Chosen latitude (degrees) — equals the input when no nudge was needed.</summary>
            public double Latitude;
            /// <summary>Chosen longitude (degrees) — equals the input when no nudge was needed.</summary>
            public double Longitude;
            /// <summary>True when the proposed position overlapped and the result was nudged outward.</summary>
            public bool Nudged;
            /// <summary>Distance (metres) the chosen position was moved from the proposed one (0 when not nudged).</summary>
            public double NudgeMeters;
            /// <summary>Distance (metres) to the nearest blocker at the chosen position (MaxValue when none within search).</summary>
            public double NearestBlockerMeters;
            /// <summary>True when the spiral exhausted without finding a clear slot (still returns the last candidate).</summary>
            public bool Exhausted;
            /// <summary>True when the proposed position kept the minimum separation and only the ships' own size made it overlap.</summary>
            public bool NudgedForSize;
            /// <summary>How steep the ground is at the chosen spot, in degrees; 0 when nobody looked.</summary>
            public double TiltDegrees;
        }

        /// <summary>
        /// Pure decision: compute a non-overlapping landed spawn position. Given a proposed
        /// (lat, lon) and the positions of existing same-body landed vessels, returns the
        /// proposed position unchanged when none of them stands in it
        /// (<see cref="IsRecordedPlaceTaken"/>); otherwise spirals outward in fixed-metre steps (east/north
        /// geodesic offsets, small-angle on a sphere) until a clear slot is found or the spiral
        /// is exhausted.
        ///
        /// Body-agnostic and free of Unity/KSP calls so it is directly unit-testable. The caller
        /// gathers existing landed positions (loaded + on-rails proto) and converts the chosen
        /// (lat, lon) to a spawn at the SAME altitude as proposed — altitude is not nudged because
        /// stacking is a horizontal-footprint problem.
        /// </summary>
        /// <param name="proposedLat">Proposed spawn latitude (degrees).</param>
        /// <param name="proposedLon">Proposed spawn longitude (degrees).</param>
        /// <param name="existing">Existing same-body landed vessels, their footprints on the axes of the proposed spot.</param>
        /// <param name="minSeparationMeters">Minimum lateral clearance to enforce.</param>
        /// <param name="bodyRadius">Body radius (metres) for the lat/lon -> metre conversion.</param>
        /// <param name="spawnFootprint">The ground the new ship covers; unknown leaves the minimum separation alone.</param>
        internal static DeOverlapResult ComputeDeOverlappedLandedSpawn(
            double proposedLat,
            double proposedLon,
            IList<LandedSpot> existing,
            double minSeparationMeters,
            double bodyRadius,
            LandedFootprint spawnFootprint = default)
        {
            bool taken = IsRecordedPlaceTaken(proposedLat, proposedLon, existing, minSeparationMeters,
                bodyRadius, spawnFootprint, out double nearestProposed, out bool forSize);
            if (!taken)
            {
                return new DeOverlapResult
                {
                    Latitude = proposedLat,
                    Longitude = proposedLon,
                    Nudged = false,
                    NudgeMeters = 0.0,
                    NearestBlockerMeters = nearestProposed,
                    Exhausted = false,
                };
            }
            return FindSpotBeside(proposedLat, proposedLon, existing, minSeparationMeters, bodyRadius,
                spawnFootprint, forSize);
        }

        /// <summary>
        /// Does a ship of <paramref name="existing"/> stand in this very place? By the two ships' own
        /// shapes where they are known (<see cref="LandedSpot.TakesPlace"/>), else by the distance
        /// between the root parts and the ground the two cover. <paramref name="forSize"/>: only by
        /// their size, every root part being <paramref name="minSeparationMeters"/> away. Pure.
        /// </summary>
        internal static bool IsRecordedPlaceTaken(
            double lat, double lon, IList<LandedSpot> existing, double minSeparationMeters, double bodyRadius,
            LandedFootprint spawnFootprint, out double nearest, out bool forSize)
        {
            nearest = NearestExistingDistance(lat, lon, existing, bodyRadius);
            bool taken = false;
            forSize = true;
            for (int i = 0; existing != null && i < existing.Count; i++)
            {
                LandedSpot ship = existing[i];
                bool near = !ship.BySizeOnly
                    && SurfaceDistance(lat, lon, ship.Lat, ship.Lon, bodyRadius) < minSeparationMeters;
                if (!(ship.TakesPlace
                        ?? (near || OverlapsFootprint(lat, lon, spawnFootprint, ship, bodyRadius))))
                    continue;
                taken = true;
                forSize &= !near;
            }
            forSize &= taken;
            return taken;
        }

        /// <summary>How a spot beside the recorded place would hold the ship.</summary>
        internal struct SideSpot
        {
            /// <summary>False: not here at all (another ship, a building, water under a lander).</summary>
            public bool Usable;
            /// <summary>The steepest the ground is there, in degrees; 0 on water.</summary>
            public double TiltDegrees;
        }

        /// <summary>Ground up to this steep is level: a lander put down on it stays upright.</summary>
        internal const double LevelGroundMaxTiltDegrees = 5.0;

        /// <summary>
        /// How many more rings are searched for level ground once a free but steeper spot is known.
        /// 90 m: past that the ship is no longer beside its place, and the least steep spot is taken.
        /// </summary>
        internal const int LevelGroundExtraRings = 6;

        /// <summary>The search with a judge reads the terrain at every free spot, so it ends sooner, at 300 m.</summary>
        internal const int MaxJudgedSpiralSteps = 20;

        /// <summary>
        /// The nearest free spot around a taken place, ring by ring. With <paramref name="judge"/> the
        /// nearest LEVEL one it calls usable; when none is level within
        /// <see cref="LevelGroundExtraRings"/> rings of the first usable spot, the least steep of them.
        /// <c>Exhausted</c> when there is none: the result is then only the spot farthest from the others.
        /// Pure apart from the judge.
        /// </summary>
        internal static DeOverlapResult FindSpotBeside(
            double proposedLat, double proposedLon, IList<LandedSpot> existing, double minSeparationMeters,
            double bodyRadius, LandedFootprint spawnFootprint, bool forSize, Func<double, double, SideSpot> judge = null)
        {
            double nearestProposed = NearestExistingDistance(proposedLat, proposedLon, existing, bodyRadius);
            int lastRing = judge == null ? MaxDeOverlapSpiralSteps : MaxJudgedSpiralSteps;
            DeOverlapResult? leastSteep = null;
            double leastTilt = double.MaxValue;

            // Spiral outward. Each ring is one step further; samples per ring grow so the
            // arc spacing between candidates stays near the step size. The step size is the
            // separation itself so the first ring lands a full clearance away from the
            // proposed (overlapping) point.
            double cosLat = Math.Cos(proposedLat * Math.PI / 180.0);
            if (Math.Abs(cosLat) < 1e-6) cosLat = 1e-6; // avoid div-by-zero at the poles
            double metersToDegLat = 180.0 / (Math.PI * bodyRadius);
            double metersToDegLon = metersToDegLat / cosLat;
            double step = minSeparationMeters;

            double bestLat = proposedLat;
            double bestLon = proposedLon;
            double bestClearance = nearestProposed;

            for (int ring = 1; ring <= lastRing; ring++)
            {
                double ringRadius = step * ring;
                int samples = Math.Max(6, ring * 6);
                for (int s = 0; s < samples; s++)
                {
                    double angle = (2.0 * Math.PI * s) / samples;
                    double east = ringRadius * Math.Cos(angle);
                    double north = ringRadius * Math.Sin(angle);
                    double candLat = proposedLat + north * metersToDegLat;
                    double candLon = proposedLon + east * metersToDegLon;

                    double nearest = NearestExistingDistance(candLat, candLon, existing, bodyRadius);
                    if (nearest >= minSeparationMeters
                        && !OverlapsAnyFootprint(candLat, candLon, spawnFootprint, existing, bodyRadius))
                    {
                        SideSpot spot = judge != null ? judge(candLat, candLon) : new SideSpot { Usable = true };
                        if (!spot.Usable)
                            continue;
                        var found = new DeOverlapResult
                        {
                            Latitude = candLat,
                            Longitude = candLon,
                            Nudged = true,
                            NudgeMeters = ringRadius,
                            NearestBlockerMeters = nearest,
                            Exhausted = false,
                            NudgedForSize = forSize,
                            TiltDegrees = spot.TiltDegrees,
                        };
                        if (spot.TiltDegrees <= LevelGroundMaxTiltDegrees)
                            return found;
                        if (leastSteep == null)
                            lastRing = Math.Min(lastRing, ring + LevelGroundExtraRings);
                        if (spot.TiltDegrees < leastTilt)
                        {
                            leastTilt = spot.TiltDegrees;
                            leastSteep = found;
                        }
                        continue;
                    }
                    if (nearest > bestClearance)
                    {
                        bestClearance = nearest;
                        bestLat = candLat;
                        bestLon = candLon;
                    }
                }
            }

            if (leastSteep.HasValue)
                return leastSteep.Value;

            // Exhausted: return the best (most-clear) candidate found rather than the
            // overlapping proposed point — at least it maximizes separation.
            return new DeOverlapResult
            {
                Latitude = bestLat,
                Longitude = bestLon,
                Nudged = bestLat != proposedLat || bestLon != proposedLon,
                NudgeMeters = SurfaceDistance(bestLat, bestLon, proposedLat, proposedLon, bodyRadius),
                NearestBlockerMeters = bestClearance,
                Exhausted = true,
                NudgedForSize = forSize,
            };
        }

        /// <summary>
        /// Distance (metres) from (lat, lon) to the nearest entry in <paramref name="existing"/> that keeps
        /// root parts apart. Returns <see cref="double.MaxValue"/> when there is none.
        /// </summary>
        internal static double NearestExistingDistance(
            double lat, double lon, IList<LandedSpot> existing, double bodyRadius)
        {
            if (existing == null || existing.Count == 0)
                return double.MaxValue;

            double nearest = double.MaxValue;
            for (int i = 0; i < existing.Count; i++)
            {
                if (existing[i].BySizeOnly)
                    continue;
                double d = SurfaceDistance(lat, lon, existing[i].Lat, existing[i].Lon, bodyRadius);
                if (d < nearest) nearest = d;
            }
            return nearest;
        }

        // ────────────────────────────────────────────────────────────
        //  Trajectory walkback (pure, unit-testable)
        // ────────────────────────────────────────────────────────────

        /// <summary>Default timeout in seconds before walkback triggers.</summary>
        internal const double DefaultWalkbackTimeoutSeconds = 5.0;

        /// <summary>Default movement threshold in meters — blocker must move less than this for walkback.</summary>
        internal const float DefaultMovementThresholdMeters = 1.0f;

        /// <summary>
        /// Pure decision: should we trigger trajectory walkback?
        /// Returns true when the spawn has been blocked for at least <paramref name="timeoutSeconds"/>
        /// AND the blocking vessel has moved less than <paramref name="movementThreshold"/> meters,
        /// indicating an immovable vessel deadlock.
        /// </summary>
        internal static bool ShouldTriggerWalkback(
            double blockedSinceUT,
            double currentUT,
            double timeoutSeconds,
            float blockerDistanceChangeMeters,
            float movementThreshold)
        {
            double elapsed = currentUT - blockedSinceUT;
            bool timeoutReached = elapsed >= timeoutSeconds;
            bool blockerStationary = blockerDistanceChangeMeters < movementThreshold;

            // Called on every retry of a spawn-blocked chain tip: rate-limited, keyed by
            // the verdict so a change (timeout reached, blocker moved) prints at once.
            ParsekLog.VerboseRateLimited(Tag,
                "walkback-trigger|" + timeoutReached + "|" + blockerStationary,
                string.Format(IC,
                    "ShouldTriggerWalkback: elapsed={0}s timeout={1}s blockerMoved={2}m threshold={3}m → timeout={4} stationary={5} → {6}",
                    elapsed.ToString("F2", IC),
                    timeoutSeconds.ToString("F1", IC),
                    blockerDistanceChangeMeters.ToString("F2", IC),
                    movementThreshold.ToString("F2", IC),
                    timeoutReached, blockerStationary,
                    timeoutReached && blockerStationary));

            return timeoutReached && blockerStationary;
        }

        /// <summary>
        /// Walk backward along a trajectory to find the latest point where the spawn
        /// bounding box does NOT overlap with any blocker. Used to resolve immovable
        /// vessel deadlocks by spawning at an earlier trajectory position.
        /// </summary>
        /// <param name="points">Trajectory points to walk backward through.</param>
        /// <param name="spawnBounds">Bounding box of the vessel to spawn (local-space).</param>
        /// <param name="padding">Padding in meters added to each side of the AABB.</param>
        /// <param name="pointToWorldPos">Converts a TrajectoryPoint to world-space position.
        /// At runtime: CelestialBody.GetWorldSurfacePosition. In tests: SimplePointToWorldPos.</param>
        /// <param name="isOverlapping">Returns true if a vessel at the given world position overlaps
        /// with any blocker. At runtime: CheckOverlapAgainstLoadedVessels. In tests: geometric check.</param>
        /// <returns>Index of the latest non-overlapping point, or -1 if the entire trajectory overlaps
        /// (or if the trajectory is null/empty).</returns>
        internal static int WalkbackAlongTrajectory(
            List<TrajectoryPoint> points,
            Bounds spawnBounds,
            float padding,
            Func<TrajectoryPoint, Vector3d> pointToWorldPos,
            Func<Vector3d, bool> isOverlapping)
        {
            return WalkbackAlongTrajectory(points, spawnBounds, padding, pointToWorldPos,
                (worldPos, ut) => isOverlapping(worldPos));
        }

        /// <summary>
        /// <see cref="WalkbackAlongTrajectory(List{TrajectoryPoint}, Bounds, float, Func{TrajectoryPoint, Vector3d}, Func{Vector3d, bool})"/>
        /// whose overlap predicate also receives the candidate's recorded UT.
        /// </summary>
        internal static int WalkbackAlongTrajectory(
            List<TrajectoryPoint> points,
            Bounds spawnBounds,
            float padding,
            Func<TrajectoryPoint, Vector3d> pointToWorldPos,
            Func<Vector3d, double, bool> isOverlappingAtUT)
        {
            if (points == null || points.Count == 0)
            {
                ParsekLog.Verbose(Tag, "WalkbackAlongTrajectory: null or empty trajectory — returning -1");
                return -1;
            }

            ParsekLog.Verbose(Tag,
                string.Format(IC,
                    "WalkbackAlongTrajectory: walking back from index {0} (UT={1})",
                    (points.Count - 1),
                    points[points.Count - 1].ut.ToString("F2", IC)));

            for (int i = points.Count - 1; i >= 0; i--)
            {
                Vector3d worldPos = pointToWorldPos(points[i]);
                bool overlaps = isOverlappingAtUT(worldPos, points[i].ut);

                ParsekLog.Verbose(Tag,
                    string.Format(IC,
                        "WalkbackAlongTrajectory: index={0} UT={1} pos=({2},{3},{4}) overlaps={5}",
                        i,
                        points[i].ut.ToString("F2", IC),
                        worldPos.x.ToString("F1", IC),
                        worldPos.y.ToString("F1", IC),
                        worldPos.z.ToString("F1", IC),
                        overlaps));

                if (!overlaps)
                {
                    ParsekLog.Info(Tag,
                        string.Format(IC,
                            "WalkbackAlongTrajectory: found valid position at index {0} (UT={1})",
                            i, points[i].ut.ToString("F2", IC)));
                    return i;
                }
            }

            ParsekLog.Warn(Tag,
                "WalkbackAlongTrajectory: entire trajectory overlaps — returning -1 (manual placement fallback)");
            return -1;
        }

        /// <summary>
        /// The part of a recording's flat <see cref="Recording.Points"/> list a walkback may
        /// read as body-fixed lat/lon/alt on <paramref name="endBodyName"/>: the contiguous run
        /// ending at the last point, walked backward until the first point that cannot be
        /// placed on that body. Inside a RELATIVE section the flat entries are anchor-local
        /// metre offsets (<see cref="FlatPointFrameDispatch"/>): an entry whose section also
        /// recorded a body-fixed shadow at its UT is replaced by that shadow, one with no
        /// shadow ends the run, and so does a point on another body (an SOI crossing). The run
        /// stops rather than skipping, so the walkback never interpolates across a span it
        /// cannot place. A null or empty <paramref name="endBodyName"/>, or an empty point
        /// body name, is not body-checked. Returns the run in chronological order (never null).
        /// </summary>
        internal static List<TrajectoryPoint> ResolveWalkbackPointsOnBody(
            List<TrajectoryPoint> points,
            IList<TrackSection> sections,
            string endBodyName,
            string logContext)
        {
            var resolved = new List<TrajectoryPoint>();
            if (points == null || points.Count == 0)
                return resolved;

            int substituted = 0;
            int stopIndex = -1;
            string stopReason = null;
            for (int i = points.Count - 1; i >= 0; i--)
            {
                FlatPointFrame frame = FlatPointFrameDispatch.Classify(
                    sections, points[i], out TrajectoryPoint bodyFixed);
                if (frame == FlatPointFrame.RelativeNoShadow)
                {
                    stopIndex = i;
                    stopReason = "relative-no-shadow";
                    break;
                }
                if (!string.IsNullOrEmpty(endBodyName)
                    && !string.IsNullOrEmpty(bodyFixed.bodyName)
                    && !string.Equals(bodyFixed.bodyName, endBodyName, StringComparison.Ordinal))
                {
                    stopIndex = i;
                    stopReason = "body-change(" + bodyFixed.bodyName + ")";
                    break;
                }
                if (frame == FlatPointFrame.RelativeWithShadow)
                    substituted++;
                resolved.Add(bodyFixed);
            }
            resolved.Reverse();

            if (stopReason != null || substituted > 0)
            {
                // A blocked spawn retries about once a second: one line per recording and
                // outcome, so a changed stop still prints at once.
                ParsekLog.VerboseRateLimited(Tag,
                    "walkback-points|" + (logContext ?? "(none)") + "|" + (stopReason ?? "none")
                        + "|" + resolved.Count.ToString(IC),
                    string.Format(IC,
                        "Walkback points resolved for {0} on body={1}: kept={2}/{3} relativeShadowsUsed={4} " +
                        "stop={5} stopIndex={6} stopUT={7}",
                        string.IsNullOrEmpty(logContext) ? "(none)" : logContext,
                        string.IsNullOrEmpty(endBodyName) ? "(any)" : endBodyName,
                        resolved.Count,
                        points.Count,
                        substituted,
                        stopReason ?? "none",
                        stopIndex,
                        stopIndex >= 0 ? points[stopIndex].ut.ToString("F2", IC) : "n/a"));
            }
            return resolved;
        }

        /// <summary>Default walkback sub-step size in metres for the subdivided variant. (#264)</summary>
        internal const float DefaultWalkbackStepMeters = 1.5f;

        /// <summary>
        /// Maximum sub-steps generated from a single trajectory segment. Clamps against
        /// pathological orbital trajectories with multi-km adaptive-sample gaps (tens of
        /// km between points would otherwise yield 30k+ sub-steps per segment, burning
        /// main-thread time on the per-sub-step CheckOverlapAgainstLoadedVessels call).
        /// Normal EVA-scale segments are well below this cap (100 m / 1.5 m step = 67).
        /// </summary>
        internal const int MaxSubStepsPerSegment = 500;

        /// <summary>
        /// Walk backward along a trajectory, subdividing each segment with linear lat/lon/alt
        /// interpolation at a fixed metric step size, and return the first non-overlapping
        /// candidate found while walking outward from the last point. (#264)
        ///
        /// Distance between consecutive points is measured with <see cref="SurfaceDistance"/>
        /// (flat-Earth dx/dy approximation). At EVA scales (points ≤ tens of metres apart,
        /// trajectories ≤ 1 km end-to-end) the flat approximation is accurate to well under 1% —
        /// more than precise enough for step-count sizing on a 1.5 m granularity.
        ///
        /// Unlike the older point-granularity <see cref="WalkbackAlongTrajectory"/>, this
        /// variant subdivides between points so a walkback on a fast-moving trajectory advances
        /// in 1-2 m increments rather than potentially skipping 10-50 m per step. Used by
        /// VesselSpawner for end-of-recording spawns and now by VesselGhoster for primary
        /// chain-tip walkback, with the point-granularity helper retained only as a fallback
        /// when body resolution is unavailable.
        /// </summary>
        /// <param name="points">Trajectory points to walk backward through.</param>
        /// <param name="bodyRadius">Body radius in metres (for <see cref="SurfaceDistance"/>).</param>
        /// <param name="stepMeters">Sub-step size in metres (e.g. <see cref="DefaultWalkbackStepMeters"/>).</param>
        /// <param name="latLonAltToWorldPos">Converts a (lat, lon, alt) tuple to a world-space position.
        /// At runtime: <c>(lat,lon,alt) =&gt; body.GetWorldSurfacePosition(lat,lon,alt)</c>. In tests:
        /// a simple sphere projection.</param>
        /// <param name="isOverlapping">Returns true if a vessel at the given world position overlaps
        /// with any blocker. At runtime: calls <see cref="CheckOverlapAgainstLoadedVessels"/>.
        /// In tests: a geometric predicate.</param>
        /// <returns>
        /// <c>(found=true, lat, lon, alt, worldPos)</c> on the first non-overlapping sub-step
        /// encountered while walking outward from the last trajectory point;
        /// <c>(found=false, 0, 0, 0, <see cref="Vector3d.zero"/>)</c> if the entire trajectory overlaps
        /// or the input is null/empty.
        /// </returns>
        internal static (bool found, double lat, double lon, double alt, Vector3d worldPos)
            WalkbackAlongTrajectorySubdivided(
                List<TrajectoryPoint> points,
                double bodyRadius,
                float stepMeters,
                Func<double, double, double, Vector3d> latLonAltToWorldPos,
                Func<Vector3d, bool> isOverlapping)
        {
            var result = WalkbackAlongTrajectorySubdividedDetailed(
                points,
                bodyRadius,
                stepMeters,
                latLonAltToWorldPos,
                isOverlapping);

            return result.found
                ? (true, result.point.latitude, result.point.longitude, result.point.altitude, result.worldPos)
                : (false, 0, 0, 0, Vector3d.zero);
        }

        internal static (bool found, TrajectoryPoint point, Vector3d worldPos)
            WalkbackAlongTrajectorySubdividedDetailed(
                List<TrajectoryPoint> points,
                double bodyRadius,
                float stepMeters,
                Func<double, double, double, Vector3d> latLonAltToWorldPos,
                Func<Vector3d, bool> isOverlapping)
        {
            return WalkbackAlongTrajectorySubdividedDetailed(points, bodyRadius, stepMeters,
                latLonAltToWorldPos, (worldPos, ut, rotation) => isOverlapping(worldPos));
        }

        /// <summary>
        /// Subdivided walkback whose overlap predicate also receives the candidate's recorded UT
        /// (linearly interpolated between the segment's points like its position), so a
        /// time-dependent exemption (<see cref="CoexistingTreeSiblingSpawn"/>) is judged at the
        /// moment the spawning vessel stood at the candidate, and its rotation (the rotation of
        /// the point it returns), for a spawn that takes the attitude recorded at the point it
        /// walked back to. <paramref name="spawnAltitude"/>
        /// (lat, lon, recorded altitude, rotation) gives the altitude the spawn is put at there:
        /// the spot is tested, and returned, at that altitude. Null keeps the recorded one.
        /// </summary>
        internal static (bool found, TrajectoryPoint point, Vector3d worldPos)
            WalkbackAlongTrajectorySubdividedDetailed(
                List<TrajectoryPoint> points,
                double bodyRadius,
                float stepMeters,
                Func<double, double, double, Vector3d> latLonAltToWorldPos,
                Func<Vector3d, double, Quaternion, bool> isOverlapping,
                Func<double, double, double, Quaternion, double> spawnAltitude = null)
        {
            if (points == null || points.Count == 0)
            {
                ParsekLog.Verbose(Tag, "WalkbackSubdivided: null or empty trajectory — returning (false, …)");
                return (false, default, Vector3d.zero);
            }

            if (stepMeters <= 0f)
            {
                ParsekLog.Warn(Tag,
                    string.Format(IC, "WalkbackSubdivided: invalid stepMeters={0} — clamping to {1}",
                        stepMeters.ToString("F2", IC), DefaultWalkbackStepMeters.ToString("F2", IC)));
                stepMeters = DefaultWalkbackStepMeters;
            }

            // Base case: try the last point exactly. The caller already confirmed overlap at
            // this position, but the test suite may call this helper directly with a cleared
            // last point, so this is a safe base case.
            int last = points.Count - 1;
            var lastPt = points[last];
            if (spawnAltitude != null)
                lastPt.altitude = spawnAltitude(lastPt.latitude, lastPt.longitude, lastPt.altitude, lastPt.rotation);
            Vector3d lastWorldPos = latLonAltToWorldPos(lastPt.latitude, lastPt.longitude, lastPt.altitude);
            if (!isOverlapping(lastWorldPos, lastPt.ut, lastPt.rotation))
            {
                ParsekLog.Info(Tag,
                    string.Format(IC,
                        "WalkbackSubdivided: last point clear at index {0} (UT={1})",
                        last, lastPt.ut.ToString("F2", IC)));
                return (true, lastPt, lastWorldPos);
            }

            ParsekLog.Verbose(Tag,
                string.Format(IC,
                    "WalkbackSubdivided: walking back from index {0} (UT={1}) with step={2}m",
                    last, lastPt.ut.ToString("F2", IC), stepMeters.ToString("F2", IC)));

            int totalSubStepsChecked = 0;
            for (int i = last; i >= 1; i--)
            {
                var segEnd = points[i];       // later in time (index i)
                var segStart = points[i - 1]; // earlier in time (index i-1)
                double dMeters = SurfaceDistance(segStart.latitude, segStart.longitude,
                    segEnd.latitude, segEnd.longitude, bodyRadius);
                int nRaw = Math.Max(1, (int)Math.Ceiling(dMeters / stepMeters));
                int n = Math.Min(nRaw, MaxSubStepsPerSegment);
                if (n < nRaw)
                {
                    // Rate-limited: a pathological 20-segment orbital trajectory would
                    // otherwise burst 20 warnings per walkback attempt. Shared key across
                    // all walkback calls — the warning is diagnostic ("you have overly
                    // sparse trajectory sampling"), one line every few seconds suffices.
                    ParsekLog.WarnRateLimited(Tag, "walkback-subdivided-clamp",
                        string.Format(IC,
                            "WalkbackSubdivided: segment [{0}↔{1}] d={2}m requested n={3} > max {4} — clamping (effective step = {5}m)",
                            i - 1, i, dMeters.ToString("F2", IC), nRaw, MaxSubStepsPerSegment,
                            (dMeters / n).ToString("F2", IC)));
                }

                ParsekLog.Verbose(Tag,
                    string.Format(IC,
                        "WalkbackSubdivided: segment [{0}↔{1}] d={2}m n={3} stepping back",
                        i - 1, i, dMeters.ToString("F2", IC), n));

                for (int k = 1; k <= n; k++)
                {
                    double t = (double)k / (double)n;
                    double lat = segEnd.latitude + (segStart.latitude - segEnd.latitude) * t;
                    double lon = TrajectoryMath.LerpLongitudeDegrees(segEnd.longitude, segStart.longitude, t);
                    double alt = segEnd.altitude + (segStart.altitude - segEnd.altitude) * t;
                    double ut = segEnd.ut + (segStart.ut - segEnd.ut) * t;
                    Quaternion rotation = SlerpQuaternionManaged(segEnd.rotation, segStart.rotation, (float)t);
                    if (spawnAltitude != null)
                        alt = spawnAltitude(lat, lon, alt, rotation);
                    Vector3d worldPos = latLonAltToWorldPos(lat, lon, alt);
                    totalSubStepsChecked++;
                    bool overlaps = isOverlapping(worldPos, ut, rotation);

                    if (!overlaps)
                    {
                        TrajectoryPoint interpolatedPoint = InterpolateTrajectoryPoint(segEnd, segStart, (float)t);
                        if (spawnAltitude != null)
                            interpolatedPoint.altitude = alt;
                        ParsekLog.Info(Tag,
                            string.Format(IC,
                                "WalkbackSubdivided: cleared at segment [{0}↔{1}] step {2}/{3} lat={4} lon={5} alt={6} (total sub-steps checked={7})",
                                i - 1, i, k, n,
                                interpolatedPoint.latitude.ToString("F6", IC),
                                interpolatedPoint.longitude.ToString("F6", IC),
                                interpolatedPoint.altitude.ToString("F1", IC),
                                totalSubStepsChecked));
                        return (true, interpolatedPoint, worldPos);
                    }

                    // Rate-limit per-sub-step overlap log spam: 1 in 10 candidates
                    if ((totalSubStepsChecked % 10) == 0)
                    {
                        ParsekLog.VerboseRateLimited(Tag, "walkback-substep-overlap",
                            string.Format(IC,
                                "WalkbackSubdivided: overlapping at sub-step {0}/{1} on segment [{2}↔{3}] (total={4})",
                                k, n, i - 1, i, totalSubStepsChecked));
                    }
                }
            }

            ParsekLog.Warn(Tag,
                string.Format(IC,
                    "WalkbackSubdivided: entire trajectory overlaps after {0} sub-steps — returning (false, …) (walkback exhausted)",
                    totalSubStepsChecked));
            return (false, default, Vector3d.zero);
        }

        private static TrajectoryPoint InterpolateTrajectoryPoint(
            TrajectoryPoint later,
            TrajectoryPoint earlier,
            float t)
        {
            t = Clamp01Managed(t);

            string bodyName;
            if (string.Equals(later.bodyName, earlier.bodyName, StringComparison.Ordinal))
            {
                bodyName = later.bodyName;
            }
            else if (t < 0.5f)
            {
                bodyName = string.IsNullOrEmpty(later.bodyName) ? earlier.bodyName : later.bodyName;
            }
            else
            {
                bodyName = string.IsNullOrEmpty(earlier.bodyName) ? later.bodyName : earlier.bodyName;
            }

            if (!string.Equals(later.bodyName, earlier.bodyName, StringComparison.Ordinal))
            {
                ParsekLog.Verbose(Tag,
                    string.Format(IC,
                        "WalkbackSubdivided: body transition later='{0}' earlier='{1}' t={2:F2} -> using '{3}'",
                        string.IsNullOrEmpty(later.bodyName) ? "(none)" : later.bodyName,
                        string.IsNullOrEmpty(earlier.bodyName) ? "(none)" : earlier.bodyName,
                        t,
                        string.IsNullOrEmpty(bodyName) ? "(none)" : bodyName));
            }

            return new TrajectoryPoint
            {
                ut = later.ut + (earlier.ut - later.ut) * t,
                latitude = later.latitude + (earlier.latitude - later.latitude) * t,
                longitude = TrajectoryMath.LerpLongitudeDegrees(later.longitude, earlier.longitude, t),
                altitude = later.altitude + (earlier.altitude - later.altitude) * t,
                rotation = SlerpQuaternionManaged(later.rotation, earlier.rotation, t),
                velocity = new Vector3(
                    LerpFloat(later.velocity.x, earlier.velocity.x, t),
                    LerpFloat(later.velocity.y, earlier.velocity.y, t),
                    LerpFloat(later.velocity.z, earlier.velocity.z, t)),
                bodyName = bodyName,
                funds = later.funds + (earlier.funds - later.funds) * t,
                science = later.science + (earlier.science - later.science) * t,
                reputation = later.reputation + (earlier.reputation - later.reputation) * t,
                // Phase 7: lerp clearance through walkback (NaN propagates).
                recordedGroundClearance = later.recordedGroundClearance
                    + (earlier.recordedGroundClearance - later.recordedGroundClearance) * t,
            };
        }

        private static float Clamp01Managed(float value)
        {
            if (float.IsNaN(value) || value <= 0f)
                return 0f;
            if (value >= 1f)
                return 1f;
            return value;
        }

        private static float LerpFloat(float a, float b, float t)
        {
            return a + (b - a) * t;
        }

        private static Quaternion SlerpQuaternionManaged(Quaternion from, Quaternion to, float t)
        {
            from = TrajectoryMath.SanitizeQuaternion(from);
            to = TrajectoryMath.SanitizeQuaternion(to);

            double dot =
                (from.x * to.x) +
                (from.y * to.y) +
                (from.z * to.z) +
                (from.w * to.w);

            if (dot < 0.0)
            {
                to = new Quaternion(-to.x, -to.y, -to.z, -to.w);
                dot = -dot;
            }

            if (dot > 0.9995)
            {
                return TrajectoryMath.SanitizeQuaternion(new Quaternion(
                    LerpFloat(from.x, to.x, t),
                    LerpFloat(from.y, to.y, t),
                    LerpFloat(from.z, to.z, t),
                    LerpFloat(from.w, to.w, t)));
            }

            dot = Math.Max(-1.0, Math.Min(1.0, dot));
            double theta0 = Math.Acos(dot);
            double sinTheta0 = Math.Sin(theta0);
            if (Math.Abs(sinTheta0) < 1e-8)
                return from;

            double theta = theta0 * t;
            double scaleFrom = Math.Sin(theta0 - theta) / sinTheta0;
            double scaleTo = Math.Sin(theta) / sinTheta0;

            return TrajectoryMath.SanitizeQuaternion(new Quaternion(
                (float)((scaleFrom * from.x) + (scaleTo * to.x)),
                (float)((scaleFrom * from.y) + (scaleTo * to.y)),
                (float)((scaleFrom * from.z) + (scaleTo * to.z)),
                (float)((scaleFrom * from.w) + (scaleTo * to.w))));
        }

        /// <summary>
        /// Pure helper for testing: converts a TrajectoryPoint's lat/lon/alt to a simple
        /// Cartesian position on a sphere of the given radius. Uses standard geographic
        /// to Cartesian conversion: x = (R+alt)*cos(lat)*cos(lon), y = (R+alt)*sin(lat),
        /// z = (R+alt)*cos(lat)*sin(lon).
        /// At runtime, the actual conversion uses CelestialBody.GetWorldSurfacePosition.
        /// </summary>
        internal static Vector3d SimplePointToWorldPos(TrajectoryPoint pt, double bodyRadius)
        {
            double r = bodyRadius + pt.altitude;
            double latRad = pt.latitude * Math.PI / 180.0;
            double lonRad = pt.longitude * Math.PI / 180.0;

            double x = r * Math.Cos(latRad) * Math.Cos(lonRad);
            double y = r * Math.Sin(latRad);
            double z = r * Math.Cos(latRad) * Math.Sin(lonRad);

            return new Vector3d(x, y, z);
        }

        // ────────────────────────────────────────────────────────────
        //  KSP-runtime methods (not unit-testable)
        // ────────────────────────────────────────────────────────────

        /// <summary>
        /// Layer mask for part-collider overlap checks. Matches KSP's own
        /// <c>LayerUtil.DefaultEquivalent = 0x820001</c> (bits 0, 17, 23) — the
        /// authoritative "part-bearing layers" mask used inside
        /// <c>Vessel.CheckGroundCollision</c>, verified against the decompiled
        /// KSP source. Using KSP's own constant guarantees we'll see every layer
        /// the game considers a part-ownable surface.
        ///
        /// <para>We do NOT widen to include terrain (layer 15) or building
        /// layers — they aren't part-ownable, and the downstream
        /// <see cref="FlightGlobals.GetPartUpwardsCached"/> filter would strip
        /// them anyway. But narrowing the mask keeps the overlap query cheaper
        /// when spawning near cluttered KSC scenery.</para>
        /// </summary>
        private static int PartOverlapLayerMask
        {
            get { return LayerUtil.DefaultEquivalent; }
        }

        private static SurfacePosition SurfacePositionOver(CelestialBody body, Vector3d world)
        {
            body.GetLatLonAlt(world, out double latitude, out double longitude, out double altitude);
            return new SurfacePosition { body = body.name, latitude = latitude, longitude = longitude, altitude = altitude };
        }

        /// <summary>
        /// Checks whether a vessel spawned at <paramref name="spawnWorldPos"/> with
        /// the given <paramref name="spawnBox"/> (its bounds turned to the attitude it appears
        /// with, <see cref="ResolveSpawnOverlapBox"/>) would overlap any real
        /// part collider of a loaded vessel. Uses <see cref="Physics.OverlapBox"/>
        /// so the other vessel's actual part geometry is considered — no more
        /// 2 m-cube approximation.
        ///
        /// <para>Hit filtering: each overlapping collider is resolved to its owning
        /// <see cref="Part"/> via <see cref="FlightGlobals.GetPartUpwardsCached"/>
        /// (same helper KSP uses in <c>Vessel.CheckGroundCollision</c>). Hits
        /// without a Part owner (terrain, buildings, runway mesh colliders) are
        /// ignored. Each part-owned hit is then classified by
        /// <see cref="ClassifyLoadedVesselHit"/>: an unloaded vessel, a ghost map vessel, the
        /// exempt vessel (an EVA's parent) and a skipped vessel type do not block. The ACTIVE
        /// vessel blocks like any other loaded vessel (todo GC9-SPAWN-IGNORES-ACTIVE-VESSEL): a
        /// spawn whose source IS the active vessel was adopted before any collision check, so a
        /// vessel the player flies onto a spawn spot is a real obstacle. When <paramref name="spawningRecording"/>
        /// is given, a hit on a live vessel Parsek spawned from another member of the same
        /// committed tree that co-existed with it at its recorded spot is filtered too
        /// (<see cref="CoexistingTreeSiblingSpawn"/>). A walkback passes the candidate's recorded
        /// UT as <paramref name="candidateUT"/> so a sibling counts only if it already stood at its
        /// spot at that UT; NaN means the end-of-recording position. A ship this one stood on is
        /// filtered only while <paramref name="spawnWorldPos"/> is the recorded place.</para>
        /// <para><paramref name="byOwnShape"/> tests each part's own box instead of the one around the
        /// ship (<see cref="CheckRecordedPlace"/>). <paramref name="surfaceReturn"/>: wreckage and standing
        /// kerbals block too (<see cref="ShouldSkipVesselType"/>). <paramref name="offTheGround"/>: they do as
        /// well, those of the ship's own flight left out (<see cref="CheckOverlapOffTheGround"/>).</para>
        /// </summary>
        internal static (bool overlap, float closestDistance, string blockerName, Vessel blockerVessel) CheckOverlapAgainstLoadedVessels(
            Vector3d spawnWorldPos, SpawnBox spawnBox, float padding,
            uint exemptVesselPid = 0, Recording spawningRecording = null, string site = null,
            double candidateUT = double.NaN, Part ignorePart = null, bool byOwnShape = false,
            bool surfaceReturn = false, bool offTheGround = false)
        {
            ResolveSpawnOverlapBox(spawnWorldPos, spawnBox, padding,
                out Vector3 worldCenter, out Vector3 halfExtents, out Quaternion worldRotation);

            // Rate-limited: walkback calls this once per sub-step (potentially hundreds of
            // calls per spawn attempt). A single diagnostic line per second is enough to
            // confirm the method is being called and see the latest parameters.
            ParsekLog.VerboseRateLimited(Tag, "overlap-check-entry",
                $"CheckOverlapAgainstLoadedVessels: Physics.OverlapBox at " +
                $"({worldCenter.x.ToString("F0", IC)},{worldCenter.y.ToString("F0", IC)},{worldCenter.z.ToString("F0", IC)}) " +
                $"halfExtents=({halfExtents.x.ToString("F1", IC)},{halfExtents.y.ToString("F1", IC)},{halfExtents.z.ToString("F1", IC)}) " +
                $"padding={padding.ToString("F1", IC)}m " +
                $"attitude={(spawnBox.WorldRotation.HasValue ? "recorded" : "unknown (enclosing cube)")}" +
                (byOwnShape ? $", own shape ({spawnBox.Shape.Boxes.Count.ToString(IC)} parts)" : "") +
                (exemptVesselPid != 0 ? $", exemptPid={exemptVesselPid} (T57)" : ""));

            Collider[] hits = byOwnShape
                ? PartCollidersInShape(spawnWorldPos, spawnBox, padding)
                : PartCollidersIn(worldCenter, halfExtents, worldRotation);

            if (hits == null || hits.Length == 0)
            {
                // Happy path, no log -- walkback's per-substep summary is enough.
                return (false, float.MaxValue, null, null);
            }

            bool anyOverlap = false;
            float closestDist = float.MaxValue;
            string blockerName = null;
            Vessel blockerVessel = null;
            int totalHits = hits.Length;
            int nonPartHits = 0;
            int filteredHits = 0;
            var reportedPids = new HashSet<uint>();

            for (int i = 0; i < hits.Length; i++)
            {
                Collider hit = hits[i];
                if (hit == null) continue;

                Part part = PartOf(hit);
                if (part == null)
                {
                    nonPartHits++;
                    continue;
                }

                Vessel other = part.vessel;
                if (other == null)
                {
                    nonPartHits++;
                    continue;
                }
                if (ChainTipStaleVessel.IsLeaving(other.persistentId))
                {
                    filteredHits++;
                    continue;
                }

                LoadedVesselHitVerdict verdict = ClassifyLoadedVesselHit(
                    other.loaded,
                    GhostMapPresence.IsGhostOrDroneVessel(other.persistentId),
                    other.persistentId,
                    surfaceReturn && VesselSpawner.IsRelaunchOfParentShip(
                        spawningRecording, other.persistentId, other.id.ToString("N", IC)) ? 0u : exemptVesselPid,
                    other.vesselType,
                    isIgnoredPart: ignorePart != null && part == ignorePart,
                    surfaceReturn: surfaceReturn || (offTheGround && !CoexistingTreeSiblingSpawn.IsOfOwnFlight(
                        spawningRecording, other.persistentId, other.id.ToString("N", IC))));
                if (verdict == LoadedVesselHitVerdict.NotLoaded
                    || verdict == LoadedVesselHitVerdict.GhostMapVessel
                    || verdict == LoadedVesselHitVerdict.IgnoredPart)
                {
                    filteredHits++;
                    continue;
                }
                if (verdict == LoadedVesselHitVerdict.ExemptParent)
                {
                    // Rate-limited per-vessel: walkback substeps hitting the same exempt
                    // parent vessel would otherwise log once per substep.
                    if (reportedPids.Add(other.persistentId))
                    {
                        // Resolved before the call: the resolver logs, and a dropped line runs no hole.
                        string parentName = Recording.ResolveLocalizedName(other.vesselName);
                        ParsekLog.VerboseRateLimited(Tag, "overlap-exempt-" + other.persistentId,
                            $"Skipping exempt parent vessel '{parentName}' " +
                            $"(pid={other.persistentId}) for EVA collision check (T57)");
                    }
                    filteredHits++;
                    continue;
                }
                if (verdict == LoadedVesselHitVerdict.SkippedVesselType)
                {
                    if (reportedPids.Add(other.persistentId))
                        ParsekLog.VerboseRateLimited(Tag, "overlap-skiptype-" + other.persistentId,
                            string.Format(IC, "Skipping {0} vessel '{1}' in overlap check",
                                other.vesselType, Recording.ResolveLocalizedName(other.vesselName)));
                    filteredHits++;
                    continue;
                }

                if (spawningRecording != null
                    && other.mainBody != null
                    && CoexistingTreeSiblingSpawn.IsExemptBlocker(
                        spawningRecording,
                        other.persistentId,
                        other.id.ToString("N", IC),
                        Recording.ResolveLocalizedName(other.vesselName),
                        other.mainBody.name,
                        other.latitude,
                        other.longitude,
                        other.mainBody.Radius,
                        site ?? "flight-overlap",
                        candidateUT,
                        SurfacePositionOver(other.mainBody, spawnWorldPos)))
                {
                    filteredHits++;
                    continue;
                }

                anyOverlap = true;
                Vector3d otherPos = other.GetWorldPos3D();
                float dist = (float)Vector3d.Distance(spawnWorldPos, otherPos);
                if (dist < closestDist)
                {
                    closestDist = dist;
                    blockerName = Recording.ResolveLocalizedName(other.vesselName);
                    blockerVessel = other;
                }

                if (reportedPids.Add(other.persistentId))
                {
                    bool isActive = other == FarWatchPlayerVessel.Resolve();
                    // Resolved before the call: the resolver logs, and a dropped line runs no hole.
                    string otherName = Recording.ResolveLocalizedName(other.vesselName);
                    ParsekLog.VerboseRateLimited(Tag,
                        "overlap-" + other.persistentId,
                        $"Spawn overlaps with {otherName} " +
                        $"(pid={other.persistentId}{(isActive ? ", active vessel" : "")}) " +
                        $"via part '{part.partInfo?.name ?? "?"}' at {dist.ToString("F1", IC)}m");
                }
            }

            // Rate-limited summary: same key spans all walkback substeps so we get at most
            // one summary per second even when walkback is hammering this call.
            ParsekLog.VerboseRateLimited(Tag, "overlap-check-summary",
                $"OverlapBox summary: {totalHits} total hits, {nonPartHits} non-part (terrain/building), " +
                $"{filteredHits} filtered vessels, {(anyOverlap ? "BLOCKED by " + blockerName : "CLEAR")}");

            return (anyOverlap, closestDist, blockerName, blockerVessel);
        }

        // The Unity calls of CheckOverlapAgainstLoadedVessels, apart so that a headless test can patch that method.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Collider[] PartCollidersIn(Vector3 center, Vector3 halfExtents, Quaternion rotation)
            => Physics.OverlapBox(center, halfExtents, rotation, PartOverlapLayerMask, QueryTriggerInteraction.Ignore);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static Part PartOf(Collider hit) => FlightGlobals.GetPartUpwardsCached(hit.gameObject);

    }
}
