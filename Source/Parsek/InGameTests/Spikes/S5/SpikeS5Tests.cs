using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Profiling;

namespace Parsek.InGameTests.Spikes
{
    /// <summary>
    /// S5 entry points, one category per lane step. Each skips unless PARSEK_SPIKE names S5.
    /// The Space Center builds the copies; they hang under the Kerbin PQS, which outlives scene
    /// changes, so the flight categories find them.
    /// </summary>
    public class SpikeS5Tests
    {
        private const string Id = SpikeS5Scenery.Id;

        private static void Armed()
        {
            if (!SpikeHost.IsArmed(Id)) InGameAssert.Skip("PARSEK_SPIKE does not name S5");
        }

        private static SpikeS5Scenery.Copy FirstCopy()
        {
            InGameAssert.IsTrue(SpikeS5Scenery.Copies.Count > 0 && SpikeS5Scenery.Copies[0].Root != null,
                "no copy in this process: run SpikeS5Clone at the Space Center first");
            return SpikeS5Scenery.Copies[0];
        }

        // ---- Space Center: build, cost, inertness, heights ----

        private static List<double> fixedBefore;

        [InGameTest(Category = "SpikeS5Clone", Scene = GameScenes.SPACECENTER,
            Description = "Spike S5: three KSC copies, their build time and memory, and what stock sees of them")]
        public IEnumerator MeasureClone()
        {
            Armed();
            yield return new WaitForSecondsRealtime(6f);
            SpikeS4Move.StockState s = SpikeS4Move.Capture();
            InGameAssert.IsTrue(s != null, "KSC not found");
            SpikeCheck.That(Id, "copies", "s5.precondition", s.Problems.Count == 0,
                s.Problems.Count == 0 ? "ok" : string.Join("; ", s.Problems.ToArray()), "a KSC city with an absolute decal");
            List<double[]> points = SpikeS4Math.FixedPoints(SpikeS4Move.Sites);
            fixedBefore = Heights(s.Sphere, points);
            Counts before = Count();
            GC.Collect();
            long unityBefore = Profiler.GetTotalAllocatedMemoryLong(), gcBefore = GC.GetTotalMemory(true);
            long processBefore = WorkingSet();

            SpikeS5Scenery.Build(SpikeS4Move.Sites);
            SpikeCheck.Limit(Id, "copies", "s5.clone-time", SpikeS5Scenery.CloneMs, 3000.0, " ms",
                SpikeS5Scenery.Copies.Count + " copies; the terrain restart after them took " + SpikeCheck.N(SpikeS5Scenery.TerrainMs) + " ms");
            yield return new WaitForSecondsRealtime(5f);
            GC.Collect();
            double unityMb = (Profiler.GetTotalAllocatedMemoryLong() - unityBefore) / 1048576.0;
            double gcMb = (GC.GetTotalMemory(true) - gcBefore) / 1048576.0;
            double processMb = (WorkingSet() - processBefore) / 1048576.0;
            SpikeCheck.Limit(Id, "copies", "s5.clone-memory", unityMb + Math.Max(0.0, gcMb), 150.0, " MB",
                SpikeCheck.F("Unity {0:F1} MB, scripts {1:F1} MB; whole process {2:F1} MB, which also moves by itself", unityMb, gcMb, processMb));

            foreach (SpikeS5Scenery.Copy c in SpikeS5Scenery.Copies)
            {
                SpikeCheck.That(Id, c.Site.Label, "s5.copy-inert", c.Leftover == 0, c.Leftover + " scripts left", "0",
                    SpikeCheck.F("{0} renderers, {1} solid colliders, {2} triangles, {3} components removed, {4} buildings raised to the top level",
                        c.Renderers, c.Colliders, c.Triangles, c.Removed, c.Upgraded));
                SpikeCheck.That(Id, c.Site.Label, "s5.copy-has-shape", c.Renderers > 20 && c.Colliders > 20,
                    c.Renderers + " renderers, " + c.Colliders + " colliders", "more than 20 of each");
            }
            Counts after = Count();
            SpikeCheck.That(Id, "copies", "s5.stock-registries", after.Equals(before), after.ToString(), before.ToString(),
                "objects of each stock KSC type, facility ids and launch sites before and after");

            List<double> now = Heights(s.Sphere, points);
            int from = points.Count - 4;
            int farDiff = SpikeCheck.CountBitDifferences(fixedBefore.GetRange(from, 4), now.GetRange(from, 4), out double farGap);
            SpikeCheck.That(Id, "copies", "s5.far-ground-untouched", farDiff == 0, farDiff + " of 4 differ, largest " + SpikeCheck.N(farGap) + " m", "0 differ");
            int kscDiff = SpikeCheck.CountBitDifferences(fixedBefore.GetRange(0, 5), now.GetRange(0, 5), out double kscGap);
            SpikeCheck.That(Id, "copies", "s5.stock-ksc-ground-untouched", kscDiff == 0, kscDiff + " of 5 differ, largest " + SpikeCheck.N(kscGap) + " m", "0 differ",
                "a site nearly opposite the stock KSC could reach it through the decal's mirror patch");
            CheckMirrorPatch(s.Sphere);
        }

        // OnVertexBuildHeight tests the sideways offset only, so a height query on the far side
        // of the planet passes it too. Terrain quads are filtered earlier (OnQuadPreBuild) and
        // are right; the formula every altitude reading uses is not.
        private static void CheckMirrorPatch(PQS pqs)
        {
            foreach (SpikeSite site in SpikeS4Move.Sites)
            {
                double lat = -site.Latitude, lon = SpikeS4Math.WrapLon(site.Longitude + 180.0);
                double here = SpikeS4MoveChecks.HeightAt(pqs, lat, lon);
                bool mirrored = Math.Abs(here - site.GroundHeight) < 15.0;
                SpikeCheck.Info(Id, site.Label, "s5.mirror-patch", SpikeCheck.F("height {0:F1} m at lat {1:F3} lon {2:F3}", here, lat, lon),
                    mirrored ? "the copy's ground also answers height queries on the opposite side of Kerbin" : "no mirror patch seen");
            }
        }

        private static List<double> Heights(PQS pqs, List<double[]> points)
        {
            var h = new List<double>(points.Count);
            foreach (double[] p in points) h.Add(SpikeS4MoveChecks.HeightAt(pqs, p[0], p[1]));
            return h;
        }

        private static long WorkingSet()
        {
            using (Process p = Process.GetCurrentProcess()) return p.WorkingSet64;
        }

        private struct Counts
        {
            private int upgradeables, destructibles, centers, homes, cities, clickables, protoUp, protoDes, launchSites;

            internal static Counts Read() => new Counts
            {
                upgradeables = Live<Upgradeables.UpgradeableObject>(),
                destructibles = Live<DestructibleBuilding>(),
                centers = Live<SpaceCenter>(),
                homes = Live<CommNet.CommNetHome>(),
                cities = Live<PQSCity>(),
                clickables = Live<SpaceCenterBuildingCollider>(),
                protoUp = ScenarioUpgradeableFacilities.protoUpgradeables.Count,
                protoDes = ScenarioDestructibles.protoDestructibles.Count,
                launchSites = PSystemSetup.Instance.LaunchSites.Count,
            };

            private static int Live<T>() where T : UnityEngine.Object => UnityEngine.Object.FindObjectsOfType<T>().Length;

            public override string ToString() => SpikeCheck.F(
                "upgradeable={0} destructible={1} spaceCenter={2} commNetHome={3} city={4} clickable={5} facilityIds={6} destructibleIds={7} launchSites={8}",
                upgradeables, destructibles, centers, homes, cities, clickables, protoUp, protoDes, launchSites);
        }

        private static Counts Count() => Counts.Read();

        [InGameTest(Category = "SpikeS5Heights", Scene = GameScenes.SPACECENTER,
            Description = "Spike S5: ground height at 50 points per site with the copies' decals in place, to heights.csv")]
        public IEnumerator HeightProbe()
        {
            Armed();
            FirstCopy();
            yield return new WaitForSecondsRealtime(2f);
            SpikeS4Move.StockState s = SpikeS4Move.Stock;
            var all = new List<double>();
            using (var w = SpikeCsv.Open(Id, "heights", "session", "label", "point", "lat", "lon", "height_m", "bits"))
                foreach (SpikeSite site in SpikeS4Move.Sites)
                {
                    List<double[]> points = SpikeS5Policy.HeightPoints(site, s.Body.Radius);
                    List<double> h = Heights(s.Sphere, points);
                    for (int i = 0; i < h.Count; i++)
                        w.WriteRow(SpikeCheck.Session, site.Label, i, points[i][0], points[i][1], h[i],
                            BitConverter.DoubleToInt64Bits(h[i]).ToString("X16"));
                    all.AddRange(h);
                    // The centre of the 7 x 7 grid is the flat ground under the copy.
                    SpikeCheck.Limit(Id, site.Label, "s5.ground-level", Math.Abs(h[24] - site.GroundHeight), 5.0, " m",
                        SpikeCheck.F("ground at the centre {0:F2} m, wanted {1:F1}", h[24], site.GroundHeight));
                }
            SpikeCheck.Info(Id, "copies", "s5.height-digest", SpikeS5Policy.Digest(all),
                all.Count + " heights; the same digest in a second process is the pass");
        }

        [InGameTest(Category = "SpikeS5Remove", Scene = GameScenes.SPACECENTER,
            Description = "Spike S5: removes the copies and compares the ground with the ground before them")]
        public IEnumerator RemoveCopies()
        {
            Armed();
            FirstCopy();
            SpikeS4Move.StockState s = SpikeS4Move.Stock;
            SpikeS5Scenery.DestroyAll();
            yield return new WaitForSecondsRealtime(4f);
            List<double> now = Heights(s.Sphere, SpikeS4Math.FixedPoints(SpikeS4Move.Sites));
            int diff = SpikeCheck.CountBitDifferences(fixedBefore, now, out double gap);
            SpikeCheck.That(Id, "copies", "s5.remove-restores-ground", diff == 0, diff + " of 20 differ, largest " + SpikeCheck.N(gap) + " m", "0 of 20 differ, bit for bit");
        }

        // ---- flight ----

        private static Transform StockTransform(string facility, string spawnPoint)
        {
            foreach (PSystemSetup.SpaceCenterFacility f in PSystemSetup.Instance.SpaceCenterFacilities)
            {
                if (f == null || f.facilityTransform == null || f.name != facility) continue;
                if (spawnPoint == null) return f.facilityTransform;
                foreach (var sp in f.spawnPoints)
                    if (sp.name == spawnPoint) return f.facilityTransform.Find(sp.spawnTransformURL);
            }
            return null;
        }

        private static IEnumerator WaitSettledVessel()
        {
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 60f)
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v != null && v.loaded && !v.packed) yield break;
                yield return null;
            }
        }

        /// <summary>Stock's own Set Position cheat: the active vessel, this far above a world point.</summary>
        private static void PutAbove(Vector3 worldPoint, double metres)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            CelestialBody body = SpikeS4Move.Stock.Body;
            body.GetLatLonAlt(worldPoint, out double lat, out double lon, out double alt);
            // The call adds its own terrain height, so take that out again. Its two-argument
            // height query is the one GetSurfaceHeight answers here.
            double terrain = body.pqsController.GetSurfaceHeight(body.GetRelSurfaceNVector(lat, lon)) - body.Radius;
            FlightGlobals.fetch.SetVesselPosition(body.flightGlobalsIndex, lat, lon, Math.Max(0.5, alt + metres - terrain), 0.0, 90.0, true);
            ParsekLog.Info(SpikeS5Scenery.Tag, SpikeCheck.F("vessel {0} put at lat={1:F5} lon={2:F5} alt={3:F1} (terrain {4:F1})",
                v.vesselName, lat, lon, alt + metres, terrain));
        }

        private static string LandedAt(Vessel v) => v != null ? v.landedAt ?? "" : "";

        [InGameTest(Category = "SpikeS5Land", Scene = GameScenes.FLIGHT,
            Description = "Spike S5: the vessel stands on the copy's launch pad and is not at the KSC")]
        public IEnumerator LandOnCopy()
        {
            Armed();
            SpikeS5Scenery.Copy copy = FirstCopy();
            yield return WaitSettledVessel();
            Vessel v = FlightGlobals.ActiveVessel;
            Transform stockPad = StockTransform("LaunchPad", "LaunchPad");
            InGameAssert.IsTrue(v != null && stockPad != null, "no vessel or no stock pad spawn point");
            string stockName = LandedAt(v);
            double sit = v.altitude - SpikeS4MoveChecks.GeoOf(v.mainBody, stockPad.position).Alt;
            SpikeCheck.That(Id, "stock", "s5.landed-at-control", SpikeS5Policy.IsKscName(stockName), "'" + stockName + "'", "a KSC name on the real pad");
            Transform pad = SpikeS5Scenery.Counterpart(copy, stockPad);
            if (pad == null)
            {
                SpikeCheck.NotMeasured(Id, copy.Site.Label, "s5.landed-at", "the copy has no pad spawn transform at the stock path");
                InGameAssert.IsTrue(false, "copy pad not found");
                yield break;
            }
            int parts = v.parts.Count;
            PutAbove(pad.position, sit + 1.0);
            yield return new WaitForSecondsRealtime(3f);
            yield return WaitSettledVessel();
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 45f && v != null && !(v.LandedOrSplashed && v.srfSpeed < 0.3)) yield return null;
            yield return new WaitForSecondsRealtime(5f);
            if (v == null || v.state == Vessel.State.DEAD)
            {
                SpikeCheck.That(Id, copy.Site.Label, "s5.copy-solid", false, "vessel destroyed while landing on the copy pad", "stands on it");
                yield break;
            }
            Vector3 up = (v.CoM - v.mainBody.position).normalized;
            string under = "nothing";
            bool onCopy = false;
            foreach (RaycastHit hit in Physics.RaycastAll(v.CoM + up * 2f, -up, 200f, 1 << 15))
                if (hit.collider.transform.IsChildOf(copy.Root.transform)) { onCopy = true; under = hit.collider.name; break; }
            double overPad = v.altitude - SpikeS4MoveChecks.GeoOf(v.mainBody, pad.position).Alt - sit;
            SpikeCheck.That(Id, copy.Site.Label, "s5.copy-solid", v.LandedOrSplashed && onCopy && Math.Abs(overPad) < 3.0 && v.parts.Count == parts,
                SpikeCheck.F("{0}, collider below: {1}, {2:F2} m from the pad height, parts {3} of {4}", v.situation, under, overPad, v.parts.Count, parts),
                "landed on the copy's pad, whole");
            SpikeCheck.That(Id, copy.Site.Label, "s5.landed-at", !SpikeS5Policy.IsKscName(LandedAt(v)), "'" + LandedAt(v) + "'", "no KSC name",
                "biome " + ScienceUtil.GetExperimentBiome(v.mainBody, v.latitude, v.longitude));
            SpikeCheck.Info(Id, copy.Site.Label, "s5.recovery-here", SpikeCheck.F("factor {0:F3}", SpikeS4Math.RecoveryFactor(
                SpaceCenter.Instance.GreatCircleDistance(v.mainBody.GetRelSurfaceNVector(v.latitude, v.longitude)), v.mainBody.Radius)),
                "recovery value on a copy, by distance to the working KSC");
            Vector3 ground = copy.Root.transform.position + up * 500f;
            foreach (RaycastHit hit in Physics.RaycastAll(ground, -up, 3000f, 1 << 15))
                if (hit.collider.GetComponentInParent<PQ>() != null)
                {
                    SpikeS4MoveChecks.Geo g = SpikeS4MoveChecks.GeoOf(v.mainBody, hit.point);
                    SpikeCheck.Limit(Id, copy.Site.Label, "s5.terrain-mesh", Math.Abs(g.Alt - SpikeS4MoveChecks.HeightAt(SpikeS4Move.Stock.Sphere, g.Lat, g.Lon)), 1.0, " m",
                        "the solid terrain against the height formula under the copy");
                    break;
                }
            for (int i = 0; i < 4; i++)
            {
                FlightCamera.CamHdg = i * Mathf.PI / 2f;
                FlightCamera.CamPitch = 0.25f;
                FlightCamera.fetch.SetDistance(120f);
                yield return new WaitForSecondsRealtime(1.5f);
                yield return SpikeShot.Take(Id, "s5-copy-pad-" + i);
            }
        }

        [InGameTest(Category = "SpikeS5Frame", Scene = GameScenes.FLIGHT,
            Description = "Spike S5: frame time in front of a copy, copies hidden against shown, at the run's and at the top quality")]
        public IEnumerator FrameCost()
        {
            Armed();
            SpikeS5Scenery.Copy copy = FirstCopy();
            yield return WaitSettledVessel();
            Transform stockPad = StockTransform("LaunchPad", "LaunchPad");
            Transform pad = SpikeS5Scenery.Counterpart(copy, stockPad);
            InGameAssert.IsTrue(pad != null, "copy pad not found");
            PutAbove(pad.position, 30.0);
            yield return new WaitForSecondsRealtime(3f);
            yield return WaitSettledVessel();
            // Let the terrain finish subdividing: it is the largest moving cost after a jump.
            yield return new WaitForSecondsRealtime(15f);

            int bestVisible = -1;
            float bestHeading = 0f;
            FlightCamera.CamPitch = 0.2f;
            FlightCamera.fetch.SetDistance(150f);
            for (int i = 0; i < 8; i++)
            {
                FlightCamera.CamHdg = i * Mathf.PI / 4f;
                yield return new WaitForSecondsRealtime(1f);
                int visible = Visible(copy);
                if (visible > bestVisible) { bestVisible = visible; bestHeading = FlightCamera.CamHdg; }
            }
            FlightCamera.CamHdg = bestHeading;
            yield return new WaitForSecondsRealtime(1f);
            SpikeCheck.That(Id, copy.Site.Label, "s5.copy-in-view", bestVisible > 20, bestVisible + " of " + copy.Renderers + " renderers in view", "more than 20");
            yield return SpikeShot.Take(Id, "s5-frame-view");

            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate, quality = QualitySettings.GetQualityLevel();
            try
            {
                yield return MeasureFrames(copy, "run-quality");
                QualitySettings.SetQualityLevel(QualitySettings.names.Length - 1, true);
                yield return new WaitForSecondsRealtime(8f);
                yield return MeasureFrames(copy, "top-quality");
                yield return SpikeShot.Take(Id, "s5-frame-view-top");
            }
            finally
            {
                QualitySettings.SetQualityLevel(quality, true);
                QualitySettings.vSyncCount = vsync;
                Application.targetFrameRate = cap;
                SpikeS5Scenery.SetShown(true);
            }
        }

        private static int Visible(SpikeS5Scenery.Copy copy)
        {
            int n = 0;
            foreach (MeshRenderer r in copy.Root.GetComponentsInChildren<MeshRenderer>()) if (r.isVisible) n++;
            return n;
        }

        // Hidden and shown alternate, so a slow drift (terrain, heat, another program) lands on
        // both. The frame cap must be off: at 60 fps every frame reads 16.7 ms and the copies free.
        private static IEnumerator MeasureFrames(SpikeS5Scenery.Copy copy, string label)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var hidden = new List<double>();
            var shown = new List<double>();
            bool[] order = { false, true, true, false, false, true, true, false };
            using (var w = SpikeCsv.Open(Id, "frames", "session", "label", "block", "shown", "frame", "ms"))
                for (int b = 0; b < order.Length; b++)
                {
                    SpikeS5Scenery.SetShown(order[b]);
                    for (int i = 0; i < 40; i++) yield return null;
                    var block = new List<double>(300);
                    for (int i = 0; i < 300; i++)
                    {
                        yield return null;
                        block.Add(Time.unscaledDeltaTime * 1000.0);
                    }
                    for (int i = 0; i < block.Count; i++) w.WriteRow(SpikeCheck.Session, label, b, order[b], i, block[i]);
                    (order[b] ? shown : hidden).AddRange(block);
                }
            SpikeS5Scenery.SetShown(true);
            double p99h = SpikeCheck.Percentile(hidden, 0.99), p99s = SpikeCheck.Percentile(shown, 0.99);
            double mh = SpikeCheck.Mean(hidden), ms = SpikeCheck.Mean(shown);
            SpikeCheck.Limit(Id, label, "s5.frame-p99", p99s - p99h, 1.0, " ms",
                SpikeCheck.F("p99 shown {0:F2} hidden {1:F2}, 1200 frames each", p99s, p99h));
            SpikeCheck.Limit(Id, label, "s5.frame-mean", ms - mh, 1.0, " ms",
                SpikeCheck.F("mean shown {0:F2} hidden {1:F2}; quality '{2}', shadow distance {3:F0}, {4} x {5}", ms, mh,
                    QualitySettings.names[QualitySettings.GetQualityLevel()], QualitySettings.shadowDistance, Screen.width, Screen.height));
        }

        [InGameTest(Category = "SpikeS5Crash", Scene = GameScenes.FLIGHT,
            Description = "Spike S5: a vessel dropped on the copy's assembly building breaks, and no facility takes damage")]
        public IEnumerator CrashIntoCopy()
        {
            Armed();
            SpikeS5Scenery.Copy copy = FirstCopy();
            yield return WaitSettledVessel();
            Transform stock = StockTransform("VehicleAssemblyBuilding", null);
            InGameAssert.IsTrue(stock != null, "stock assembly building not found");
            yield return Crash(SpikeS5Scenery.Counterpart(copy, stock), copy.Site.Label, false);
        }

        [InGameTest(Category = "SpikeS5CrashControl", Scene = GameScenes.FLIGHT,
            Description = "Spike S5: the same drop on the real assembly building, which must report damage")]
        public IEnumerator CrashIntoStock()
        {
            Armed();
            FirstCopy();
            yield return WaitSettledVessel();
            Transform stock = StockTransform("VehicleAssemblyBuilding", null);
            InGameAssert.IsTrue(stock != null, "stock assembly building not found");
            yield return Crash(stock, "stock", true);
        }

        private static IEnumerator Crash(Transform building, string label, bool control)
        {
            string name = control ? "s5.crash-control" : "s5.crash";
            if (building == null)
            {
                SpikeCheck.NotMeasured(Id, label, name, "no assembly building at the stock path");
                yield break;
            }
            Vessel v = FlightGlobals.ActiveVessel;
            Vector3 up = (building.position - SpikeS4Move.Stock.Body.position).normalized;
            // Roof height from the solid shapes: a building's origin sits on the ground.
            Vector3 centre = building.position;
            double height = 0.0;
            foreach (Collider c in building.GetComponentsInChildren<Collider>())
            {
                double h = Vector3.Dot(c.bounds.center - building.position, up) + Vector3.Dot(c.bounds.extents, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
                if (h <= height) continue;
                height = h;
                centre = c.bounds.center;
            }
            // High enough for stock's own no-damage time after a vessel eases in to run out.
            PutAbove(centre + up * (float)(height - Vector3.Dot(centre - building.position, up)), 1200.0);
            yield return new WaitForSecondsRealtime(2f);
            yield return WaitSettledVessel();
            v = FlightGlobals.ActiveVessel;
            int parts = v != null ? v.parts.Count : 0;
            int damage = SpikeS5Scenery.DamageCalls, demolished = SpikeS5Scenery.DemolishCalls;
            if (v != null) v.SetWorldVelocity((Vector3d)(-up) * 120.0);
            float start = Time.realtimeSinceStartup;
            bool shot = false;
            while (Time.realtimeSinceStartup - start < 40f && v != null && v.state != Vessel.State.DEAD && v.parts.Count == parts)
            {
                if (!shot && !control && v.altitude - SpikeS4MoveChecks.GeoOf(v.mainBody, building.position).Alt < height + 400.0)
                {
                    shot = true;
                    yield return SpikeShot.Take(Id, "s5-crash-approach");
                }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(5f);
            bool broke = v == null || v.state == Vessel.State.DEAD || v.parts.Count < parts;
            int damaged = SpikeS5Scenery.DamageCalls - damage, gone = SpikeS5Scenery.DemolishCalls - demolished;
            string measured = SpikeCheck.F("vessel {0}, {1} damage reports, {2} demolished", broke ? "broke" : "survived", damaged, gone);
            if (control) SpikeCheck.That(Id, label, name, broke && damaged > 0, measured, "breaks, and the real building reports damage", "without this the zero on the copy proves nothing");
            else SpikeCheck.That(Id, label, name, broke && damaged == 0 && gone == 0, measured, "breaks, 0 damage reports, 0 demolished");
        }
    }
}
