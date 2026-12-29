using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Todo SHIP-STANDING-ON-A-SHIP-MOVED-OFF, live: a small ship stands on a bigger one when its
    /// flight ends, the world is rewound (the small one is gone, the bigger one stands), and the
    /// recorded one comes back on top of it, where it stood. The end is taken and the ship is put
    /// back by the production code; only the first standing is set up by hand.
    /// </summary>
    public sealed class ShipOnShipInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>A 2.5 m wide flat tank: a level deck about 1 m high.</summary>
        private const string DeckPart = "Rockomax8BW";
        private const string CorePart = "probeCoreOcto2.v2";
        private const string BatteryPart = "batteryBankMini";
        // Inside the 200 m at which stock lets a landed ship off rails.
        private const double DeckNorthMeters = 100.0;
        private const double CargoNorthMeters = 115.0;
        private const float LoadWaitSeconds = 30f;
        private const float SettleSeconds = 6f;
        private const float WatchSeconds = 10f;
        private const double StandsToleranceMeters = 0.3;
        private const double NotedMoveMeters = 1.0;

        [InGameTest(Category = "ShipOnShip", Scene = GameScenes.FLIGHT,
            Description = "A two-part probe whose flight ended on top of another ship is put back on it, where it stood")]
        public IEnumerator AShipThatStoodOnAShipComesBackOnIt() => ComesBackOnTheDeck("two", CorePart, BatteryPart);

        [InGameTest(Category = "ShipOnShip", Scene = GameScenes.FLIGHT,
            Description = "A one-part probe, which stock puts on the ground by itself, is put back on the ship it stood on too")]
        public IEnumerator AOnePartShipComesBackOnItToo() => ComesBackOnTheDeck("one", CorePart);

        private static IEnumerator ComesBackOnTheDeck(string label, params string[] cargoParts)
        {
            Vessel host = FlightGlobals.ActiveVessel;
            if (host == null || host.mainBody == null || !host.Landed)
            {
                InGameAssert.Skip("needs a landed active vessel");
                yield break;
            }
            foreach (string name in cargoParts.Concat(new[] { DeckPart }))
                if (PartLoader.getPartInfoByName(name) == null) InGameAssert.Skip(name + " is not loaded");

            CelestialBody body = host.mainBody;
            Vessel deck = null, cargo = null;
            string treeId = null;
            try
            {
                IEnumerator step = Spawn(host, DeckNorthMeters, "ParsekTestDeck-" + label, v => deck = v, DeckPart);
                while (step.MoveNext()) yield return step.Current;
                step = Spawn(host, CargoNorthMeters, "ParsekTestCargo-" + label, v => cargo = v, cargoParts);
                while (step.MoveNext()) yield return step.Current;
                yield return new WaitForSeconds(SettleSeconds);
                InGameAssert.IsTrue(deck != null && deck.Landed, "the deck should stand on the ground");

                // ----- The flight ends on the deck -----
                // Stock ties a ship that has stood still for 1.5 s to its place with a joint to the
                // world (Vessel.AddRBAnchor), which would pull it back from the deck.
                bool anchored = cargo.IsAnchored;
                cargo.ResetRBAnchor();
                yield return null;
                float drop = SetDownOn(cargo, deck);
                yield return new WaitForSeconds(SettleSeconds);
                ParsekLog.Info("TestRunner", cargo == null
                    ? string.Format(IC, "ShipOnShip set down: cargoParts={0} wasAnchored={1} drop={2:F3}m, the ship is gone",
                        cargoParts.Length, anchored, drop)
                    : string.Format(IC,
                        "ShipOnShip set down: cargoParts={0} wasAnchored={1} drop={2:F3}m parts={3} situation={4} fromDeck={5:F2}m aboveDeck={6:F2}m",
                        cargoParts.Length, anchored, drop, cargo.parts.Count, cargo.situation,
                        SpawnCollisionDetector.SurfaceDistance(deck.latitude, deck.longitude, cargo.latitude, cargo.longitude, body.Radius),
                        cargo.altitude - deck.altitude));
                InGameAssert.IsTrue(cargo != null && cargo.parts.Count == cargoParts.Length && cargo.LandedOrSplashed,
                    "the small ship should stand whole on the deck");
                double ut = Planetarium.GetUniversalTime();
                var rec = new Recording
                {
                    RecordingId = "ship-on-ship-" + label + "-" + DateTime.UtcNow.Ticks.ToString(IC),
                    TreeId = "ship-on-ship-tree-" + label + "-" + DateTime.UtcNow.Ticks.ToString(IC),
                    VesselName = cargo.vesselName,
                    VesselPersistentId = cargo.persistentId,
                    RecordedVesselGuid = cargo.id.ToString("N", IC),
                    VesselSnapshot = FlightRecorder.TryBackupSnapshot(cargo),
                    TerminalStateValue = TerminalState.Landed,
                    ExplicitStartUT = ut - 10.0,
                    ExplicitEndUT = ut,
                    MergeState = MergeState.Immutable,
                };
                InGameAssert.IsNotNull(rec.VesselSnapshot, "no snapshot of the small ship");
                ParsekFlight.CaptureTerminalPosition(rec, cargo);
                for (int i = 0; i <= 10; i++)
                    rec.Points.Add(new TrajectoryPoint
                    {
                        ut = ut - 10.0 + i, latitude = cargo.latitude, longitude = cargo.longitude,
                        altitude = cargo.altitude, rotation = cargo.srfRelRotation, bodyName = body.name,
                    });
                List<StandingShipNote> notes = rec.TerminalPosition?.standingShips;
                double deckLat = deck.latitude, deckLon = deck.longitude, deckAlt = deck.altitude;
                double deckHeight = cargo.altitude - deckAlt;
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ShipOnShip noted: cargoParts={0} notes={1} [{2}] deckGuid={3} aboveDeck={4:F2}m terrainHeightAtEnd={5:F2} deckGround={6:F2}",
                    cargoParts.Length, notes?.Count ?? 0, StandingShipCapture.Describe(notes), deck.id.ToString("N", IC),
                    deckHeight, rec.TerrainHeightAtEnd, LiveGround.ReadAltitude(body, deckLat, deckLon)));
                InGameAssert.IsTrue(notes != null && notes.Count(n => n.touching) == 1
                    && notes.First(n => n.touching).guid == deck.id.ToString("N", IC),
                    "the note of the end should name the deck, and only it, as touched");

                // ----- The rewind: the small ship is gone, the deck stands -----
                Remove(cargo);
                cargo = null;
                yield return new WaitForSeconds(2f);

                treeId = rec.TreeId;
                var tree = new RecordingTree { Id = treeId, TreeName = rec.VesselName, RootRecordingId = rec.RecordingId };
                tree.Recordings[rec.RecordingId] = rec;
                RecordingStore.AddCommittedTreeForTesting(tree);
                RecordingStore.AddCommittedInternal(rec);

                SurfacePosition end = rec.TerminalPosition.Value;
                InGameAssert.AreEqual(OverlapExemptionScope.StoodOnShip, Ask(rec, deck), "the deck does not block");
                rec.TerminalPosition = WithNote(end, n => n.SetValue("lat",
                    (deckLat + NotedMoveMeters / body.Radius * 180.0 / Math.PI).ToString("R", IC)));
                InGameAssert.AreEqual(OverlapExemptionScope.None, Ask(rec, deck), "a deck noted 1 m away blocks");
                rec.TerminalPosition = WithNote(end, n => n.SetValue("alt", (deckAlt - NotedMoveMeters).ToString("R", IC)));
                InGameAssert.AreEqual(OverlapExemptionScope.None, Ask(rec, deck), "a deck noted 1 m lower blocks");
                rec.TerminalPosition = WithNote(end, n => n.SetValue("guid", Guid.NewGuid().ToString("N")));
                InGameAssert.AreEqual(OverlapExemptionScope.None, Ask(rec, deck), "another ship in the deck's place blocks");
                rec.TerminalPosition = end;

                VesselSpawner.SpawnOrRecoverIfTooClose(rec, RecordingStore.CommittedRecordings.Count - 1);
                InGameAssert.IsTrue(rec.VesselSpawned && rec.SpawnedVesselPersistentId != 0,
                    "the recorded ship should be put back");
                cargo = FlightRecorder.FindVesselByPid(rec.SpawnedVesselPersistentId);

                // A recording can end with its ship on rails: the note must not need contacts.
                int packedFrames = 0;
                bool packedAsked = false, packedTouches = false;
                float deadline = Time.time + LoadWaitSeconds;
                while (cargo != null && (!cargo.loaded || cargo.packed) && Time.time < deadline)
                {
                    if (cargo.loaded && ++packedFrames == 5)
                    {
                        List<StandingShipNote> packed = StandingShipCapture.Capture(cargo);
                        packedAsked = true;
                        packedTouches = packed != null && packed.Any(n => n.touching && n.guid == deck.id.ToString("N", IC));
                    }
                    yield return null;
                }
                InGameAssert.IsTrue(cargo != null && cargo.loaded && !cargo.packed, "the ship put back should come off rails");
                yield return new WaitForSeconds(WatchSeconds);
                InGameAssert.IsTrue(cargo != null && deck != null, "both ships should still be there");

                double away = Distance(body, end.latitude, end.longitude, end.altitude, cargo);
                double deckMoved = Distance(body, deckLat, deckLon, deckAlt, deck);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ShipOnShip placed: cargoParts={0} awayFromRecorded={1:F3}m aboveDeck={2:F2}m deckMoved={3:F3}m parts={4} packedAsked={5} packedTouches={6}",
                    cargoParts.Length, away, cargo.altitude - deck.altitude, deckMoved, cargo.parts.Count, packedAsked, packedTouches));
                InGameAssert.AreEqual(cargoParts.Length, cargo.parts.Count, "the ship put back stays whole");
                InGameAssert.IsLessThan(away, StandsToleranceMeters, "the ship stands where it stood");
                InGameAssert.IsLessThan(deckMoved, StandsToleranceMeters, "the deck was not moved");
                InGameAssert.IsTrue(!packedAsked || packedTouches, "a ship on rails touches the deck too");
            }
            finally
            {
                if (treeId != null) RecordingStore.RemoveCommittedTreeById(treeId, "ShipOnShip cleanup");
                Remove(cargo);
                Remove(deck);
            }
        }

        private static OverlapExemptionScope Ask(Recording rec, Vessel deck)
            => CoexistingTreeSiblingSpawn.ResolveExemption(rec, deck.persistentId, deck.id.ToString("N", IC),
                deck.vesselName, deck.mainBody.name, deck.latitude, deck.longitude, deck.mainBody.Radius, "in-game-test");

        private static SurfacePosition WithNote(SurfacePosition end, Action<ConfigNode> change)
        {
            var node = new ConfigNode("TERMINAL_POSITION");
            SurfacePosition.SaveInto(node, end);
            foreach (ConfigNode note in node.GetNodes(StandingShipNotes.NodeName)) change(note);
            return SurfacePosition.LoadFrom(node);
        }

        internal static double Distance(CelestialBody body, double lat, double lon, double alt, Vessel v)
        {
            double along = SpawnCollisionDetector.SurfaceDistance(lat, lon, v.latitude, v.longitude, body.Radius);
            double up = v.altitude - alt;
            return Math.Sqrt(along * along + up * up);
        }

        // Upright on the ground, clear of everything, and off rails.
        internal static IEnumerator Spawn(Vessel host, double northMeters, string name, Action<Vessel> onLive, params string[] parts)
        {
            CelestialBody body = host.mainBody;
            double lat = host.latitude + northMeters / body.Radius * 180.0 / Math.PI, lon = host.longitude;
            double alt = LiveGround.ReadAltitude(body, lat, lon) + 1.5;
            Quaternion upright = Quaternion.Inverse(body.bodyTransform.rotation)
                * Quaternion.FromToRotation(Vector3.up, (Vector3)body.GetSurfaceNVector(lat, lon));
            uint pid = VesselSpawner.SpawnAtPosition(Author(host, name, parts), body, lat, lon, alt,
                Vector3d.zero, Planetarium.GetUniversalTime(),
                terminalState: TerminalState.Landed, surfaceRelativeRotation: upright);
            InGameAssert.IsTrue(pid != 0, name + " could not be spawned");
            Vessel ship = FlightRecorder.FindVesselByPid(pid);
            onLive(ship);
            float deadline = Time.time + LoadWaitSeconds;
            while (ship != null && (!ship.loaded || ship.packed) && Time.time < deadline)
                yield return null;
            InGameAssert.IsTrue(ship != null && ship.loaded && !ship.packed, name + " should load and come off rails");
        }

        // The parts one on top of the other, the first the root.
        internal static ConfigNode Author(Vessel host, string name, string[] parts)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(parts.Length);
            var nodes = new ConfigNode[parts.Length];
            Vector3 place = Vector3.zero;
            for (int i = 0; i < parts.Length; i++)
            {
                AvailablePart info = PartLoader.getPartInfoByName(parts[i]);
                var attached = new Dictionary<string, int>();
                if (i > 0)
                {
                    place += NodeOf(PartLoader.getPartInfoByName(parts[i - 1]), "top").position - NodeOf(info, "bottom").position;
                    attached["bottom"] = i - 1;
                }
                if (i + 1 < parts.Length) attached["top"] = i + 1;
                nodes[i] = GhostCoOrbitalRig.AuthorPartNode(info, ids[i], Math.Max(0, i - 1), place, attached, null, null);
            }
            Orbit o = host.orbit;
            return ProtoVessel.CreateVesselNode(name, VesselType.Probe,
                new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                    o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
        }

        private static AttachNode NodeOf(AvailablePart info, string id)
        {
            AttachNode node = info.partPrefab.attachNodes.FirstOrDefault(n => n.id == id);
            InGameAssert.IsNotNull(node, info.name + " has no node " + id);
            return node;
        }

        // Returns the height the ship is let go at.
        private static float SetDownOn(Vessel cargo, Vessel deck)
        {
            Vector3 up = ((Vector3)FlightGlobals.getUpAxis(deck.mainBody, deck.GetWorldPos3D())).normalized;
            InGameAssert.IsTrue(Physics.Raycast(deck.transform.position + 20f * up, -up, out RaycastHit hit, 40f,
                    LayerUtil.DefaultEquivalent, QueryTriggerInteraction.Ignore)
                && FlightGlobals.GetPartUpwardsCached(hit.collider.gameObject)?.vessel == deck,
                "nothing may stand between the sky and the deck");
            const float drop = 0.02f;
            float below = float.NegativeInfinity;
            foreach (Part part in cargo.parts)
                foreach (Collider c in part.GetComponentsInChildren<Collider>())
                {
                    if (!c.enabled || c.isTrigger) continue;
                    Vector3 lowest;
                    if (c is MeshCollider mesh && !mesh.convex)
                    {
                        // Its box, which reaches a little below it: ClosestPoint takes convex ones only.
                        Vector3 e = c.bounds.extents;
                        lowest = c.bounds.center
                            - (Mathf.Abs(up.x) * e.x + Mathf.Abs(up.y) * e.y + Mathf.Abs(up.z) * e.z) * up;
                    }
                    else
                        lowest = c.ClosestPoint(c.bounds.center - 50f * up);
                    below = Mathf.Max(below, Vector3.Dot(cargo.transform.position - lowest, up));
                }
            InGameAssert.IsTrue(!float.IsInfinity(below), "the small ship should have a collider");
            cargo.SetPosition(hit.point + (below + drop) * up);
            foreach (Part part in cargo.parts)
            {
                if (part.rb == null) continue;
                part.rb.velocity = deck.rootPart.rb.velocity;
                part.rb.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
            return drop;
        }

        internal static void Remove(Vessel ship)
        {
            if (ship == null || ship == FlightGlobals.ActiveVessel || ship.state == Vessel.State.DEAD) return;
            Guid id = ship.id;
            ship.Die();
            HighLogic.CurrentGame?.flightState?.protoVessels?.RemoveAll(p => p != null && p.vesselID == id);
        }
    }
}
