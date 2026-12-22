using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. Spike S4b: what is measured before and after a move.
    // Rows of parsek-spike/S4b/checks.csv; the fixed heights go to heights.csv.
    internal static class SpikeS4MoveChecks
    {
        private const string Id = SpikeS4Move.Id;
        private const int GridSize = 21;
        private const double GridHalfMetres = 2500.0;
        private const float RayLength = 6000f;

        internal struct Geo
        {
            internal double Lat, Lon, Alt;
        }

        /// <summary>The stock KSC as this process saw it, before any move.</summary>
        internal sealed class Baseline
        {
            internal Geo City, SpaceCenter;
            internal Quaternion CityRotationInPqs;
            internal readonly SortedDictionary<string, Geo> Spawns = new SortedDictionary<string, Geo>(StringComparer.Ordinal);
            internal readonly List<double> FixedHeights = new List<double>();
            internal readonly List<double> GridHeights = new List<double>();
            internal Vector3 CameraRelative;
            internal double CameraAboveGround;
            internal string FacilityIds, DestructibleIds, FacilityLevels, LaunchSites;
            internal int Buildings;
            internal int UpdatesPerFrame;
        }

        internal static Baseline Base;

        internal static Geo GeoOf(CelestialBody body, Vector3 world)
        {
            var g = new Geo();
            body.GetLatLonAlt(world, out g.Lat, out g.Lon, out g.Alt);
            return g;
        }

        internal static double HeightAt(PQS pqs, double lat, double lon)
            => pqs.GetSurfaceHeight(SpikeS4Math.Direction(lat, lon)) - pqs.radius;

        private static List<double> Heights(PQS pqs, List<double[]> points)
        {
            var h = new List<double>(points.Count);
            foreach (double[] p in points) h.Add(HeightAt(pqs, p[0], p[1]));
            return h;
        }

        private static List<double[]> StockGrid(double radius)
            => SpikeS4Math.Grid(SpikeS4Math.AnchorLatitude, SpikeS4Math.AnchorLongitude, GridHalfMetres, GridSize, radius);

        private static void WriteHeights(string label, List<double[]> points, List<double> heights)
        {
            using (var w = SpikeCsv.Open(Id, "heights", "session", "label", "point", "lat", "lon", "height_m", "bits"))
                for (int i = 0; i < points.Count; i++)
                    w.WriteRow(SpikeCheck.Session, label, i, points[i][0], points[i][1], heights[i],
                        BitConverter.DoubleToInt64Bits(heights[i]).ToString("X16"));
        }

        private static SortedDictionary<string, Geo> ReadSpawns(CelestialBody body)
        {
            var result = new SortedDictionary<string, Geo>(StringComparer.Ordinal);
            var setup = PSystemSetup.Instance;
            foreach (PSystemSetup.SpaceCenterFacility f in setup.SpaceCenterFacilityLaunchSites)
            {
                if (f == null || f.facilityTransform == null || f.spawnPoints == null) continue;
                foreach (var sp in f.spawnPoints)
                {
                    Transform t = f.facilityTransform.Find(sp.spawnTransformURL);
                    if (t != null) result[sp.name] = GeoOf(body, t.position);
                }
            }
            return result;
        }

        private static string Keys<T>(IDictionary<string, T> d)
        {
            var keys = new List<string>(d.Keys);
            keys.Sort(StringComparer.Ordinal);
            return string.Join("|", keys.ToArray());
        }

        private static string FacilityLevels()
        {
            var parts = new List<string>();
            foreach (var kv in ScenarioUpgradeableFacilities.protoUpgradeables)
                parts.Add(kv.Key + "=" + SpikeCheck.N(ScenarioUpgradeableFacilities.GetFacilityLevel(kv.Key)));
            parts.Sort(StringComparer.Ordinal);
            return string.Join("|", parts.ToArray());
        }

        private static string LaunchSiteNames()
        {
            var names = new List<string>();
            foreach (LaunchSite s in PSystemSetup.Instance.LaunchSites) names.Add(s.name);
            names.Sort(StringComparer.Ordinal);
            return string.Join("|", names.ToArray());
        }

        /// <summary>Captures the stock KSC. Null and a NOT-MEASURED row when it cannot.</summary>
        internal static Baseline CaptureBaseline()
        {
            SpikeS4Move.StockState s = SpikeS4Move.Capture();
            if (s == null || SpikeS4Move.Applied.Index != 0)
            {
                SpikeCheck.NotMeasured(Id, "stock", "s4b.baseline", s == null ? "KSC not found" : "the KSC is already moved");
                return null;
            }
            SpikeCheck.That(Id, "stock", "s4b.precondition", s.Problems.Count == 0,
                s.Problems.Count == 0 ? s.Decals.Count + " decal(s), city and SpaceCenter found" : string.Join("; ", s.Problems.ToArray()),
                "a PQSCity named KSC, an absolute decal, SpaceCenter under the city or the PQS");
            PQS pqs = s.Sphere;
            var b = new Baseline
            {
                City = GeoOf(s.Body, s.City.transform.position),
                SpaceCenter = GeoOf(s.Body, SpaceCenter.Instance.transform.position),
                CityRotationInPqs = Quaternion.Inverse(pqs.transform.rotation) * s.City.transform.rotation,
                FacilityIds = Keys(ScenarioUpgradeableFacilities.protoUpgradeables),
                DestructibleIds = Keys(ScenarioDestructibles.protoDestructibles),
                FacilityLevels = FacilityLevels(),
                LaunchSites = LaunchSiteNames(),
                Buildings = UnityEngine.Object.FindObjectsOfType<SpaceCenterBuilding>().Length,
                UpdatesPerFrame = SpikeS4Move.MaxCityUpdatesPerFrame,
            };
            foreach (var kv in ReadSpawns(s.Body)) b.Spawns[kv.Key] = kv.Value;
            List<double[]> fixedPoints = SpikeS4Math.FixedPoints(SpikeS4Move.Sites);
            b.FixedHeights.AddRange(Heights(pqs, fixedPoints));
            b.GridHeights.AddRange(Heights(pqs, StockGrid(s.Body.Radius)));
            WriteHeights("stock-baseline", fixedPoints, b.FixedHeights);
            SpaceCenterCamera2 cam = SpikeS4Move.FindCamera();
            if (cam != null)
            {
                b.CameraRelative = SpikeS4Move.CameraRelativeToCity(cam);
                b.CameraAboveGround = CameraAboveGround(cam, s);
            }
            Base = b;

            SpikeCheck.Info(Id, "stock", "s4b.stock-city", SpikeCheck.F("lat={0:F5} lon={1:F5} alt={2:F2}", b.City.Lat, b.City.Lon, b.City.Alt));
            SpikeCheck.Info(Id, "stock", "s4b.stock-ground", SpikeCheck.F("grid median={0:F2} m, min={1:F2}, max={2:F2}",
                SpikeS4Math.Median(b.GridHeights), Min(b.GridHeights), Max(b.GridHeights)),
                "half " + SpikeCheck.N(GridHalfMetres) + " m around the footprint centre");
            SpikeCheck.Info(Id, "stock", "s4b.stock-camera", SpikeCheck.F("offset={0} above ground={1:F1} m",
                SpikeS4Format.FormatValue(b.CameraRelative), b.CameraAboveGround));
            foreach (var kv in b.Spawns)
                SpikeCheck.Info(Id, "stock", "s4b.stock-spawn." + kv.Key, SpikeCheck.F("lat={0:F5} lon={1:F5} alt={2:F2}", kv.Value.Lat, kv.Value.Lon, kv.Value.Alt));
            foreach (SpikeSite site in SpikeS4Move.Sites) MeasureNaturalSite(pqs, site, s.Body.Radius);
            LogTerrainModsNearKsc(s);
            return b;
        }

        private static double Min(List<double> v) { double m = double.PositiveInfinity; foreach (double d in v) m = Math.Min(m, d); return m; }
        private static double Max(List<double> v) { double m = double.NegativeInfinity; foreach (double d in v) m = Math.Max(m, d); return m; }

        /// <summary>The untouched ground at a site: does the survey's height still fit?</summary>
        private static void MeasureNaturalSite(PQS pqs, SpikeSite site, double radius)
        {
            List<double> h = Heights(pqs, SpikeS4Math.Grid(site.Latitude, site.Longitude, 1500.0, GridSize, radius));
            double median = SpikeS4Math.Median(h);
            SpikeCheck.Limit(Id, site.Label, "s4b.site-height-fits", Math.Abs(median - site.GroundHeight), 50.0, " m",
                SpikeCheck.F("natural ground median={0:F1} min={1:F1} max={2:F1}, building level used={3:F1}", median, Min(h), Max(h), site.GroundHeight));
            SpikeCheck.That(Id, site.Label, "s4b.site-dry", Min(h) > 0.0, "lowest " + SpikeCheck.N(Min(h)) + " m", "> 0 m",
                "footprint of 3 x 3 km; the terrain blend reaches about 7.5 km");
        }

        // A terrain mod or surface object at the KSC that hangs outside the KSC city does not
        // move with it. The report must name them.
        private static void LogTerrainModsNearKsc(SpikeS4Move.StockState s)
        {
            int listed = 0;
            foreach (PQSSurfaceObject o in s.Sphere.GetComponentsInChildren<PQSSurfaceObject>(true))
            {
                if (o == s.City || o.transform.IsChildOf(s.City.transform)) continue;
                double d = Vector3.Distance(o.transform.position, s.City.transform.position);
                if (d > 20000.0) continue;
                listed++;
                SpikeCheck.Info(Id, "stock", "s4b.left-behind", o.GetType().Name + " " + o.name, SpikeCheck.F("{0:F0} m from the KSC, not moved", d));
            }
            if (listed == 0) SpikeCheck.Info(Id, "stock", "s4b.left-behind", "none", "no other surface object within 20 km");
            var order = new List<string>();
            foreach (PQSMod m in s.Sphere.GetComponentsInChildren<PQSMod>(true))
                if (!(m is PQSCity) && !(m is PQSCity2)) order.Add(m.order + ":" + m.GetType().Name + ":" + m.name);
            ParsekLog.Info(SpikeS4Move.Tag, "terrain mods: " + string.Join(" ", order.ToArray()));
        }

        private static double CameraAboveGround(SpaceCenterCamera2 cam, SpikeS4Move.StockState s)
        {
            Transform view = cam.GetCameraTransform();
            Geo g = GeoOf(s.Body, view != null ? view.position : cam.transform.position);
            return g.Alt - HeightAt(s.Sphere, g.Lat, g.Lon);
        }

        /// <summary>Every Space Center check for the state now applied. Runs a few frames after the scene is up.</summary>
        internal static IEnumerator CheckSpaceCenter()
        {
            float start = Time.realtimeSinceStartup;
            while (!SpikeS4Move.CameraMeasured && Time.realtimeSinceStartup - start < 20f) yield return null;
            // The terrain near the camera subdivides over the next seconds.
            yield return new WaitForSecondsRealtime(6f);

            SpikeS4Move.StockState s = SpikeS4Move.Stock;
            SpikeSite site = SpikeS4Move.Applied;
            string label = site.Label;
            Baseline b = Base;
            if (s == null || b == null)
            {
                SpikeCheck.NotMeasured(Id, label, "s4b.space-center", "no stock baseline in this process");
                InGameAssert.IsTrue(false, "run SpikeS4bBaseline first");
                yield break;
            }
            SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
            double dh = site.GroundHeight - SpikeS4Math.Stock.GroundHeight;
            double r = s.Body.Radius;

            SpikeCheck.That(Id, label, "s4b.applied", ReferenceEquals(SpikeS4Move.Wanted, site), "applied " + label,
                "wanted " + SpikeS4Move.Wanted.Label, SpikeS4Move.LastApplyReason);
            SpikeCheck.Limit(Id, label, "s4b.apply-time", SpikeS4Move.LastApplyMs, 2000.0, " ms", SpikeS4Move.LastApplyReason);

            Geo city = GeoOf(s.Body, s.City.transform.position);
            SpikeCheck.Limit(Id, label, "s4b.city-position", MovedGap(q, dh, b.City, city, r), 2.0, " m",
                SpikeCheck.F("lat={0:F5} lon={1:F5} alt={2:F2}", city.Lat, city.Lon, city.Alt));
            double[] qq = q.ToQuaternion();
            Quaternion want = new Quaternion((float)qq[0], (float)qq[1], (float)qq[2], (float)qq[3]) * b.CityRotationInPqs;
            Quaternion have = Quaternion.Inverse(s.Sphere.transform.rotation) * s.City.transform.rotation;
            SpikeCheck.Limit(Id, label, "s4b.city-heading", Quaternion.Angle(want, have), 0.1, " deg");

            var spawns = ReadSpawns(s.Body);
            foreach (var kv in b.Spawns)
            {
                if (!spawns.TryGetValue(kv.Key, out Geo now))
                {
                    SpikeCheck.NotMeasured(Id, label, "s4b.spawn-point." + kv.Key, "transform not found");
                    continue;
                }
                SpikeCheck.Limit(Id, label, "s4b.spawn-point." + kv.Key, MovedGap(q, dh, kv.Value, now, r), 5.0, " m",
                    SpikeCheck.F("lat={0:F5} lon={1:F5} alt={2:F2}", now.Lat, now.Lon, now.Alt));
            }
            SpikeCheck.Info(Id, label, "s4b.cache-staleness", SpikeCheck.F("spawn={0:F1} m spaceCenter={1:F1} m commNet={2:F1} m",
                SpikeS4Move.StaleSpawnMetres, SpikeS4Move.StaleSpaceCenterMetres, SpikeS4Move.StaleCommNetMetres),
                "error left in stock's caches at scene ready, before they are reread; over about 1 m means R2 needs the second reread");

            CheckRecoveryDistance(s, b, q, label, r);
            CheckGround(s, b, q, dh, label, r);
            CheckCamera(s, b, site, label);
            CheckIds(b, label);
            CheckBuildings(b, label);

            SpikeCheck.Limit(Id, label, "s4b.terrain-loops", SpikeS4Move.MaxCityUpdatesPerFrame, Math.Max(1, b.UpdatesPerFrame), "",
                "KSC terrain updates in one frame, against the stock visit");
            Vector3 toSun = (Sun.Instance.sun.position - s.City.transform.position).normalized;
            double sunDeg = 90.0 - Vector3.Angle(toSun, (s.City.transform.position - s.Body.position).normalized);
            SpikeCheck.Info(Id, label, "s4b.sun-elevation", SpikeCheck.N(sunDeg) + " deg", sunDeg > 0 ? "day" : "night");
            SpikeCheck.Info(Id, label, "s4b.parsek-pad", SpikeCheck.F("Parsek pad to real pad: {0:F0} m",
                spawns.TryGetValue("LaunchPad", out Geo pad)
                    ? SpikeS4Math.SurfaceDistance(pad.Lat, pad.Lon, HomeSpaceCenter.Current.PadLatitude, HomeSpaceCenter.Current.PadLongitude, r)
                    : double.NaN),
                "HomeSpaceCenter.Current still names the stock pad; R2-08 feeds it the site");
            SpikeCheck.That(Id, label, "s4b.no-exceptions", SpikeS4Move.ExceptionsSinceApply == 0,
                SpikeS4Move.ExceptionsSinceApply + " since the move", "0", FirstExceptions());

            if (site.Index == 0) CheckRestored(s, b, label);
            else CheckFarHeights(s, b, label);
        }

        internal static string FirstExceptions()
        {
            int n = SpikeS4Move.ExceptionsSinceApply;
            if (n <= 0 || SpikeS4Move.ExceptionTexts.Count == 0) return "";
            int from = Math.Max(0, SpikeS4Move.ExceptionTexts.Count - n);
            return string.Join(" || ", SpikeS4Move.ExceptionTexts.GetRange(from, Math.Min(3, SpikeS4Move.ExceptionTexts.Count - from)).ToArray());
        }

        /// <summary>Distance in metres between where a stock point should be after the move and where it is.</summary>
        internal static double MovedGap(SpikeMat3 q, double dh, Geo stock, Geo now, double radius)
        {
            SpikeS4Math.MovePoint(q, stock.Lat, stock.Lon, out double lat, out double lon);
            double along = SpikeS4Math.SurfaceDistance(lat, lon, now.Lat, now.Lon, radius);
            double up = now.Alt - (stock.Alt + dh);
            return Math.Sqrt(along * along + up * up);
        }

        private static void CheckRecoveryDistance(SpikeS4Move.StockState s, Baseline b, SpikeMat3 q, string label, double r)
        {
            SpaceCenter sc = SpaceCenter.Instance;
            SpikeS4Math.MovePoint(q, b.SpaceCenter.Lat, b.SpaceCenter.Lon, out double lat, out double lon);
            SpikeCheck.Limit(Id, label, "s4b.recovery-origin", SpikeS4Math.SurfaceDistance(lat, lon, sc.Latitude, sc.Longitude, r), 5.0, " m",
                "SpaceCenter.Latitude / Longitude, which stock measures the recovery distance from");
            // 1 km east of the pad: the plan's off-pad recovery, by stock's own distance call.
            if (!b.Spawns.TryGetValue("LaunchPad", out Geo pad)) return;
            double lon1 = pad.Lon + 1000.0 * 180.0 / (Math.PI * r);
            SpikeS4Math.MovePoint(q, pad.Lat, lon1, out double la, out double lo);
            double moved = SpikeS4Math.RecoveryFactor(sc.GreatCircleDistance(s.Body.GetRelSurfaceNVector(la, lo)), r);
            double stock = SpikeS4Math.RecoveryFactor(SpikeS4Math.SurfaceDistance(pad.Lat, lon1, b.SpaceCenter.Lat, b.SpaceCenter.Lon, r), r);
            SpikeCheck.Limit(Id, label, "s4b.recovery-1km", 100.0 * Math.Abs(moved - stock) / stock, 1.0, " %",
                SpikeCheck.F("factor {0:F4}, stock {1:F4}", moved, stock));
        }

        private static void CheckGround(SpikeS4Move.StockState s, Baseline b, SpikeMat3 q, double dh, string label, double r)
        {
            List<double[]> grid = StockGrid(r);
            double worst = 0.0;
            for (int i = 0; i < grid.Count; i++)
            {
                SpikeS4Math.MovePoint(q, grid[i][0], grid[i][1], out double la, out double lo);
                worst = Math.Max(worst, Math.Abs(HeightAt(s.Sphere, la, lo) - dh - b.GridHeights[i]));
            }
            SpikeCheck.Limit(Id, label, "s4b.ground-shape", worst, 0.5, " m",
                "worst of 441 points over 5 x 5 km: ground under the moved KSC against the stock ground, height difference taken out");

            // The mesh the wheels would touch, not the formula.
            Vector3 up = (s.City.transform.position - s.Body.position).normalized;
            Vector3 from = s.City.transform.position + up * 2000f;
            if (Physics.Raycast(from, -up, out RaycastHit hit, RayLength, 1 << 15))
            {
                Geo g = GeoOf(s.Body, hit.point);
                SpikeCheck.Info(Id, label, "s4b.solid-at-centre", SpikeCheck.F("{0} at alt {1:F2} m, terrain formula {2:F2} m",
                    hit.collider.name, g.Alt, HeightAt(s.Sphere, g.Lat, g.Lon)));
            }
            else SpikeCheck.Info(Id, label, "s4b.solid-at-centre", "no layer 15 collider below the KSC origin", "terrain colliders may be off at the Space Center");
        }

        private static void CheckCamera(SpikeS4Move.StockState s, Baseline b, SpikeSite site, string label)
        {
            SpaceCenterCamera2 cam = SpikeS4Move.FindCamera();
            if (cam == null || !SpikeS4Move.CameraMeasured)
            {
                SpikeCheck.NotMeasured(Id, label, "s4b.camera", "no SpaceCenterCamera2");
                return;
            }
            double before = Vector3.Distance(SpikeS4Move.CameraBeforeFix, b.CameraRelative);
            double after = Vector3.Distance(SpikeS4Move.CameraRelativeToCity(cam), b.CameraRelative);
            if (site.Index != 0)
                SpikeCheck.Info(Id, label, "s4b.camera-unfixed", SpikeCheck.N(before) + " m from the stock pose",
                    "stock adds the ground height above the sea to the camera height; near "
                    + SpikeCheck.N(site.GroundHeight - SpikeS4Math.Stock.GroundHeight) + " m confirms the cause");
            SpikeCheck.Limit(Id, label, "s4b.camera", after, 200.0, " m", "from the stock pose, relative to the KSC"
                + (SpikeS4Move.CameraFixApplied ? ", with altitudeInitial lowered by the height difference" : ""));
            double above = CameraAboveGround(cam, s);
            SpikeCheck.That(Id, label, "s4b.camera-above-ground", above > 5.0, SpikeCheck.N(above) + " m", "> 5 m",
                "stock " + SpikeCheck.N(b.CameraAboveGround) + " m");
        }

        private static void CheckIds(Baseline b, string label)
        {
            string ids = Keys(ScenarioUpgradeableFacilities.protoUpgradeables), d = Keys(ScenarioDestructibles.protoDestructibles);
            // A flight registers buildings the Space Center never loaded; only a new id that
            // appears once the KSC has moved is news.
            if (!SpikeS4Move.EverMoved) { b.FacilityIds = ids; b.DestructibleIds = d; }
            SpikeCheck.That(Id, label, "s4b.save-ids", ids == b.FacilityIds && d == b.DestructibleIds,
                ScenarioUpgradeableFacilities.protoUpgradeables.Count + " facilities, " + ScenarioDestructibles.protoDestructibles.Count + " destructibles",
                "the same ids as before the move", "these ids are the keys in the career save");
            string levels = FacilityLevels();
            SpikeCheck.That(Id, label, "s4b.facility-levels", levels == b.FacilityLevels, levels, "unchanged");
            SpikeCheck.That(Id, label, "s4b.launch-sites", LaunchSiteNames() == b.LaunchSites, LaunchSiteNames(), "unchanged");
        }

        /// <summary>Is every building where the mouse ray would find it? One ray straight down per building.</summary>
        private static void CheckBuildings(Baseline b, string label)
        {
            SpaceCenterBuilding[] buildings = UnityEngine.Object.FindObjectsOfType<SpaceCenterBuilding>();
            var bad = new List<string>();
            int clickable = 0;
            foreach (SpaceCenterBuilding building in buildings)
            {
                if (building.Facility == null) { bad.Add(building.facilityName + ":no facility"); continue; }
                bool found = false;
                foreach (SpaceCenterBuildingCollider c in building.BuildingTransform.GetComponentsInChildren<SpaceCenterBuildingCollider>())
                {
                    Collider col = c.GetComponent<Collider>();
                    if (col == null || !col.enabled) continue;
                    Vector3 up = (col.bounds.center - SpikeS4Move.Stock.Body.position).normalized;
                    foreach (RaycastHit hit in Physics.RaycastAll(col.bounds.center + up * 1000f, -up, 2000f))
                        if (hit.collider == col) { found = true; break; }
                    if (found) break;
                }
                if (found) clickable++;
                else bad.Add(building.facilityName + ":no collider hit");
            }
            SpikeCheck.That(Id, label, "s4b.buildings", bad.Count == 0 && buildings.Length == b.Buildings,
                clickable + " of " + buildings.Length + " answer a ray", b.Buildings + " as before the move",
                bad.Count == 0 ? "" : string.Join(" ", bad.ToArray()));
        }

        private static void CheckRestored(SpikeS4Move.StockState s, Baseline b, string label)
        {
            List<double[]> points = SpikeS4Math.FixedPoints(SpikeS4Move.Sites);
            List<double> now = Heights(s.Sphere, points);
            WriteHeights("after-restore", points, now);
            int diff = SpikeCheck.CountBitDifferences(b.FixedHeights, now, out double gap);
            SpikeCheck.That(Id, label, "s4b.restore-heights", diff == 0, diff + " of " + points.Count + " differ, largest " + SpikeCheck.N(gap, "R") + " m",
                "0 of 20 differ, bit for bit");
            List<double> grid = Heights(s.Sphere, StockGrid(s.Body.Radius));
            int gridDiff = SpikeCheck.CountBitDifferences(b.GridHeights, grid, out double gridGap);
            SpikeCheck.That(Id, label, "s4b.restore-ground", gridDiff == 0, gridDiff + " of " + grid.Count + " differ, largest " + SpikeCheck.N(gridGap, "R") + " m",
                "0 differ, bit for bit");
            bool same = s.City.repositionRadial.Equals(s.Radial) && s.City.repositionRadiusOffset.Equals(s.RadiusOffset)
                        && s.City.reorientFinalAngle.Equals(s.FinalAngle);
            foreach (SpikeS4Move.DecalState d in s.Decals)
                same &= d.Mod.position.Equals(d.Position) && d.Mod.angle.Equals(d.Angle) && d.Mod.absoluteOffset.Equals(d.AbsoluteOffset);
            SpikeCheck.That(Id, label, "s4b.restore-fields", same, same ? "equal" : "changed", "every authored field equal");
        }

        private static void CheckFarHeights(SpikeS4Move.StockState s, Baseline b, string label)
        {
            List<double[]> points = SpikeS4Math.FixedPoints(SpikeS4Move.Sites);
            List<double> now = Heights(s.Sphere, points);
            WriteHeights("moved-" + label, points, now);
            int from = points.Count - 4;
            int diff = SpikeCheck.CountBitDifferences(b.FixedHeights.GetRange(from, 4), now.GetRange(from, 4), out double gap);
            SpikeCheck.That(Id, label, "s4b.far-ground-untouched", diff == 0, diff + " of 4 differ, largest " + SpikeCheck.N(gap) + " m",
                "0 of 4 points far from every site differ");
        }

        // ---- flight ----

        // A revert or quickload can leave FlightDriver's name empty; the vessel keeps its own.
        private static string SpawnNameOf(Vessel v)
        {
            foreach (string n in new[] { FlightDriver.LaunchSiteName, v != null ? v.launchedFrom : null, v != null ? v.landedAt : null })
                if (!string.IsNullOrEmpty(n) && Base != null && Base.Spawns.ContainsKey(n)) return n;
            return FlightDriver.LaunchSiteName ?? "";
        }

        /// <summary>After a launch: on the spawn point, and still whole after <paramref name="seconds"/>.</summary>
        internal static IEnumerator CheckSpawn(float seconds)
        {
            SpikeSite site = SpikeS4Move.Applied;
            Vessel v = FlightGlobals.ActiveVessel;
            string label = site.Label, siteName = SpawnNameOf(v);
            string where = siteName.Length == 0 ? "unknown" : siteName;
            if (v == null || Base == null)
            {
                SpikeCheck.NotMeasured(Id, label, "s4b.launch." + where, v == null ? "no active vessel" : "no stock baseline in this process");
                InGameAssert.IsTrue(false, "nothing to measure");
                yield break;
            }
            float start = Time.realtimeSinceStartup;
            while ((v.packed || !v.loaded) && Time.realtimeSinceStartup - start < 30f) yield return null;
            int parts = v.parts.Count;
            double r = v.mainBody.Radius;
            if (Base.Spawns.TryGetValue(siteName, out Geo stock))
            {
                SpikeMat3 q = SpikeS4Math.SiteRotation(SpikeS4Math.Stock, site);
                SpikeS4Math.MovePoint(q, stock.Lat, stock.Lon, out double la, out double lo);
                double com = SpikeS4Math.SurfaceDistance(la, lo, v.latitude, v.longitude, r);
                Geo root = GeoOf(v.mainBody, v.rootPart.transform.position);
                double rootGap = SpikeS4Math.SurfaceDistance(la, lo, root.Lat, root.Lon, r);
                double dh = site.GroundHeight - SpikeS4Math.Stock.GroundHeight;
                SpikeCheck.Limit(Id, label, "s4b.launch-position." + where, Math.Min(com, rootGap), 5.0, " m",
                    SpikeCheck.F("vessel lat={0:F5} lon={1:F5}, {2:F2} m above the moved spawn point", v.latitude, v.longitude, root.Alt - stock.Alt - dh));
            }
            else SpikeCheck.NotMeasured(Id, label, "s4b.launch-position." + where, "no stock spawn point of that name");

            Vector3d from = v.mainBody.GetRelSurfaceNVector(v.latitude, v.longitude);
            double fromAlt = v.altitude, maxSpeed = 0.0;
            start = Time.realtimeSinceStartup;
            bool lost = false;
            while (Time.realtimeSinceStartup - start < seconds)
            {
                if (v == null || v.state == Vessel.State.DEAD) { lost = true; break; }
                maxSpeed = Math.Max(maxSpeed, v.srfSpeed);
                yield return null;
            }
            if (lost)
            {
                SpikeCheck.That(Id, label, "s4b.launch-intact." + where, false, "vessel destroyed", "whole after " + SpikeCheck.N(seconds) + " s");
                yield break;
            }
            Vector3d to = v.mainBody.GetRelSurfaceNVector(v.latitude, v.longitude);
            double drift = SpikeS4Math.Length(to - from) * r;
            SpikeCheck.That(Id, label, "s4b.launch-intact." + where,
                v.parts.Count == parts && v.LandedOrSplashed && drift < 5.0 && Math.Abs(v.altitude - fromAlt) < 5.0,
                SpikeCheck.F("parts {0} of {1}, moved {2:F2} m, height change {3:F2} m, top speed {4:F2} m/s, {5}", v.parts.Count, parts, drift,
                    v.altitude - fromAlt, maxSpeed, v.situation),
                "same parts, landed, under 5 m, after " + SpikeCheck.N(seconds) + " s");
            SpikeCheck.Info(Id, label, "s4b.launch-landed-at." + where, "'" + v.landedAt + "'", "stock pays full recovery value by this name");
            SpikeCheck.That(Id, label, "s4b.launch-no-exceptions." + where, SpikeS4Move.ExceptionsSinceApply == 0,
                SpikeS4Move.ExceptionsSinceApply + " since the move", "0", FirstExceptions());
        }

        // ---- the click itself ----

        /// <summary>
        /// Calls the pad's and the runway's own left-click handler and waits for the launch
        /// dialog event. The four windows with a seam verb (R and D, astronauts, mission control,
        /// administration) are opened by the lane, and the two editors by its launches.
        /// </summary>
        internal static IEnumerator ClickLaunchFacilities()
        {
            string label = SpikeS4Move.Applied.Label;
            int spawned = 0;
            EventData<GameEvents.VesselSpawnInfo>.OnEvent onSpawn = _ => spawned++;
            GameEvents.onGUILaunchScreenSpawn.Add(onSpawn);
            try
            {
                foreach (SpaceCenterBuilding building in UnityEngine.Object.FindObjectsOfType<SpaceCenterBuilding>())
                {
                    if (building.facilityName != "LaunchPad" && building.facilityName != "Runway") continue;
                    int before = spawned;
                    string error = "";
                    try { building.OnLeftClick(); }
                    catch (Exception ex) { error = ex.ToString(); }
                    yield return new WaitForSecondsRealtime(2f);
                    SpikeCheck.That(Id, label, "s4b.click." + building.facilityName, spawned > before && error.Length == 0,
                        spawned > before ? "launch dialog opened" : "no launch dialog", "opens", error);
                    GameEvents.onGUILaunchScreenDespawn.Fire();
                    yield return new WaitForSecondsRealtime(1f);
                }
            }
            finally { GameEvents.onGUILaunchScreenSpawn.Remove(onSpawn); }
        }
    }
}
