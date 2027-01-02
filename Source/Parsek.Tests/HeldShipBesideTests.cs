using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using HarmonyLib;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A held ship comes back exactly where it stood. What stood beside it in the world it was taken from does
    /// not keep it away, unless that has moved, is another launch, or came there later.
    /// </summary>
    [Collection("Sequential")]
    public class HeldShipBesideTests : IDisposable
    {
        private const double R = 600000.0;
        private const double Meter = 180.0 / (Math.PI * R);
        private const string ShipGuid = "11111111111111111111111111111111";
        private const string WreckGuid = "22222222222222222222222222222222";
        private const string OtherGuid = "33333333333333333333333333333333";
        private readonly List<string> logLines = new List<string>();
        private List<CapturedWorldVessel> worldNow = new List<CapturedWorldVessel>();

        public HeldShipBesideTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RewindVesselHold.ResetForTesting();
            RewindVesselHold.BodyRadiusForTesting = i => i == 1 ? R : double.NaN;
            RewindVesselHold.WorldNowForTesting = () => worldNow;
        }

        public void Dispose()
        {
            RewindVesselHold.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode Node(
            uint pid, string guid, double metersNorth = 0, string type = "Ship", string sit = "LANDED",
            string rot = "0,0,0,1", int body = 1)
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("persistentId", pid.ToString());
            v.AddValue("pid", guid);
            v.AddValue("name", "V" + pid);
            v.AddValue("type", type);
            v.AddValue("sit", sit);
            v.AddValue("lat", (1.5 + metersNorth * Meter).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            v.AddValue("lon", "-70.25");
            v.AddValue("alt", "66.5");
            v.AddValue("rot", rot);
            v.AddNode("ORBIT").AddValue("REF", body.ToString());
            v.AddNode("PART").AddValue("name", "mk1pod.v2");
            return v;
        }

        private static CapturedWorldVessel At(
            uint pid, string guid, double metersNorth = 0, string type = "Ship", string sit = "LANDED",
            string rot = "0,0,0,1", int body = 1)
            => CapturedWorldVessel.FromVesselNode(Node(pid, guid, metersNorth, type, sit, rot, body), isGhost: false);

        private static RewindVesselHold.Hold Held(uint pid = 10, string guid = ShipGuid, double metersNorth = 0)
            => new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, FirstClaimUT = 900, Evidence = "rescue", RecordingId = "r" },
                VesselName = "V" + pid, Snapshot = Node(pid, guid, metersNorth), HeldAtUT = 100,
            };

        private static uint[] Pids(IEnumerable<CapturedWorldVessel> ships) => ships.Select(b => b.Pid).ToArray();

        // ---- what is noted ----

        [Fact]
        public void WhatStandsNearIsNoted_NotItself_NotAFlag_NotWhatIsFarOrOnAnotherBody()
        {
            RewindVesselHold.Hold hold = Held();
            RewindVesselHold.NoteBesideLive(hold, new List<CapturedWorldVessel>
            {
                At(10, ShipGuid), At(20, WreckGuid, 2, "Debris"), At(21, OtherGuid, 1, "EVA"), At(22, OtherGuid, 1, "Flag"),
                At(23, OtherGuid, 250), At(24, OtherGuid, 2, body: 2), At(25, OtherGuid, 2, sit: "ORBITING"),
                At(26, OtherGuid, 4, "SpaceObject"),
            }, 100);
            Assert.Equal(new uint[] { 20, 21 }, Pids(hold.Beside));
            Assert.Null(hold.Beside[0].Node.GetNode("PART")); // the place alone is kept, not the ship
            Assert.Contains(logLines, l => l.Contains("[" + RewindVesselHold.Tag + "]") && l.Contains("stood beside 2 ship(s): pid=10"));
        }

        [Fact]
        public void TheNoteIsSavedWithTheHold_AndASaveWithoutOneReadsAsNothingBeside()
        {
            RewindVesselHold.Hold hold = Held();
            RewindVesselHold.NoteBesideLive(hold, new List<CapturedWorldVessel> { At(20, WreckGuid, 2, "Debris") }, 100);
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
            var node = new ConfigNode("PARSEK");
            RewindVesselHold.SaveInto(node);
            worldNow.Add(At(20, WreckGuid, 2, "Debris"));
            RewindVesselHold.Hold read = Assert.Single(RewindVesselHold.LoadFrom(node));
            Assert.Equal(new uint[] { 20 }, RewindVesselHold.StillBesideNow(read, 900).ToArray());

            var plain = new ConfigNode("PARSEK");
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Held() }, "test");
            RewindVesselHold.SaveInto(plain);
            Assert.DoesNotContain(RewindVesselHold.BesideNodeName, plain.ToString());
            Assert.Empty(RewindVesselHold.StillBesideNow(Assert.Single(RewindVesselHold.LoadFrom(plain)), 900));
        }

        // ---- who notes: a rewind, a Re-Fly or chain feed, a ship no flight recorded, a carried hold ----

        private static ProtoVessel Saved(uint pid, string guid, double metersNorth)
        {
            var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.persistentId = pid;
            pv.vesselID = new Guid(guid);
            pv.vesselName = "V" + pid;
            pv.vesselType = VesselType.Ship;
            pv.situation = Vessel.Situations.LANDED;
            pv.latitude = 1.5 + metersNorth * Meter;
            pv.longitude = -70.25;
            pv.rotation = new Quaternion(0f, 0f, 0f, 1f);
            pv.orbitSnapShot = (OrbitSnapshot)FormatterServices.GetUninitializedObject(typeof(OrbitSnapshot));
            pv.orbitSnapShot.ReferenceBodyIndex = 1;
            return pv;
        }

        [Fact]
        public void TheSavedWorldIsReadAsItStands()
        {
            CapturedWorldVessel ship = Assert.Single(RewindVesselHold.ReadSavedWorld(new List<ProtoVessel> { Saved(20, WreckGuid, 2) }));
            Assert.True(ship.IsOnSurface);
            Assert.Equal((20u, WreckGuid, 1, -70.25), (ship.Pid, ship.Guid, ship.BodyIndex, ship.Longitude));
            Assert.Equal("0,0,0,1", ship.Node.GetValue("rot"));
        }

        // catches: the second of two ships taken out in one pass reading a world the first has left.
        [Fact]
        public void TwoShipsARewindTakesOutTogether_NoteEachOther()
        {
            var world = new List<ProtoVessel> { Saved(10, ShipGuid, 0), Saved(20, WreckGuid, 2), Saved(30, OtherGuid, 900) };
            const string owner = "parsek.tests.heldbeside";
            var harmony = new Harmony(owner);
            harmony.Patch(AccessTools.Method(typeof(ProtoVessel), nameof(ProtoVessel.Save)),
                prefix: new HarmonyMethod(typeof(HeldShipBesideTests), nameof(SavePrefix)),
                transpiler: new HarmonyMethod(typeof(HeldShipBesideTests), nameof(EmptyBody)));
            List<RewindVesselHold.Hold> held;
            try
            {
                held = ParsekScenario.HoldWorldVessels(world, new List<ReFlyHoldEntry>
                {
                    new ReFlyHoldEntry { Pid = 10, LaunchGuid = ShipGuid, FirstClaimUT = 900, Evidence = "flies" },
                    new ReFlyHoldEntry { Pid = 20, LaunchGuid = WreckGuid, FirstClaimUT = 900, Evidence = "flies" },
                }, "test", out _, out _, heldAtUT: 100);
            }
            finally { harmony.UnpatchAll(owner); }
            Assert.Single(world);
            Assert.Equal(2, held.Count);
            Assert.Equal(new uint[] { 20 }, Pids(held[0].Beside));
            Assert.Equal(new uint[] { 10 }, Pids(held[1].Beside));
        }

        private static bool SavePrefix(ProtoVessel __instance, ConfigNode __0)
        {
            Node(__instance.persistentId, __instance.vesselID.ToString("N"), __instance.persistentId == 20 ? 2 : 0).CopyTo(__0);
            return false;
        }

        private static IEnumerable<CodeInstruction> EmptyBody(IEnumerable<CodeInstruction> body)
            => new[] { new CodeInstruction(OpCodes.Ret) };

        [Fact]
        public void AShipAFlightTakesOutLater_NotesOneHeldBeforeItToo()
        {
            worldNow = new List<CapturedWorldVessel> { At(20, WreckGuid, 2), At(21, OtherGuid, 3) };
            Assert.True(Keep(Held()));
            worldNow = new List<CapturedWorldVessel> { At(21, OtherGuid, 3) }; // the first one is gone by now
            Assert.True(Keep(Held(20, WreckGuid, 2)));
            Assert.Equal(new uint[] { 20, 21 }, Pids(RewindVesselHold.Holds[0].Beside));
            Assert.Equal(new uint[] { 21, 10 }, Pids(RewindVesselHold.Holds[1].Beside));

            // A ship that has come there since was not beside it.
            RewindVesselHold.ResetForTesting();
            RewindVesselHold.BodyRadiusForTesting = i => R;
            RewindVesselHold.WorldNowForTesting = () => new List<CapturedWorldVessel>();
            Assert.True(Keep(Held()));
            Assert.True(Keep(Held(20, WreckGuid, 2)));
            Assert.Empty(RewindVesselHold.Holds[1].Beside);

            bool Keep(RewindVesselHold.Hold h) => RewindVesselHold.KeepShipTakenFromTheWorld(
                h.Entry, h.VesselName, h.Snapshot, 200, "test", null, RewindVesselHold.ReadWorldNow);
        }

        [Fact]
        public void AWorldThatCannotBeRead_NotesNothing_AndStillHoldsTheShip()
        {
            RewindVesselHold.Hold h = Held();
            Assert.True(RewindVesselHold.KeepShipTakenFromTheWorld(h.Entry, h.VesselName, h.Snapshot, 200, "test", null,
                () => throw new InvalidOperationException("no world")));
            Assert.Empty(Assert.Single(RewindVesselHold.Holds).Beside);
            Assert.Contains(logLines, l => l.Contains("could not be read") && l.Contains("no world"));
        }

        [Fact]
        public void AShipNoFlightRecorded_NotesWhatTheWorldBeforeTheRewindHadBesideIt()
        {
            CapturedWorldVessel ship = At(10, ShipGuid);
            var d = new UnrecordedWorldVessels.CopyDecision { Vessel = ship };
            RewindVesselHold.Hold hold = RewindVesselHold.HoldForItsPlace(
                d, 100, new List<CapturedWorldVessel> { ship, At(20, WreckGuid, 2, "Debris") });
            Assert.Equal(new uint[] { 20 }, Pids(hold.Beside));
        }

        [Fact]
        public void AHoldALoadBringsOver_KeepsItsNote()
        {
            RewindVesselHold.Hold h = Held();
            h.Entry.Evidence = ReFlyInvokeHold.EvidenceFlies;
            h.Beside.Add(At(20, WreckGuid, 2));
            List<RewindVesselHold.Hold> carried = RewindVesselHold.CarryHolds(
                new List<RewindVesselHold.Hold> { h }, null, false, 500, new List<(uint pid, string guid)>());
            Assert.Equal(new uint[] { 20 }, Pids(Assert.Single(carried).Beside));
        }

        // ---- who is no obstacle at the release ----

        [Theory]
        [InlineData(20, WreckGuid, 2.0, "0,0,0,1", "Debris", true)]
        [InlineData(20, WreckGuid, 2.2, "0,0,0,1", "Debris", true)]   // settled a little
        [InlineData(20, WreckGuid, 2.6, "0,0,0,1", "Debris", false)]  // moved
        [InlineData(20, WreckGuid, 2.0, "0,0.1,0,0.995", "Debris", false)] // turned in its place
        [InlineData(20, OtherGuid, 2.0, "0,0,0,1", "Debris", false)]  // another launch of its craft
        [InlineData(99, OtherGuid, 2.0, "0,0,0,1", "Debris", false)]  // a stranger in the neighbour's place
        public void OnlyTheSameShipInTheSamePlaceIsNoObstacle(
            uint pid, string guid, double metersNorth, string rot, string type, bool free)
        {
            RewindVesselHold.Hold hold = Held();
            hold.Beside.Add(At(20, WreckGuid, 2, "Debris"));
            worldNow.Add(At(pid, guid, metersNorth, type, rot: rot));
            Assert.Equal(free, RewindVesselHold.StillBesideNow(hold, 900).Contains(pid));
        }

        [Fact]
        public void AKerbalMayTurnOnTheSpot_AndAShipSeenInTwoPlacesIsAnObstacle()
        {
            RewindVesselHold.Hold hold = Held();
            hold.Beside.Add(At(21, OtherGuid, 2, "EVA"));
            hold.Beside.Add(At(20, WreckGuid, 3));
            worldNow.Add(At(21, OtherGuid, 2, "EVA", rot: "0,1,0,0"));
            worldNow.Add(At(20, WreckGuid, 3));
            Assert.Equal(new uint[] { 20, 21 }, RewindVesselHold.StillBesideNow(hold, 900).OrderBy(p => p).ToArray());
            worldNow.Add(At(20, WreckGuid, 9)); // the live one has moved, the list of the last save has not
            Assert.Equal(new uint[] { 21 }, RewindVesselHold.StillBesideNow(hold, 900).ToArray());
        }

        // catches: a neighbour its own flight put back, with a new pid and launch id, read as a stranger.
        [Fact]
        public void ANeighbourPutBackByItsOwnFlight_IsStillTheNeighbour()
        {
            const string putBack = "44444444444444444444444444444444";
            RewindVesselHold.Hold hold = Held();
            hold.Beside.Add(At(20, WreckGuid, 2));
            worldNow.Add(At(77, putBack, 2));
            Assert.Empty(RewindVesselHold.StillBesideNow(hold, 900));
            VesselNameStore.ResetForTesting();
            VesselNameStore.AddLink(putBack, WreckGuid, VesselIdentityLinkKind.Spawn, "test");
            try
            {
                Assert.Equal(new uint[] { 77 }, RewindVesselHold.StillBesideNow(hold, 900).ToArray());
            }
            finally
            {
                VesselNameStore.ResetForTesting();
            }
        }

        [Fact]
        public void InOrbitTheNeighbourIsWhereItsOrbitHasIt()
        {
            CapturedWorldVessel near = At(20, WreckGuid, sit: "ORBITING");
            Vector3d? Place(CapturedWorldVessel v, double off) => new Vector3d(700000 + off, 0, 0);
            Assert.Contains(20u, RewindVesselHold.StillBeside(new[] { near }, new[] { At(20, WreckGuid, sit: "ORBITING") },
                i => R, v => Place(v, ReferenceEquals(v, near) ? 0 : 0.5)));
            Assert.Empty(RewindVesselHold.StillBeside(new[] { near }, new[] { At(20, WreckGuid, sit: "ORBITING") },
                i => R, v => Place(v, ReferenceEquals(v, near) ? 0 : 1.5)));
            Assert.Empty(RewindVesselHold.StillBeside(new[] { near }, new[] { At(20, WreckGuid, sit: "ORBITING") },
                i => R, v => null));
        }

        // ---- the question ----

        [Fact]
        public void TheyAreLeftOutOnlyWhileTheShipsOwnPlaceIsAskedAbout()
        {
            Assert.False(NotInTheWay.Has(20));
            Assert.True(NotInTheWay.Without(new HashSet<uint> { 20 }, () => NotInTheWay.Has(20) && !NotInTheWay.Has(21)));
            Assert.Throws<InvalidOperationException>(() => NotInTheWay.Without<bool>(
                new HashSet<uint> { 20 }, () => throw new InvalidOperationException()));
            Assert.False(NotInTheWay.Has(20));
            string code = Source("Controllers", "VesselSpawner.HeldShipPlace.cs");
            Assert.Contains("HashSet<uint> beside = RewindVesselHold.StillBesideNow(hold, ut);", code);
            Assert.Contains("site, lookBeside, beside);", code);
            Assert.Contains("= NotInTheWay.Without(beside, () => AskPlace(", code);
            Assert.Contains("return AskCopyOrbit(snapshot, body, asker, key, shipText, site, beside);", code);
            Assert.Contains("ResolveClearanceBeside(beside, Ask,", code);
        }

        [Theory]
        [InlineData(true, false, true)]    // less than 1 m of air to its neighbour, as it was: it stays
        [InlineData(true, true, false)]    // it would touch: a little along its orbit
        [InlineData(false, false, false)]  // no neighbour of its own: as any other ship
        public void InOrbitTheShipStaysBesideItsNeighbourUnlessTheyTouch(bool noted, bool touches, bool stays)
        {
            OrbitSpawnClearanceResult got = VesselSpawner.ResolveClearanceBeside(
                noted ? new HashSet<uint> { 20 } : new HashSet<uint>(),
                () => new OrbitSpawnClearanceResult
                {
                    Outcome = NotInTheWay.Has(20) ? OrbitSpawnClearanceOutcome.Clear : OrbitSpawnClearanceOutcome.PhaseShifted,
                },
                () => { Assert.False(NotInTheWay.Has(20)); return touches; });
            Assert.Equal(stays, !got.StateChanged);
        }

        // ---- what it was recorded beside ----

        private static Recording Ended(string id, double metersNorth, double endUT, string guid = ShipGuid, uint pid = 10)
            => new Recording
            {
                RecordingId = id, TreeId = "tree", VesselPersistentId = pid, RecordedVesselGuid = guid,
                TerminalStateValue = TerminalState.Landed, ExplicitStartUT = 0, ExplicitEndUT = endUT,
                TerminalPosition = new SurfacePosition
                    { body = "Kerbin", latitude = 1.5 + metersNorth * Meter, longitude = -70.25, altitude = 66.5 },
            };

        // catches: a pod with no recording named in its hold asking as a ship of no flight, so its own debris
        // and its base push it away.
        [Fact]
        public void AHeldShipAsksAsTheRecordingThatLeftItThere()
        {
            Recording Asker(RewindVesselHold.Hold h, params Recording[] recs) => VesselSpawner.RecordingThatLeftTheCopyThere(
                h, CapturedWorldVessel.FromVesselNode(h.Snapshot, isGhost: false), recs, "Kerbin", R);
            Recording own = Ended("own", 0, 50);
            Assert.Equal("tree", Asker(Held(), Ended("earlier", 0, 20), own, Ended("other", 0, 80, OtherGuid, 30)).TreeId);
            Assert.Same(own, Asker(Held(), Ended("earlier", 0, 20), own));
            Assert.Null(Asker(Held(), Ended("moved", 40, 50)));
            Assert.Null(Asker(Held(), Ended("other", 0, 50, OtherGuid, 30)));
            own.TerminalStateValue = TerminalState.Orbiting;
            Assert.Null(Asker(Held(), own));
        }

        private static string Source(string module, string file) => SourceScanText.ReadCode(System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", module, file));
    }
}
