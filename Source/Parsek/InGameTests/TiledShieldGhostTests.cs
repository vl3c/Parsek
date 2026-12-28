using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Tiled heat shields on a ghost (<see cref="GhostTiledShip"/>): the tiles of the real ship in the same
    /// places, on flaps and doors too, gone with the part they are on, glowing in reentry, and nothing of
    /// the game changed to make them. Every cell skips when no loaded part is a tiled shield.
    /// </summary>
    public class TiledShieldGhostTests
    {
        private const string Category = "TiledShields";
        private const string Tag = "TiledShields";
        private const string Tank = "fuelTank", Decoupler = "Decoupler.1", Bay = "ServiceBay.125.v2", Fin = "winglet3";
        private const float Radius = 0.625f;
        private const int Tile = 512;
        private const float LongestWait = 60f;
        // The ship of every cell, by index: a tank, a decoupler, a bay with doors, a fin with a flap on the
        // tank, and a shield on the tank, the bay and the fin.
        private const int TankAt = 0, DecouplerAt = 1, BayAt = 2, FinAt = 3, TankShield = 4, BayShield = 5, FinShield = 6;
        private const uint FirstPid = 100000u, PidStep = 1111u;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static uint PidOf(int index) => FirstPid + (uint)index * PidStep;

        private static AvailablePart Shield()
        {
            AvailablePart found = PartLoader.LoadedPartsList.FirstOrDefault(
                ap => ap?.partPrefab != null && GhostTilePlan.FindShieldModule(ap.partConfig) != null);
            if (found == null) InGameAssert.Skip("no loaded part is a tiled heat shield");
            return found;
        }

        private static AvailablePart Stock(string name)
        {
            AvailablePart part = PartLoader.getPartInfoByName(name);
            InGameAssert.IsNotNull(part, "the stock part " + name);
            return part;
        }

        private static PartModule ModuleOf(Part part)
        {
            foreach (PartModule m in part.Modules)
                if (m != null && m.moduleName == GhostTilePlan.ShieldModuleName) return m;
            return null;
        }

        // ----- the ship -----

        /// <summary>A saved part glued to a hull at <paramref name="at"/>, its own attach direction turned
        /// against <paramref name="outward"/>.</summary>
        private static ConfigNode Glued(AvailablePart part, uint flightId, int parent, Vector3 at, Vector3 outward,
            out Vector3 position, out Quaternion rotation)
        {
            AttachNode foot = part.partPrefab.srfAttachNode;
            rotation = Quaternion.FromToRotation(foot.orientation.normalized, -outward);
            position = at - rotation * foot.position;
            ConfigNode node = GhostCoOrbitalRig.AuthorPartNode(part, flightId, parent, position, null, null, null);
            node.SetValue("rotation", KSPUtil.WriteQuaternion(rotation), true);
            node.SetValue("attm", "1", true);
            node.SetValue("srfN", "srfAttach, " + parent.ToString(IC), true);
            return node;
        }

        private static Vector3 NodeAt(AvailablePart part, string id) => part.partPrefab.FindAttachNode(id).position;

        /// <summary>The middle of the largest flat face of a fin that is not on its flap, in the part's axes.</summary>
        private static void FaceOf(Part prefab, out Vector3 at, out Vector3 normal)
        {
            string flapName = prefab.FindModuleImplementing<ModuleControlSurface>()?.transformName;
            Transform flap = string.IsNullOrEmpty(flapName) ? null : prefab.FindModelTransform(flapName);
            InGameAssert.IsNotNull(flap, prefab.name + " has a flap");
            float largest = 0f;
            at = normal = Vector3.zero;
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || !filter.sharedMesh.isReadable || filter.transform.IsChildOf(flap)) continue;
                Matrix4x4 toPart = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                Vector3[] vertices = filter.sharedMesh.vertices;
                int[] corners = filter.sharedMesh.triangles;
                for (int i = 0; i + 2 < corners.Length; i += 3)
                {
                    Vector3 a = toPart.MultiplyPoint3x4(vertices[corners[i]]), b = toPart.MultiplyPoint3x4(vertices[corners[i + 1]]),
                        c = toPart.MultiplyPoint3x4(vertices[corners[i + 2]]);
                    Vector3 across = Vector3.Cross(b - a, c - a);
                    if (across.magnitude <= largest) continue;
                    largest = across.magnitude;
                    at = (a + b + c) / 3f;
                    normal = across.normalized;
                }
            }
            InGameAssert.IsTrue(largest > 0f, prefab.name + " has a readable face");
        }

        private static ConfigNode Ship(AvailablePart shield, IList<uint> flightIds)
        {
            AvailablePart tank = Stock(Tank), decoupler = Stock(Decoupler), bay = Stock(Bay), fin = Stock(Fin);
            Vector3 decouplerAt = NodeAt(tank, "bottom") - NodeAt(decoupler, "top");
            Vector3 bayAt = decouplerAt + NodeAt(decoupler, "bottom") - NodeAt(bay, "top");
            Vector3 bayMiddle = bayAt + (NodeAt(bay, "top") + NodeAt(bay, "bottom")) * 0.5f;
            FaceOf(fin.partPrefab, out Vector3 face, out Vector3 faceNormal);
            var parts = new ConfigNode[7];
            parts[TankAt] = GhostCoOrbitalRig.AuthorPartNode(tank, flightIds[TankAt], TankAt, Vector3.zero,
                new Dictionary<string, int> { { "bottom", DecouplerAt } }, null, null);
            parts[DecouplerAt] = GhostCoOrbitalRig.AuthorPartNode(decoupler, flightIds[DecouplerAt], TankAt, decouplerAt,
                new Dictionary<string, int> { { "top", TankAt }, { "bottom", BayAt } }, null, null);
            parts[BayAt] = GhostCoOrbitalRig.AuthorPartNode(bay, flightIds[BayAt], DecouplerAt, bayAt,
                new Dictionary<string, int> { { "top", DecouplerAt } }, null, null);
            parts[FinAt] = Glued(fin, flightIds[FinAt], TankAt, Vector3.right * Radius, Vector3.right,
                out Vector3 finAt, out Quaternion finTurn);
            parts[TankShield] = Glued(shield, flightIds[TankShield], TankAt, Vector3.back * Radius, Vector3.back, out _, out _);
            parts[BayShield] = Glued(shield, flightIds[BayShield], BayAt, bayMiddle + Vector3.back * Radius, Vector3.back, out _, out _);
            parts[FinShield] = Glued(shield, flightIds[FinShield], FinAt, finAt + finTurn * face, finTurn * faceNormal, out _, out _);
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("name", "parsektest-tiles");
            ship.AddValue("root", "0");
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i].SetValue("persistentId", PidOf(i).ToString(IC), true);
                ship.AddNode(parts[i]);
            }
            return ship;
        }

        private static GhostCoOrbitalRig.LiveGhost GhostOf(ConfigNode ship, params PartEvent[] events)
        {
            InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(ship, "parsektest-tiles", "ParsekTest_Tiles",
                events.ToList(), "parsektest-tiles", FirstPid, double.NaN, out GhostCoOrbitalRig.LiveGhost ghost,
                out string failed), "ghost built: " + failed);
            ghost.Build.root.SetActive(true);
            return ghost;
        }

        private static GhostTiledShip TilesOf(GameObject ghostRoot)
        {
            GhostTiledShip tiles = ghostRoot.GetComponentInChildren<GhostTiledShip>(true);
            InGameAssert.IsNotNull(tiles, "the ghost knows its tiled shields");
            return tiles;
        }

        private static IEnumerator UntilLaid(params GhostTiledShip[] ships)
        {
            for (float end = Time.realtimeSinceStartup + LongestWait; Time.realtimeSinceStartup < end && ships.Any(s => s.Set == null);)
                yield return null;
            InGameAssert.IsTrue(ships.All(s => s.Set != null), "the tiles were laid: " + GhostTileShop.Describe());
        }

        private static IEnumerator NothingIsLeft(int vessels, int parts)
        {
            for (int i = 0; i < 3; i++) yield return null;
            GhostTileShop.Empty();
            InGameAssert.AreEqual("sets=0 pooled=0 waiting=0 working=False", GhostTileShop.Describe(), "nothing is left of the tiles");
            InGameAssert.AreEqual(vessels, FlightGlobals.Vessels.Count, "no vessel came or went");
            InGameAssert.AreEqual(parts, Part.allParts.Count, "no part of the game came or went");
            ParsekLog.Info(Tag, "nothing left behind");
        }

        private static bool IsTile(Renderer r) => r.name.StartsWith("AblativeDecal", StringComparison.Ordinal);

        // ----- the cells -----

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Tiles on a real tank, on a bay with doors and on a fin with a flap, and on their ghost: the same tiles on the same pieces with the same material, no placeholder box, and the same picture (Screenshots/tiles-real-and-replay.png)")]
        public IEnumerator TheGhostOfARealShipWearsItsTiles()
        {
            AvailablePart shield = Shield();
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext()) yield return unpack.Current;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.LandedOrSplashed) InGameAssert.Skip("needs a ship in orbit");
            // The box is there to be shown: without this the check for none would prove nothing.
            InGameAssert.IsTrue(shield.partPrefab.GetComponentsInChildren<MeshRenderer>(true).Length > 0,
                "the shield part has a placeholder box");

            Vessel real = null;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            PartParityCapture camera = null;
            try
            {
                Orbit src = active.orbit;
                ConfigNode ship = ProtoVessel.CreateVesselNode("parsektest-tiles", VesselType.Probe,
                    new Orbit(src.inclination, src.eccentricity, src.semiMajorAxis, src.LAN, src.argumentOfPeriapsis,
                        src.meanAnomalyAtEpoch, src.epoch, src.referenceBody),
                    0, Ship(shield, GhostCoOrbitalRig.UniqueFlightIds(7)).GetNodes("PART"));
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(ship, active, 120.0, "tiles", Tag);
                InGameAssert.IsTrue(pid != 0, "the ship was spawned");
                IEnumerator live = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, "tiles", v => real = v);
                while (live.MoveNext()) yield return live.Current;
                InGameAssert.IsNotNull(real, "the ship loaded");
                InGameAssert.AreEqual(7, real.parts.Count, "every part stayed on");
                List<PartModule> shields = real.parts.Select(ModuleOf).Where(m => m != null).ToList();
                for (float end = Time.realtimeSinceStartup + LongestWait; Time.realtimeSinceStartup < end && shields.Any(m => HostsOf(m).Count == 0);)
                    yield return null;
                for (float end = Time.time + 2f; Time.time < end;) yield return null;
                InGameAssert.IsTrue(shields.All(m => HostsOf(m).Count > 0), "the real ship has its tiles");

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromLiveVessel(real, "parsektest-tiles",
                    "ParsekTest_Tiles", out ghost, out string failed), "ghost built: " + failed);
                ghost.Build.root.SetActive(true);
                GhostTiledShip tiles = TilesOf(ghost.Build.root);
                IEnumerator laid = UntilLaid(tiles);
                while (laid.MoveNext()) yield return laid.Current;

                foreach (PartModule m in shields)
                {
                    Transform part = GhostVisualBuilder.FindGhostPartTransform(ghost.Build.root, m.part.persistentId);
                    InGameAssert.IsNotNull(part, "the ghost has the shield part");
                    InGameAssert.AreEqual(0, part.GetComponentsInChildren<Renderer>(true).Length, "no placeholder box on the ghost");
                }
                CompareTiles(real, shields, ghost.Build.root, tiles);
                camera = PartParityCapture.Create(Tile);
                ComparePictures(real, ghost.Build.root, camera);
            }
            finally
            {
                camera?.Dispose();
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                if (real != null && real.state != Vessel.State.DEAD) real.Die();
            }
        }

        private static List<MeshRenderer> HostsOf(PartModule module)
            => ((IEnumerable)ProceduralPartCopy.Get(module, "hosts")).Cast<object>()
                .Select(h => (HostObject(h) as GameObject)?.GetComponent<MeshRenderer>()).Where(r => r != null).ToList();

        private static object HostObject(object host) => host.GetType().GetProperty("Go").GetValue(host, null);

        private static void CompareTiles(Vessel real, List<PartModule> shields, GameObject ghostRoot, GhostTiledShip tiles)
        {
            Transform realRoot = real.rootPart.transform;
            Transform ghostRootPart = GhostVisualBuilder.FindGhostPartTransform(ghostRoot, real.rootPart.persistentId);
            List<MeshRenderer> wanted = shields.SelectMany(HostsOf).ToList(), shown = tiles.ShownTiles();
            string Names(IEnumerable<MeshRenderer> of) => string.Join(" ", of.Select(PieceOf).OrderBy(n => n, StringComparer.Ordinal));
            ParsekLog.Info(Tag, "real tiles on: " + Names(wanted) + "; ghost tiles on: " + Names(shown));
            InGameAssert.AreEqual(wanted.Count, shown.Count, "as many pieces of hull carry tiles");
            Transform flap = GhostVisualBuilder.FindGhostPartTransform(ghostRoot, real.parts[FinAt].persistentId);
            string flapName = real.parts[FinAt].FindModuleImplementing<ModuleControlSurface>().transformName;
            InGameAssert.IsTrue(shown.Any(r => r.transform.IsChildOf(flap) && HasParent(r.transform, flapName)), "the flap carries its own tiles");

            float worst = 0f;
            foreach (MeshRenderer own in wanted)
            {
                Vector3 at = Middle(own, realRoot);
                MeshRenderer twin = shown.OrderBy(r => PieceOf(r) == PieceOf(own) ? 0 : 1)
                    .ThenBy(r => (Middle(r, ghostRootPart) - at).sqrMagnitude).First();
                float apart = (Middle(twin, ghostRootPart) - at).magnitude;
                worst = Mathf.Max(worst, apart);
                int realVertices = VerticesOf(own), ghostVertices = VerticesOf(twin);
                string what = string.Format(IC, "tiles on {0}: real {1} vertices, ghost {2}, {3:F4} m apart",
                    PieceOf(own), realVertices, ghostVertices, apart);
                ParsekLog.Info(Tag, what);
                InGameAssert.IsTrue(PieceOf(own) == PieceOf(twin) && apart < 0.02f
                    && Mathf.Abs(realVertices - ghostVertices) <= 0.02f * realVertices, what);
                Material a = own.sharedMaterials[0], b = twin.sharedMaterials[0];
                InGameAssert.AreEqual(a.shader.name, b.shader.name, "the tiles' shader");
                foreach (string t in a.GetTexturePropertyNames())
                    InGameAssert.AreEqual(PictureOf(a.GetTexture(t)), PictureOf(b.GetTexture(t)), "the tiles' picture " + t);
            }
            ParsekLog.Info(Tag, string.Format(IC, "real and ghost tiles alike: pieces={0} tiles={1} worst={2:F4} shader='{3}'",
                shown.Count, tiles.Set.shields.Sum(s => s.tiles), worst, shown[0].sharedMaterial.shader.name));
        }

        /// <summary>The piece of hull below the tiles. A part's own object has another name on a ghost.</summary>
        private static string PieceOf(MeshRenderer tiles)
        {
            Transform piece = tiles.transform.parent;
            Part part = piece.GetComponent<Part>();
            return part != null ? "ghost_part_" + part.persistentId.ToString(IC) : piece.name;
        }

        // By name and size: each shield makes its own one-pixel pictures for the slots a pattern leaves out.
        private static string PictureOf(Texture picture)
            => picture == null ? "none" : string.Format(IC, "{0} {1}x{2}", picture.name, picture.width, picture.height);

        private static bool HasParent(Transform t, string name)
        {
            for (; t != null; t = t.parent)
                if (t.name == name) return true;
            return false;
        }

        private static int VerticesOf(MeshRenderer r) => r.GetComponent<MeshFilter>().sharedMesh.vertexCount;

        private static Vector3 Middle(MeshRenderer r, Transform seenFrom)
            => seenFrom.InverseTransformPoint(r.transform.TransformPoint(r.GetComponent<MeshFilter>().sharedMesh.bounds.center));

        private static void ComparePictures(Vessel real, GameObject ghostRoot, PartParityCapture camera)
        {
            Transform tank = real.rootPart.transform;
            Transform ghostTank = GhostVisualBuilder.FindGhostPartTransform(ghostRoot, real.rootPart.persistentId);
            Transform root = ghostRoot.transform;
            root.SetParent(null, true);
            root.rotation = tank.rotation * Quaternion.Inverse(ghostTank.rotation) * root.rotation;
            root.position += tank.position - ghostTank.position;

            bool Solid(Renderer r) => !(r is ParticleSystemRenderer);
            List<Renderer> realShip = real.parts.SelectMany(p => p.GetComponentsInChildren<Renderer>(false)).Where(Solid).Distinct().ToList();
            List<Renderer> ghostShip = ghostRoot.GetComponentsInChildren<Renderer>(false).Where(Solid).ToList();
            var sides = new IList<Renderer>[]
                { realShip, ghostShip, realShip.Where(r => !IsTile(r)).ToList(), ghostShip.Where(r => !IsTile(r)).ToList() };
            List<Renderer> all = realShip.Concat(ghostShip).ToList();
            int layers = all.Aggregate(1, (mask, r) => mask | 1 << r.gameObject.layer);
            PartParityAabb box = PartParityAabb.FromMinMax(new[] { -1.0, -2.4, -1.0 }, new[] { 1.6, 1.1, 1.0 });

            var rows = new List<byte[][]>();
            var problems = new List<string>();
            foreach (string view in new[] { TestCommandPartParitySweep.ViewSideA, TestCommandPartParitySweep.ViewSideB, TestCommandPartParitySweep.ViewHero })
            {
                PartParityViewShot shot = camera.CaptureSides(tank, box, 1.9, view, all, sides, layers);
                InGameAssert.IsTrue(shot.Error == null, view + ": " + shot.Error);
                rows.Add(new[] { shot.Sides[0], shot.Sides[1], shot.Sides[3] });
                int realPx = 0, ghostPx = 0, either = 0, oneOnly = 0, otherColour = 0;
                for (int p = 0; p < Tile * Tile; p++)
                {
                    bool onReal = Differ(shot.Sides[0], shot.Sides[2], p) > 40, onGhost = Differ(shot.Sides[1], shot.Sides[3], p) > 40;
                    if (onReal) realPx++;
                    if (onGhost) ghostPx++;
                    if (!onReal && !onGhost) continue;
                    either++;
                    if (onReal != onGhost) oneOnly++;
                    if (Differ(shot.Sides[0], shot.Sides[1], p) > 120) otherColour++;
                }
                string measured = string.Format(IC, "tile picture {0}: realPx={1} ghostPx={2} oneOnly={3} otherColour={4}",
                    view, realPx, ghostPx, oneOnly, otherColour);
                ParsekLog.Info(Tag, measured);
                if (realPx > 1000 && (oneOnly > 0.1 * either || otherColour > 0.05 * either)) problems.Add(measured);
                if (view == TestCommandPartParitySweep.ViewHero && realPx <= 1000) problems.Add("no tiles in the picture: " + measured);
            }
            byte[] sheet = PartParityImage.BuildAtlas(rows.ToArray(), 3, Tile, out int width, out int height);
            string folder = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
            Directory.CreateDirectory(folder);
            FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(width, height, sheet), Path.Combine(folder, "tiles-real-and-replay.png"), Tag);
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems));
        }

        private static int Differ(byte[] a, byte[] b, int pixel)
        {
            int at = pixel * 4;
            return Math.Abs(a[at] - b[at]) + Math.Abs(a[at + 1] - b[at + 1]) + Math.Abs(a[at + 2] - b[at + 2]);
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The tiles on a bay's doors open with them, a dropped stage takes its tiles along, a shield that is destroyed loses its own, and a far ghost's reduced look brings back only what was there")]
        public IEnumerator TilesGoWithThePartTheyAreOn()
        {
            AvailablePart shield = Shield();
            int vessels = FlightGlobals.Vessels.Count, parts = Part.allParts.Count;
            double t0 = Planetarium.GetUniversalTime();
            PartEvent At(double after, int part, PartEventType what, string name)
                => new PartEvent { ut = t0 + after, partPersistentId = PidOf(part), eventType = what, partName = name };
            GhostCoOrbitalRig.LiveGhost ghost = GhostOf(Ship(shield, new uint[] { 1, 2, 3, 4, 5, 6, 7 }),
                At(10.0, BayAt, PartEventType.CargoBayOpened, Bay),
                At(30.0, DecouplerAt, PartEventType.Decoupled, Decoupler),
                At(40.0, FinShield, PartEventType.Destroyed, shield.name));
            try
            {
                GhostTiledShip tiles = TilesOf(ghost.Build.root);
                GhostPlaybackLogic.ReduceGhostFidelity(ghost.State);
                IEnumerator laid = UntilLaid(tiles);
                while (laid.MoveNext()) yield return laid.Current;
                InGameAssert.IsTrue(tiles.ShownTiles().Count > 0 && tiles.ShownTiles().All(r => !r.enabled), "tiles that come to a far ghost are not drawn");
                GhostPlaybackLogic.RestoreGhostFidelity(ghost.State);
                Transform PartOf(int index) => GhostVisualBuilder.FindGhostPartTransform(ghost.Build.root, PidOf(index));
                Transform tank = PartOf(TankAt), bay = PartOf(BayAt), fin = PartOf(FinAt);
                List<MeshRenderer> On(Transform part) => tiles.ShownTiles().Where(r => r.transform.IsChildOf(part)).ToList();
                bool Drawn(Renderer r) => r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy;
                string Seen() => string.Join(",", new[] { tank, bay, fin }.Select(p =>
                {
                    List<MeshRenderer> own = On(p);
                    return own.All(Drawn) ? "on" : own.Any(Drawn) ? "some" : "off";
                }));
                void Play(double after) => ModPartModuleGhostTests.Play(ghost.Recording, ghost.State, t0 + after);
                foreach (Transform p in new[] { tank, bay, fin }) InGameAssert.IsTrue(On(p).Count > 0, p.name + " carries tiles");

                Play(5.0);
                InGameAssert.AreEqual("on,on,on", Seen(), "every shield has its tiles");
                List<Vector3> closed = On(bay).Select(r => Middle(r, bay)).ToList();
                for (double t = 10.0; t <= 25.0; t += 1.0) Play(t);
                List<float> moved = On(bay).Select((r, i) => (Middle(r, bay) - closed[i]).magnitude).ToList();
                ParsekLog.Info(Tag, "doors moved their tiles by " + string.Join(" ", moved.Select(m => m.ToString("F2", IC))));
                InGameAssert.IsTrue(moved.Max() > 0.1f, "the doors took their tiles along");
                Play(31.0);
                InGameAssert.AreEqual("on,off,on", Seen(), "the dropped stage took its tiles with it");
                GhostPlaybackLogic.ReduceGhostFidelity(ghost.State);
                InGameAssert.AreEqual("off,off,off", Seen(), "a far ghost draws no tiles");
                Play(41.0);
                GhostPlaybackLogic.RestoreGhostFidelity(ghost.State);
                InGameAssert.AreEqual("on,off,off", Seen(), "back near, all but the tiles of the shield that was destroyed meanwhile");
                ParsekLog.Info(Tag, "tiles follow their parts");
            }
            finally { GhostCoOrbitalRig.DestroyLiveGhost(ghost); }
            IEnumerator clean = NothingIsLeft(vessels, parts);
            while (clean.MoveNext()) yield return clean.Current;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The tiles that face the airstream glow under reentry heat and darken, on this ghost alone, and a replay that starts over is as clean as before")]
        public IEnumerator TilesGlowInReentry()
        {
            AvailablePart shield = Shield();
            int vessels = FlightGlobals.Vessels.Count, parts = Part.allParts.Count;
            ConfigNode ship = Ship(shield, new uint[] { 1, 2, 3, 4, 5, 6, 7 });
            GhostCoOrbitalRig.LiveGhost hot = GhostOf(ship), cold = GhostOf(ship);
            try
            {
                GhostTiledShip tiles = TilesOf(hot.Build.root), other = TilesOf(cold.Build.root);
                IEnumerator laid = UntilLaid(tiles, other);
                while (laid.MoveNext()) yield return laid.Current;
                int[] Materials(GhostTiledShip of) => of.ShownTiles().Select(r => r.sharedMaterials.Length).ToArray();
                int[] before = Materials(tiles);
                // The shields on the tank and the bay face the back of the ship: it flies backwards.
                for (float end = Time.time + 10f; Time.time < end;)
                {
                    tiles.Heat(1f, tiles.transform.TransformDirection(Vector3.back) * 2000f);
                    yield return null;
                }
                int glowing = Materials(tiles).Where((n, i) => n == before[i] + 1).Count();
                float brightest = tiles.ShownTiles().Select(r => r.GetComponent<MeshFilter>().sharedMesh.colors32)
                    .Where(c => c.Length > 0).SelectMany(c => c).Select(c => (float)c.a).DefaultIfEmpty(0f).Max();
                string measured = string.Format(IC, "tiles in reentry: kelvin={0:F0} soot={1:F3} glowing={2} of {3} brightest={4:F0}",
                    tiles.Kelvin, tiles.Soot, glowing, before.Length, brightest);
                ParsekLog.Info(Tag, measured);
                InGameAssert.IsTrue(tiles.Kelvin > 1200f && tiles.Soot > 0f && glowing > 0 && brightest > 200f, measured);
                InGameAssert.IsTrue(Materials(other).SequenceEqual(before) && other.Soot == 0f, "the other ghost of the ship stays cold");

                tiles.CoolDown();
                yield return null;
                InGameAssert.IsTrue(Materials(tiles).SequenceEqual(before) && tiles.Soot == 0f && tiles.Kelvin < 310f,
                    "a replay that starts over is cold and clean");
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(hot);
                GhostCoOrbitalRig.DestroyLiveGhost(cold);
            }
            IEnumerator clean = NothingIsLeft(vessels, parts);
            while (clean.MoveNext()) yield return clean.Current;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Measures five ghosts of one tiled ship: one set of tiles for all, what the first build costs, and the frame without tiles, with them and with them glowing")]
        public IEnumerator SeveralGhostsShareTheirTiles()
        {
            const int count = 5;
            AvailablePart shield = Shield();
            Transform camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera.transform : null;
            if (camera == null) InGameAssert.Skip("no flight camera");
            int vessels = FlightGlobals.Vessels.Count, parts = Part.allParts.Count;
            ConfigNode ship = Ship(shield, new uint[] { 1, 2, 3, 4, 5, 6, 7 });
            var ghosts = new List<GhostCoOrbitalRig.LiveGhost>();
            try
            {
                for (int i = 0; i < count; i++)
                {
                    ghosts.Add(GhostOf(ship));
                    ghosts[i].Build.root.transform.position = camera.position + camera.forward * 25f + camera.right * 4f * (i - count / 2);
                }
                GhostTiledShip[] tiles = ghosts.Select(g => TilesOf(g.Build.root)).ToArray();
                float asked = Time.realtimeSinceStartup;
                IEnumerator laid = UntilLaid(tiles);
                while (laid.MoveNext()) yield return laid.Current;
                float waited = Time.realtimeSinceStartup - asked;
                GhostTileSet set = tiles[0].Set;
                InGameAssert.IsTrue(tiles.All(t => t.Set == set) && set.users == count, "all ghosts share one set of tiles");

                List<Renderer> drawn = ghosts.SelectMany(g => g.Build.root.GetComponentsInChildren<Renderer>(true)).Where(IsTile).ToList();
                var frameMs = new double[3];
                for (int round = 0; round < 9; round++)
                {
                    int mode = round % 3; // without tiles, with them, glowing
                    foreach (Renderer r in drawn) r.enabled = mode > 0;
                    float start = 0f;
                    for (int frame = -10; frame < 60; frame++)
                    {
                        if (frame == 0) start = Time.realtimeSinceStartup;
                        if (mode == 2)
                            foreach (GhostTiledShip t in tiles) t.Heat(1f, t.transform.TransformDirection(Vector3.back) * 2000f);
                        yield return null;
                    }
                    frameMs[mode] += (Time.realtimeSinceStartup - start) * 1000.0 / 60.0 / 3.0;
                    foreach (GhostTiledShip t in tiles) t.CoolDown();
                }
                ParsekLog.Info(Tag, string.Format(IC,
                    "tiles measured: ghosts={0} tiles={1} vertices={2} build main={3:F1}ms worstFrame={4:F1}ms ready={5:F2}s frame off={6:F2}ms on={7:F2}ms glowing={8:F2}ms",
                    count, set.shields.Sum(s => s.tiles), set.vertices, set.totalMs, set.worstFrameMs, waited, frameMs[0], frameMs[1], frameMs[2]));
            }
            finally
            {
                foreach (GhostCoOrbitalRig.LiveGhost ghost in ghosts) GhostCoOrbitalRig.DestroyLiveGhost(ghost);
            }
            IEnumerator clean = NothingIsLeft(vessels, parts);
            while (clean.MoveNext()) yield return clean.Current;
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A ghost at the Space Center wears the tiles of its ship too, and a second shield on a tank that is covered stays empty")]
        public IEnumerator TilesAtTheSpaceCenter()
        {
            AvailablePart shield = Shield();
            int vessels = FlightGlobals.Vessels.Count, parts = Part.allParts.Count;
            ConfigNode ship = Ship(shield, new uint[] { 1, 2, 3, 4, 5, 6, 7 });
            int second = ship.GetNodes("PART").Length;
            ConfigNode again = ship.GetNodes("PART")[TankShield].CreateCopy();
            again.SetValue("persistentId", PidOf(second).ToString(IC), true);
            ship.AddNode(again);
            GhostCoOrbitalRig.LiveGhost ghost = GhostOf(ship);
            try
            {
                GhostTiledShip tiles = TilesOf(ghost.Build.root);
                IEnumerator laid = UntilLaid(tiles);
                while (laid.MoveNext()) yield return laid.Current;
                InGameAssert.IsTrue(tiles.Set.shields.All(s => (s.tiles > 0) == (s.partIndex != second)),
                    "all shields have tiles but the second one on the tank");
                List<MeshRenderer> shown = tiles.ShownTiles();
                InGameAssert.IsTrue(shown.Count >= 3 && shown.All(r => VerticesOf(r) > 0), "every shield has tiles: " + shown.Count.ToString(IC));
                ParsekLog.Info(Tag, string.Format(IC, "tiles at the Space Center: pieces={0} tiles={1}",
                    shown.Count, tiles.Set.shields.Sum(s => s.tiles)));
            }
            finally { GhostCoOrbitalRig.DestroyLiveGhost(ghost); }
            IEnumerator clean = NothingIsLeft(vessels, parts);
            while (clean.MoveNext()) yield return clean.Current;
        }
    }
}
