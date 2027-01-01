using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight the end of the game cut short (todo FLIGHT-CUT-SHORT-HAS-NO-SHIP-AT-ITS-END,
    /// design-load-restores-the-save.md 4.4): the save written in flight holds the running
    /// recording with no ending and no end snapshot. A cold load at the Space Center commits it, and
    /// its ending is the ship as that same save holds it. Every fact runs the real OnLoad over the
    /// node the real save writer produced.
    /// </summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        private const double CutSaveUT = 41.0;
        private const string BoosterGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        // The flight as a save in flight writes it: no ending anywhere, the running recording with
        // its start look only, the booster with the snapshot of its separation.
        private static RecordingTree CutFlight()
        {
            RecordingTree tree = HeldFlight();
            tree.Recordings["rec_rocket"].VesselSnapshot = null;
            Recording booster = tree.Recordings["rec_booster"];
            booster.RecordedVesselGuid = BoosterGuid;
            booster.VesselSnapshot = SavedShip(12u, BoosterGuid, "FLYING", 700000.0, lat: 1.0);
            return tree;
        }

        private static ConfigNode SavedShip(
            uint pid, string guid, string sit, double sma, double ecc = 0.01, double lat = 7.5)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var n = new ConfigNode("VESSEL");
            n.AddValue("pid", guid);
            n.AddValue("persistentId", pid.ToString(ic));
            n.AddValue("name", "Mun Rocket");
            n.AddValue("type", "Ship");
            n.AddValue("sit", sit);
            n.AddValue("lat", lat.ToString("R", ic));
            n.AddValue("lon", "-74.5");
            n.AddValue("alt", "81234.5");
            n.AddValue("hgt", "4.5");
            n.AddValue("rot", "0,0,0,1");
            ConfigNode orbit = n.AddNode("ORBIT");
            orbit.AddValue("SMA", sma.ToString("R", ic));
            orbit.AddValue("ECC", ecc.ToString("R", ic));
            orbit.AddValue("INC", "6.5");
            orbit.AddValue("LPE", "30");
            orbit.AddValue("LAN", "40");
            orbit.AddValue("MNA", "0.5");
            orbit.AddValue("EPH", "41");
            orbit.AddValue("REF", "1");
            return n;
        }

        // The vessel list entry stock builds from such a node: its constructor and its Save need the
        // running game, so the entry carries its identity and the write goes through the seam.
        private static ProtoVessel SavedProtoVessel(ConfigNode n)
        {
            var pv = (ProtoVessel)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
            pv.vesselID = new Guid(n.GetValue("pid"));
            pv.persistentId = uint.Parse(n.GetValue("persistentId"), CultureInfo.InvariantCulture);
            pv.vesselModules = n;
            SetField(pv, "crew", n.GetNodes("PART").SelectMany(p => p.GetValues("crew")).Select(SavedKerbal).ToList());
            return pv;
        }

        // A roster kerbal of the save: one open flight log entry and one stored part.
        private static ProtoCrewMember SavedKerbal(string name)
        {
            var pcm = (ProtoCrewMember)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(ProtoCrewMember));
            SetField(pcm, "_name", name);
            pcm.flightLog = new FlightLog();
            pcm.flightLog.AddEntry(new FlightLog.Entry(0, "Orbit", "Kerbin"));
            var inventory = new ConfigNode("INVENTORY");
            inventory.AddValue("carriedBy", name);
            SetField(pcm, "inventoryNode", inventory);
            return pcm;
        }

        private static void SetField(object target, string field, object value)
        {
            System.Reflection.FieldInfo info = target.GetType().GetField(field,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public);
            Assert.NotNull(info);
            info.SetValue(target, value);
        }

        private static void WithKerbin(Action act)
        {
            var oldName = LiveVesselSnapshot.BodyNameResolverForTesting;
            var oldBody = LiveVesselSnapshot.BodyResolverForTesting;
            CelestialBody kerbin = BackgroundRecorderCharacterizationSupport.Body("Kerbin", false, 0.0);
            kerbin.Radius = 600000.0;
            LiveVesselSnapshot.BodyNameResolverForTesting = (int i, out string name) =>
            {
                name = i == 1 ? "Kerbin" : null;
                return i == 1;
            };
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody body) =>
            {
                body = name == "Kerbin" ? kerbin : null;
                return name == "Kerbin";
            };
            LiveVesselSnapshot.WriteSavedShipForTesting = (pv, node) => pv.vesselModules.CopyTo(node);
            try { act(); }
            finally
            {
                LiveVesselSnapshot.WriteSavedShipForTesting = null;
                LiveVesselSnapshot.BodyNameResolverForTesting = oldName;
                LiveVesselSnapshot.BodyResolverForTesting = oldBody;
            }
        }

        private static void SaveCut(HeldFolder folder, params ConfigNode[] ships)
        {
            SaveCut(folder, CutFlight(), ships);
        }

        private static void SaveCut(HeldFolder folder, RecordingTree flight, params ConfigNode[] ships)
        {
            PendingTreeSlot.StashPendingTree(flight, PendingTreeState.Limbo);
            folder.Next = UnwritableFlightMemberTests.Save();
            Assert.Null(UnwritableFlightMemberTests.SavedRecording(folder.Next, "rec_rocket").GetValue("terminalState"));
            Assert.False(File.Exists(folder.File("rec_rocket").Replace(".prec", "_vessel.craft")));
            folder.SaveUT = CutSaveUT;
            folder.ClockUT = 0.0;
            folder.AutoMerge = true;
            folder.SavedShips = ships.ToList();
        }

        private static Recording CommittedLeg(string id) => Committed(HeldTreeId).Recordings[id];

        /// <summary>One cold load of the cut flight at the Space Center.</summary>
        private void ResumeCut(Action check, params ConfigNode[] ships) => WithKerbin(() =>
        {
            using (var folder = new HeldFolder(this))
            {
                SaveCut(folder, ships);
                folder.Load(GameScenes.SPACECENTER, check);
            }
        });

        // The game ended in mid-flight.
        [Fact]
        public void FlightCutShort_ResumedAtSpaceCenter_EndsWithTheShipOfTheSave()
        {
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0));
                    Action check = () =>
                    {
                        Recording rocket = Committed(HeldTreeId).Recordings["rec_rocket"];
                        Assert.Equal(TerminalState.Orbiting, rocket.TerminalStateValue);
                        Assert.Equal("Kerbin", rocket.TerminalOrbitBody);
                        Assert.Equal(700000.0, rocket.TerminalOrbitSemiMajorAxis);
                        Assert.Equal(6.5, rocket.TerminalOrbitInclination);
                        Assert.Equal(41.0, rocket.TerminalOrbitEpoch);
                        Assert.True(WouldSpawn(rocket));
                        Assert.Equal("7.5", rocket.VesselSnapshot.GetValue("lat"));
                        Assert.Equal(CutSaveUT, rocket.EndUT);
                    };
                    folder.Load(GameScenes.SPACECENTER, check);
                    // The save and the files carry it to the next start.
                    folder.Load(GameScenes.SPACECENTER, check);
                }
            });
        }

        // On the ground: the place, its attitude and the ground under it, as leaving for the Space
        // Center there records them.
        [Fact]
        public void FlightCutShort_ShipOnTheGround_EndsLandedWithItsPlace()
        {
            ConfigNode ship = SavedShip(RocketPid, RocketGuid, "LANDED", 300000.0, ecc: 0.99);
            ship.SetValue("rot", "0.5,0.5,0.5,0.5");
            ResumeCut(() =>
            {
                Recording rocket = CommittedLeg("rec_rocket");
                Assert.Equal(TerminalState.Landed, rocket.TerminalStateValue);
                SurfacePosition at = rocket.TerminalPosition.Value;
                Assert.Equal("Kerbin", at.body);
                Assert.Equal(7.5, at.latitude);
                Assert.Equal(-74.5, at.longitude);
                Assert.Equal(81234.5, at.altitude);
                Assert.Equal(0.5f, at.rotation.w);
                Assert.True(at.rotationRecorded);
                Assert.Equal(SurfaceSituation.Landed, at.situation);
                Assert.Equal(81230.0, rocket.TerrainHeightAtEnd);
                Assert.Null(rocket.TerminalOrbitBody);
                Assert.True(WouldSpawn(rocket));
            }, ship);
        }

        // What is aboard at the end: the whole ship for the recording, and the parts it started with
        // for the supply run's own cargo record (no recorder is left to take either).
        [Fact]
        public void FlightCutShort_TakesTheCargoAndCrewOfTheSavedShip()
        {
            ConfigNode ship = SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0);
            AddTank(ship, 501u, 40.0);
            AddTank(ship, 999u, 7.0);
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    RecordingTree flight = CutFlight();
                    flight.Recordings["rec_rocket"].RouteRunManifest = new RouteRunCargoManifest
                    {
                        TransportPartPersistentIds = new List<uint> { 501u },
                        StartTransportResources = new Dictionary<string, ResourceAmount>
                        {
                            { "LiquidFuel", new ResourceAmount { amount = 90.0, maxAmount = 90.0 } },
                        },
                    };
                    SaveCut(folder, flight, ship);
                    folder.Load(GameScenes.SPACECENTER, () =>
                    {
                        Recording rocket = CommittedLeg("rec_rocket");
                        Assert.Equal(47.0, rocket.EndResources["LiquidFuel"].amount);
                        Assert.True(rocket.RouteRunManifest.IsComplete);
                        Assert.Equal(40.0, rocket.RouteRunManifest.EndTransportResources["LiquidFuel"].amount);
                        Assert.Equal(90.0, rocket.RouteRunManifest.StartTransportResources["LiquidFuel"].amount);
                    });
                }
            });
        }

        private static void AddTank(ConfigNode ship, uint pid, double amount)
        {
            ConfigNode part = ship.AddNode("PART");
            part.AddValue("name", "fuelTank");
            part.AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
            ConfigNode resource = part.AddNode("RESOURCE");
            resource.AddValue("name", "LiquidFuel");
            resource.AddValue("amount", amount.ToString("R", CultureInfo.InvariantCulture));
            resource.AddValue("maxAmount", "90");
        }

        // Falling: where it would have come down is not in the save. The mission ends in the air and
        // no ship appears there.
        [Fact]
        public void FlightCutShort_ShipFalling_EndsSubOrbitalAndNoShipAppears()
        {
            ResumeCut(() =>
            {
                Recording rocket = CommittedLeg("rec_rocket");
                Assert.Equal(TerminalState.SubOrbital, rocket.TerminalStateValue);
                Assert.Equal("Kerbin", rocket.TerminalOrbitBody);
                Assert.False(WouldSpawn(rocket));
                Assert.NotNull(rocket.GhostVisualSnapshot);
            }, SavedShip(RocketPid, RocketGuid, "FLYING", 400000.0, ecc: 0.6));
        }

        // A booster left in orbit has only the snapshot of its separation: it ends as it is in the
        // save too, as it does when the player leaves the flight.
        [Fact]
        public void FlightCutShort_BackgroundShip_EndsAtTheSaveNotAtItsSeparation()
        {
            ResumeCut(() =>
            {
                Recording booster = CommittedLeg("rec_booster");
                Assert.Equal(TerminalState.Orbiting, booster.TerminalStateValue);
                Assert.Equal(710000.0, booster.TerminalOrbitSemiMajorAxis);
                Assert.Equal("7.5", booster.VesselSnapshot.GetValue("lat"));
                Assert.Null(CommittedLeg("rec_fairing").TerminalStateValue);
            },
            SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0),
            SavedShip(12u, BoosterGuid, "ORBITING", 710000.0));
        }

        // No ship of the flight in the save (destroyed), or only another launch of the same craft.
        [Theory]
        [InlineData(null)]
        [InlineData(BoosterGuid)]
        public void FlightCutShort_ShipNotInTheSave_KeepsNoEnding(string otherLaunch)
        {
            ResumeCut(() =>
            {
                Recording rocket = CommittedLeg("rec_rocket");
                Assert.Null(rocket.TerminalStateValue);
                Assert.Null(rocket.VesselSnapshot);
                Assert.False(WouldSpawn(rocket));
            }, otherLaunch == null
                ? new ConfigNode[0]
                : new[] { SavedShip(RocketPid, otherLaunch, "ORBITING", 700000.0) });
        }

        // The recording does not end at the save, so the ship there is not the one at its end.
        [Theory]
        [InlineData(39.5, true)]
        [InlineData(38.0, false)]
        [InlineData(99.0, true)]
        [InlineData(101.0, false)]
        public void FlightCutShort_SaveNotAtTheRecordingsEnd_KeepsNoEnding(double saveUT, bool taken)
        {
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0));
                    folder.SaveUT = saveUT;
                    folder.Load(GameScenes.SPACECENTER, () =>
                    {
                        Recording rocket = CommittedLeg("rec_rocket");
                        Assert.Equal(taken, rocket.TerminalStateValue.HasValue);
                        Assert.Equal(taken ? Math.Max(40.0, saveUT) : 40.0, rocket.EndUT);
                    });
                }
            });
        }

        // A ship that spins on through time warp (PersistentRotation): the save closes its warp
        // section, but the orbit that began with the warp is written only when the warp ends, so
        // the recorded data stops at the start of the warp although the recorder ran to the save.
        // catches: that ship left with no ending, so it never comes back after a rewind.
        [Fact]
        public void FlightCutShort_SpinningShipInLongWarp_EndsWithTheShipOfTheSave()
        {
            var recorder = new FlightRecorder();
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.OrbitalCheckpoint,
                40.0, TrackSectionSource.Checkpoint);
            recorder.SetOnRailsStateForTesting(true, new OrbitSegment
            {
                startUT = 40.0, endUT = 40.0, bodyName = "Kerbin", semiMajorAxis = 700000.0,
                eccentricity = 0.01, epoch = 40.0, angularVelocity = new UnityEngine.Vector3(0f, 0.5f, 0f),
            });
            recorder.CheckpointOpenTrackSectionForSerialization(5000.0);
            Assert.Empty(recorder.OrbitSegments);
            RecordingTree flight = CutFlight();
            flight.Recordings["rec_rocket"].TrackSections.AddRange(recorder.TrackSections);
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, flight, SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0));
                    folder.SaveUT = 5000.0;
                    folder.Load(GameScenes.SPACECENTER, () =>
                    {
                        Recording rocket = CommittedLeg("rec_rocket");
                        Assert.Equal(TerminalState.Orbiting, rocket.TerminalStateValue);
                        Assert.Equal(5000.0, rocket.EndUT);
                        Assert.True(WouldSpawn(rocket));
                    });
                }
            });
        }

        // A ship that lost every recorded controller and has no command part is a wreck.
        [Fact]
        public void FlightCutShort_OnlyAWreckIsLeft_EndsDestroyed()
        {
            RecordingTree flight = CutFlight();
            flight.Recordings["rec_rocket"].Controllers = new List<ControllerInfo>
            {
                new ControllerInfo { type = "CrewedPod", partName = "mk1pod.v2", partPersistentId = 100000u },
            };
            ConfigNode wreck = SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0);
            wreck.AddNode("PART").AddValue("persistentId", "5");
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, flight, wreck);
                    folder.Load(GameScenes.SPACECENTER, () =>
                    {
                        Assert.Equal(TerminalState.Destroyed, CommittedLeg("rec_rocket").TerminalStateValue);
                        Assert.False(WouldSpawn(CommittedLeg("rec_rocket")));
                    });
                }
            });
        }

        // The game resumes the flight instead: nothing ends, the recorder goes on.
        [Fact]
        public void FlightCutShort_ResumedInFlight_TakesNoEnding()
        {
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0));
                    folder.ClockUT = CutSaveUT;
                    folder.Load(GameScenes.FLIGHT, () =>
                        Assert.Null(PendingTreeSlot.PendingTree.Recordings["rec_rocket"].TerminalStateValue));
                    Assert.DoesNotContain(logLines, l => l.Contains("[FlightCutShort]"));
                }
            });
        }

        // Pure: which recordings of a tree the save cut. Not one with an ending or seen destroyed, not
        // a vessel that flew on in a later recording, not what the committed copy already holds.
        [Fact]
        public void CollectRecordingsWithoutEnding_TheLastOpenRecordingOfEachShip()
        {
            RecordingTree tree = CutFlight();
            Func<RecordingTree, string[]> ids = committed => ParsekScenario
                .CollectRecordingsWithoutEnding(tree, committed).Select(r => r.RecordingId).OrderBy(i => i).ToArray();
            Assert.Equal(WholeFlight, ids(null));
            Assert.Equal(new[] { "rec_rocket" }, ids(CutFlight()));

            tree.Recordings["rec_booster"].TerminalStateValue = TerminalState.Landed;
            tree.Recordings["rec_fairing"].VesselDestroyed = true;
            Assert.Equal(new[] { "rec_rocket" }, ids(null));

            AddHeldLeg(tree, "rec_next", "Mun Rocket", RocketPid, 40.0);
            tree.Recordings["rec_rocket"].ChildBranchPointId = "bp";
            tree.Recordings["rec_next"].ParentBranchPointId = "bp";
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", UT = 40.0, Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "rec_rocket" },
                ChildRecordingIds = new List<string> { "rec_next" },
            });
            Assert.Equal(new[] { "rec_next" }, ids(null));
        }

        // catches: two recordings of one flight both taking the one ship of the save. The later one
        // has it; the earlier one, though it ended just before the save, keeps no ending.
        [Fact]
        public void SavedShip_GoesToTheLaterRecordingOfTheVesselOnly()
        {
            RecordingTree tree = CutFlight();
            Recording earlier = tree.Recordings["rec_rocket"];
            ConfigNode ship = SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0);
            Assert.Null(ParsekScenario.DescribeSavedShipRefusal(earlier, tree, ship, CutSaveUT, 40.0));

            AddHeldLeg(tree, "rec_next", "Mun Rocket", RocketPid, 40.0);
            tree.Recordings["rec_next"].RecordedVesselGuid = RocketGuid;

            Assert.Equal("its ship flew on in recording rec_next",
                ParsekScenario.DescribeSavedShipRefusal(earlier, tree, ship, CutSaveUT, 40.0));
            Assert.Null(ParsekScenario.DescribeSavedShipRefusal(
                tree.Recordings["rec_next"], tree, ship, CutSaveUT, CutSaveUT));
        }

        // A stand-in flies in the kerbal's seat: the end snapshot names the kerbal himself, as every
        // snapshot does, and carries the crew's inventories and open logs.
        [Fact]
        public void FlightCutShort_StandInAboard_TheSnapshotNamesTheKerbal()
        {
            ConfigNode ship = SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0);
            ConfigNode pod = ship.AddNode("PART");
            pod.AddValue("persistentId", "100000");
            pod.AddValue("crew", "Zelda Kerman");
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, ship);
                    ConfigNode entry = (folder.Next.GetNode("CREW_REPLACEMENTS") ?? folder.Next.AddNode("CREW_REPLACEMENTS"))
                        .AddNode("ENTRY");
                    entry.AddValue("original", "Jebediah Kerman");
                    entry.AddValue("replacement", "Zelda Kerman");
                    folder.Load(GameScenes.SPACECENTER, () =>
                    {
                        ConfigNode end = CommittedLeg("rec_rocket").VesselSnapshot;
                        Assert.Equal("Jebediah Kerman", end.GetNode("PART").GetValue("crew"));
                        Assert.Equal("Zelda Kerman", CrewInventorySnapshot.ReadFromSnapshot(end)["Jebediah Kerman"]
                            .GetValue("carriedBy"));
                        ConfigNode log = end.GetNode(CrewFlightLogSnapshot.NodeName).GetNode("KERBAL");
                        // The open log keeps the name of who flew (CrewFlightLogSnapshot).
                        Assert.Equal("Zelda Kerman", log.GetValue("name"));
                        Assert.Contains("Orbit", log.ToString());
                    });
                }
            });
        }

        // ---------------------------------------------------------------- a held flight

        // Set aside in the load of the save that held it in progress, back days later. The ends the
        // held-flight table gives (4.4) are the same as for a flight whose recordings had endings.
        [Theory]
        [InlineData(500000.0, true, true, false)]   // in the world: the recording adopts it
        [InlineData(5.0, false, false, true)]       // the flight is ahead: the ship appears at its end
        [InlineData(500000.0, false, false, false)] // gone meanwhile: history only
        public void FlightCutShort_HeldFlight_EndsWithTheShipOfTheSaveThatHeldIt(
            double returnUT, bool shipThere, bool adopted, bool appears)
        {
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0));
                    byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                    File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                    folder.Load(GameScenes.SPACECENTER, () => Assert.Null(Committed(HeldTreeId)));
                    string held = Assert.Single(TreeNodes(folder.Next, HeldTreeId)).ToString();

                    // Another load that cannot read it: written back unchanged. The ship has moved on.
                    folder.SavedShips = new List<ConfigNode>
                    {
                        SavedShip(RocketPid, RocketGuid, "LANDED", 300000.0, ecc: 0.99, lat: 60.0),
                    };
                    folder.SaveUT = returnUT;
                    folder.Load(GameScenes.SPACECENTER);
                    Assert.Equal(held, Assert.Single(TreeNodes(folder.Next, HeldTreeId)).ToString());

                    File.WriteAllBytes(folder.File("rec_rocket"), good);
                    if (!shipThere)
                        folder.World.Clear();
                    folder.Load(GameScenes.SPACECENTER, () =>
                    {
                        Recording rocket = CommittedLeg("rec_rocket");
                        Assert.Equal(TerminalState.Orbiting, rocket.TerminalStateValue);
                        Assert.Equal(700000.0, rocket.TerminalOrbitSemiMajorAxis);
                        Assert.Equal(CutSaveUT, rocket.EndUT);
                        Assert.Equal(adopted, rocket.VesselSpawned);
                        Assert.Equal(appears, WouldSpawn(rocket));
                        if (adopted || appears)
                            Assert.Equal("7.5", rocket.VesselSnapshot.GetValue("lat"));
                    });
                    Assert.Null(Assert.Single(TreeNodes(folder.Next, HeldTreeId)).GetNode("HELD_SHIP_ENDS"));
                }
            });
        }

        // The kept ships are one child a build that does not know them passes over: the tree reads
        // the same with and without it.
        [Fact]
        public void FlightCutShort_HeldNode_ReadsAsTheSameTreeWithoutTheKeptShips()
        {
            WithKerbin(() =>
            {
                using (var folder = new HeldFolder(this))
                {
                    SaveCut(folder, SavedShip(RocketPid, RocketGuid, "ORBITING", 700000.0));
                    File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                    folder.Load(GameScenes.SPACECENTER);
                    ConfigNode held = Assert.Single(TreeNodes(folder.Next, HeldTreeId));
                    ConfigNode without = held.CreateCopy();
                    Assert.NotNull(without.GetNode("HELD_SHIP_ENDS").GetNode("SHIP_END").GetNode("VESSEL"));
                    without.RemoveNodes("HELD_SHIP_ENDS");
                    var withShips = new ConfigNode("RECORDING_TREE");
                    RecordingTree.Load(held).Save(withShips);
                    var plain = new ConfigNode("RECORDING_TREE");
                    RecordingTree.Load(without).Save(plain);
                    Assert.Equal(plain.ToString(), withShips.ToString());
                }
            });
        }
    }
}
