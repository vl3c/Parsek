using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The view through a kerbal's eyes stays with that kerbal (owner, 2026-12-28, "Follow the kerbal
    /// everywhere"; design-far-watch.md 7.12): where he is in a recorded flight, V kerbal by kerbal, and the
    /// watch moving with him.
    /// </summary>
    [Collection("Sequential")]
    public class WatchKerbalFollowTests : IDisposable
    {
        private const string TreeId = "tree";
        private const string Jeb = "Jebediah Kerman", Bill = "Bill Kerman";
        private const uint Pod = 11, Lab = 12;

        private readonly List<string> logLines = new List<string>();
        private readonly Func<bool> prevJump = RewatchHooks.JumpFollowActive;

        public WatchKerbalFollowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        public void Dispose()
        {
            RewatchHooks.JumpFollowActive = prevJump;
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
        }

        // A snapshot of parts: (name, pid, kerbals).
        private static ConfigNode Ship(params (string name, uint pid, string[] crew)[] parts)
        {
            var ship = new ConfigNode("VESSEL");
            foreach ((string name, uint pid, string[] crew) in parts)
            {
                ConfigNode part = ship.AddNode("PART");
                part.AddValue("name", name);
                part.AddValue("persistentId", pid.ToString());
                foreach (string kerbal in crew) part.AddValue("crew", kerbal);
            }
            return ship;
        }

        private static ConfigNode PodWith(params string[] crew) => Ship(("pod", Pod, crew));

        private static CrewSeating At(double ut, params (uint pid, int seat, string kerbal)[] seats) => new CrewSeating
        {
            UT = ut,
            Seats = seats.Select(s => new CabinSeat { PartPid = s.pid, Seat = s.seat, Kerbal = s.kerbal }).ToList()
        };

        private static Recording Row(string id, double start, double end, ConfigNode snapshot, params CrewSeating[] seats)
            => new Recording
            {
                RecordingId = id, VesselName = "V_" + id, TreeId = TreeId, RecordedVesselGuid = id.PadRight(32, '0'),
                ExplicitStartUT = start, ExplicitEndUT = end, GhostVisualSnapshot = snapshot,
                CrewSeatings = seats.Length > 0 ? seats.ToList() : null,
                Points = new List<TrajectoryPoint> { new TrajectoryPoint { ut = start }, new TrajectoryPoint { ut = end } },
            };

        private static Recording Eva(string id, double start, double end, string kerbal, string standIn = null)
        {
            Recording row = Row(id, start, end, Ship(("kerbalEVA", 77, new[] { kerbal })));
            row.EvaCrewName = standIn ?? kerbal;
            return row;
        }

        // Out and back in: the ship until 100, Jeb outside until 200 beside the ship with Bill, both aboard after.
        private static List<Recording> OutAndBackIn() => new List<Recording>
        {
            Row("a0", 0, 100, PodWith(Jeb, Bill), At(0.2, (Pod, 0, Jeb), (Pod, 1, Bill))),
            Row("a1", 100, 200, PodWith(Bill), At(100.2, (Pod, 1, Bill))),
            Eva("b0", 100, 200, Jeb),
            Row("a2", 200, 300, PodWith(Jeb, Bill), At(200.2, (Pod, 0, Jeb), (Pod, 1, Bill))),
        };

        private static WatchKerbalItinerary Read(string kerbal, IReadOnlyList<Recording> rows, int ship = 0,
            List<RecordingSupersedeRelation> supersedes = null)
            => WatchKerbalItinerary.Read(kerbal, TreeId, ship, rows,
                row => GhostPlaybackLogic.ResolveSupersedeIndex(row, rows, supersedes) != row, name => name);

        private static int RowAt(WatchKerbalItinerary itinerary, double ut)
            => itinerary.TryAt(ut, out KerbalStay stay) ? stay.Row : -1;

        // ---- where he is ----

        [Fact]
        public void OutOfTheHatchAndBackIn()
        {
            WatchKerbalItinerary jeb = Read(Jeb, OutAndBackIn()), bill = Read(Bill, OutAndBackIn());
            double[] moments = { 0, 0.1, 50, 99.9, 100, 199.9, 200, 200.1, 299.9, 300, -1 };
            Assert.Equal(new[] { 0, 0, 0, 0, 2, 2, 3, 3, 3, -1, -1 }, moments.Select(ut => RowAt(jeb, ut)));
            Assert.Equal(new[] { 0, 0, 0, 0, 1, 1, 3, 3, 3, -1, -1 }, moments.Select(ut => RowAt(bill, ut)));
            Assert.Empty(Read("Bob Kerman", OutAndBackIn()).Stays);
        }

        // catches: a kerbal in an outside seat, whom the recorded seats leave out, lost on his rover.
        [Fact]
        public void InAnOutsideSeat_HeIsAPartOfTheShip()
        {
            var rows = new List<Recording>
            {
                Eva("b0", 100, 150, Jeb),
                Row("rover", 150, 200, Ship(("probe", 5, new string[0]), ("kerbalEVA", 77, new[] { Jeb }), ("pod", Pod, new[] { Bill })),
                    At(150.2, (Pod, 0, Bill))),
            };
            Assert.Equal(1, RowAt(Read(Jeb, rows), 150));
            Assert.Equal(1, RowAt(Read(Jeb, rows), 199));
        }

        // catches: the ship that started with him aboard hiding that he went out later (a flight without seats),
        // or taking him back when his own row ends.
        [Fact]
        public void WithoutRecordedSeats_HisOwnEvaComesBeforeTheShipHeStartedOn()
        {
            var rows = new List<Recording> { Row("ship", 0, 300, PodWith(Jeb)), Eva("eva", 100, 200, Jeb) };
            WatchKerbalItinerary jeb = Read(Jeb, rows);
            Assert.Equal(new[] { 0, 1, -1 }, new[] { 50.0, 150.0, 250.0 }.Select(ut => RowAt(jeb, ut)));
        }

        private static Recording CutFrom(Recording first, string id, double start, double end, params CrewSeating[] seats)
        {
            Recording piece = Row(id, start, end, first.GhostVisualSnapshot.CreateCopy(), seats);
            first.ChainId = piece.ChainId = "chain-" + first.RecordingId;
            first.ChainIndex = 0;
            piece.ChainIndex = 1;
            piece.RecordedVesselGuid = first.RecordedVesselGuid;
            return piece;
        }

        // His pod leaves the ship he started on at 100, and the ship's own row flies on.
        // catches: the ship keeping him until its seats are read again, up to a second later.
        [Fact]
        public void HisPartSeparates_HeIsOnTheNewShipAtOnce()
        {
            var rows = new List<Recording>
            {
                Row("ship", 0, 300, PodWith(Jeb), At(0.2, (Pod, 0, Jeb)), At(100.6)),
                Row("lander", 100, 300, PodWith(Jeb), At(100.6, (Pod, 0, Jeb))),
            };
            WatchKerbalItinerary jeb = Read(Jeb, rows);
            Assert.Equal(new[] { 0, 1, 1, 1 }, new[] { 99.9, 100.0, 100.3, 101.0 }.Select(ut => RowAt(jeb, ut)));
        }

        // catches: the later piece of the ship's cut row, which opens with a copy of the first snapshot, taking him back.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AfterHisPartSeparated_ALaterPieceOfTheOldShipDoesNotHaveHim(bool outsideSeat)
        {
            ConfigNode With() => outsideSeat ? Ship(("probe", 5, new string[0]), ("kerbalEVA", 77, new[] { Jeb })) : PodWith(Jeb);
            Recording ship = Row("ship", 0, 200, With());
            var rows = new List<Recording> { ship, CutFrom(ship, "ship2", 200, 400), Row("lander", 100, 300, With()) };
            WatchKerbalItinerary jeb = Read(Jeb, rows);
            Assert.Equal(new[] { 0, 2, 2, -1 }, new[] { 50.0, 150.0, 250.0, 350.0 }.Select(ut => RowAt(jeb, ut)));
        }

        // The mirror: he never left, so the later piece has him to its end, with recorded seats and without.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACutRow_KeepsHimWhenHeStayed(bool seats)
        {
            CrewSeating[] first = seats ? new[] { At(0.2, (Pod, 0, Jeb)) } : new CrewSeating[0];
            CrewSeating[] carried = seats ? new[] { At(200, (Pod, 0, Jeb)) } : new CrewSeating[0];
            Recording ship = Row("ship", 0, 200, PodWith(Jeb, Bill), first);
            var rows = new List<Recording> { ship, CutFrom(ship, "ship2", 200, 400, carried), Row("probe", 100, 400, PodWith()) };
            WatchKerbalItinerary jeb = Read(Jeb, rows);
            Assert.Equal(new[] { 0, 0, 1, 1, -1 }, new[] { 50.0, 199.9, 200.0, 399.0, 400.0 }.Select(ut => RowAt(jeb, ut)));
        }

        // catches: a cut between the separation and the next look at the seats, whose carried seats still have him.
        [Fact]
        public void ACutRightAfterTheSeparation_DoesNotTakeHimBack()
        {
            Recording ship = Row("ship", 0, 100.3, PodWith(Jeb), At(0.2, (Pod, 0, Jeb)));
            var rows = new List<Recording>
            {
                ship, CutFrom(ship, "ship2", 100.3, 400, At(100.3, (Pod, 0, Jeb)), At(100.6)),
                Row("lander", 100, 300, PodWith(Jeb), At(100.6, (Pod, 0, Jeb))),
            };
            WatchKerbalItinerary jeb = Read(Jeb, rows);
            Assert.Equal(new[] { 2, 2, 2 }, new[] { 100.1, 100.4, 100.7 }.Select(ut => RowAt(jeb, ut)));
        }

        private const string Tom = "Tomlock Kerman";

        private static ConfigNode TomFor(string kerbal, ConfigNode ship)
        {
            ship.AddNode(KerbalsModule.SeatedStandInNodeName).AddValue("seat", kerbal + "|" + Tom);
            return ship;
        }

        // Jeb in the pod, Tom, who holds Jeb's place at home, in the lab: both aboard until Tom goes out at 100.
        // The snapshots have Jeb's name for both. named: the seats say who is who, as since 1.0.7.
        private static List<Recording> BothAboardThenTomGoesOut(bool named)
        {
            CrewSeating Seats(double ut, bool tomAboard)
            {
                CrewSeating seats = tomAboard ? At(ut, (Pod, 0, Jeb), (Lab, 0, Jeb)) : At(ut, (Pod, 0, Jeb));
                seats.NamesStandIns = named;
                if (named && tomAboard)
                {
                    seats.Seats[1].Kerbal = Tom;
                    seats.Seats[1].StandsInFor = Jeb;
                }
                return seats;
            }
            Recording eva = Eva("eva", 100, 200, Jeb, standIn: Tom);
            TomFor(Jeb, eva.GhostVisualSnapshot);
            ConfigNode Station() => TomFor(Jeb, Ship(("pod", Pod, new[] { Jeb }), ("lab", Lab, new[] { Jeb })));
            return new List<Recording>
            {
                Row("s0", 0, 100, Station(), Seats(0.2, true)),
                Row("s1", 100, 200, Ship(("pod", Pod, new[] { Jeb }), ("lab", Lab, new string[0])), Seats(100.2, false)),
                eva,
                Row("s2", 200, 300, Station(), Seats(200.2, true)),
            };
        }

        // catches: the view losing the stand-in at the hatch, or going out with him while Jeb is the one watched.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AKerbalAndHisStandIn_BothAboard_AreTwoKerbals(bool named)
        {
            double[] moments = { 0, 50, 100, 150, 200, 250 };
            List<Recording> rows = BothAboardThenTomGoesOut(named);
            Assert.Equal(new[] { 0, 0, 2, 2, 3, 3 }, moments.Select(ut => RowAt(Read(Tom, rows), ut)));
            Assert.Equal(new[] { 0, 0, 1, 1, 3, 3 }, moments.Select(ut => RowAt(Read(Jeb, rows), ut)));
        }

        // catches: the stand-in in the outside seat taken for the kerbal in the pod, whom the snapshot lists after him.
        [Fact]
        public void TheSeatsTellWhoIsOutside()
        {
            ConfigNode rover = TomFor(Jeb, Ship(("pod", Pod, new[] { Jeb }), ("kerbalEVA", 77, new[] { Jeb })));
            CrewSeating seats = At(0.2, (Pod, 0, Jeb));
            seats.NamesStandIns = true;
            WatchMountedCamera eyes = Assert.Single(WatchKerbalView.ReadKerbalCameras(rover, n => n, "Rover", 60f, seats));
            Assert.Equal((Tom, "EVA, " + Tom), (eyes.Kerbal, eyes.Name));
            var rows = new List<Recording> { Row("rover", 0, 100, rover, seats) };
            Assert.Equal(new[] { 0, 0 }, new[] { Jeb, Tom }.Select(kerbal => RowAt(Read(kerbal, rows), 50)));
        }

        // A flight from before the snapshots kept the stand-ins: all it has of him is the name on his EVA.
        [Fact]
        public void WithoutARecordOfTheStandIn_HeIsTheKerbalHeStandsInFor()
        {
            var rows = new List<Recording>
            {
                Row("ship", 0, 100, PodWith(Jeb), At(0, (Pod, 0, Jeb))), Eva("eva", 100, 200, Jeb, standIn: Tom),
            };
            Assert.Equal(1, RowAt(Read(Jeb, rows), 150));
        }

        [Fact]
        public void LeftOut_ReplacedRows_OtherFlights_AndOtherShipsOfALoop()
        {
            List<Recording> rows = OutAndBackIn();
            Recording again = Eva("b1", 100, 200, Jeb), foreign = Eva("c0", 100, 200, Jeb);
            foreign.TreeId = "other";
            rows.Add(again);
            rows.Add(foreign);
            var replaced = new List<RecordingSupersedeRelation>
                { new RecordingSupersedeRelation { OldRecordingId = "b0", NewRecordingId = "b1" } };
            Assert.Equal(4, RowAt(Read(Jeb, rows, supersedes: replaced), 150));

            Recording second = Eva(ShipRowId.Of("b0", 1), 100, 200, Jeb);
            rows.Add(second);
            Assert.Equal(6, RowAt(Read(Jeb, rows, ship: 1), 150));
            Assert.Single(Read(Jeb, rows, ship: 1).Stays);
        }

        // catches: a gap between two rows (the seats are read a moment after a ship's row starts) read as lost.
        [Fact]
        public void TheNextStay_IsFoundAMomentAhead()
        {
            var rows = new List<Recording> { Eva("b0", 0, 100, Jeb), Row("ship", 100, 200, PodWith(Bill), At(100.6, (Pod, 0, Jeb))) };
            WatchKerbalItinerary jeb = Read(Jeb, rows);
            Assert.Equal(-1, RowAt(jeb, 100.1));
            Assert.True(jeb.TryNext(100.1, 2, out KerbalStay stay));
            Assert.Equal((1, 100.6), (stay.Row, stay.FromUT));
            Assert.False(jeb.TryNext(100.1, 0.4, out _));
            Assert.False(jeb.TryNext(100.6, 1000, out _));
        }

        // ---- V, kerbal by kerbal ----

        private static List<WatchMountedCamera> Views(ConfigNode ship, params (uint pid, int seat, string kerbal)[] seats)
        {
            var views = new List<WatchMountedCamera>();
            foreach (GhostCabinSpec cabin in GhostCabinRules.ReadCabins(ship, n => n, n => n == "kerbalEVA" ? null : n + "Internal", At(0, seats)))
                views.AddRange(GhostCabinRules.ViewsOf(cabin).Select(view => WatchCabinView.EntryOf(view, 60f)));
            views.AddRange(WatchKerbalView.ReadKerbalCameras(ship, n => n, "Ship", 60f));
            return views;
        }

        private static readonly ConfigNode TwoCabins =
            Ship(("pod", Pod, new string[0]), ("lab", Lab, new string[0]), ("kerbalEVA", 77, new[] { "Bob Kerman" }));

        [Fact]
        public void EachKerbalIsAStop_CabinByCabin_ThenThoseOutside()
        {
            List<WatchMountedCamera> views = Views(TwoCabins, (Lab, 1, "Val"), (Pod, 2, Bill), (Pod, 0, Jeb));
            Assert.Equal(new[] { "IVA, " + Jeb, "IVA, " + Bill, "IVA, Val", "EVA, Bob Kerman" }, views.Select(v => v.Name));
            Assert.Equal(new[] { 0, 1, 2, 3 }, views.Select(v => WatchMountedCameraRules.IndexOf(views, v)));
            // One cabin, so V between two of its kerbals keeps it standing.
            Assert.True(views[0].Cabin.SameCabin(views[1].Cabin));
        }

        // catches: the view staying in a seat its kerbal left, or going to whoever sits there now.
        [Fact]
        public void HeChangesSeatOrCabin_TheChoiceGoesWithHim()
        {
            WatchMountedCamera jeb = Views(TwoCabins, (Pod, 0, Jeb), (Pod, 1, Bill))[0];
            List<WatchMountedCamera> swapped = Views(TwoCabins, (Pod, 0, Bill), (Pod, 1, Jeb));
            Assert.Equal(Jeb, swapped[WatchMountedCameraRules.IndexOf(swapped, jeb)].Kerbal);
            List<WatchMountedCamera> moved = Views(TwoCabins, (Pod, 0, Bill), (Lab, 0, Jeb));
            Assert.Equal((Jeb, Lab), (moved[WatchMountedCameraRules.IndexOf(moved, jeb)].Kerbal,
                moved[WatchMountedCameraRules.IndexOf(moved, jeb)].PartPid));
            List<WatchMountedCamera> gone = Views(TwoCabins, (Pod, 0, Bill));
            Assert.Equal(-1, WatchMountedCameraRules.IndexOf(gone, jeb));
        }

        // catches: V stuck between two seats that carry one name (a kerbal and the stand-in who came for them).
        [Fact]
        public void TwoSeatsWithOneName_AreTwoStops()
        {
            List<WatchMountedCamera> views = Views(PodWith(), (Pod, 0, Jeb), (Pod, 1, Jeb));
            Assert.Equal(new[] { 0, 1 }, views.Select(v => WatchMountedCameraRules.IndexOf(views, v)));
            GhostCabinRules.FitToInterior(views[1].Cabin, 2, out int viewer);
            Assert.Equal(1, viewer);
        }

        // ---- the watch goes with him ----

        private sealed class Rig : IDisposable
        {
            internal readonly WatchModeController Watch;
            internal readonly GhostPlaybackEngine Engine;
            internal readonly List<int> Transfers = new List<int>();
            internal string Viewed;
            internal bool Refuses;
            private double ut;
            private float real;
            private readonly Func<double> prevUT = WatchModeController.CurrentUTNow;
            private readonly Func<float> prevReal = WatchModeController.RealtimeNow;

            internal Rig(List<Recording> rows, string viewed, params int[] ghosts)
            {
                var tree = new RecordingTree { Id = TreeId };
                foreach (Recording r in rows)
                {
                    tree.Recordings[r.RecordingId] = r;
                    RecordingStore.AddCommittedInternal(r);
                }
                RecordingStore.AddCommittedTreeForTesting(tree);
                var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
                Engine = new GhostPlaybackEngine(null);
                typeof(ParsekFlight).GetField("engine", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(host, Engine);
                Watch = new WatchModeController(host);
                Viewed = viewed;
                Watch.ViewedKerbalForTesting = () => Viewed;
                Watch.KerbalFollowTransferForTesting = row =>
                {
                    if (Refuses) return false;
                    Transfers.Add(row);
                    WatchRow(row);
                    return true;
                };
                foreach (int ghost in ghosts) Ghost(ghost);
                WatchRow(0);
                Set("watchedIdentityGuid", rows[0].RecordedVesselGuid);
                WatchModeController.CurrentUTNow = () => ut;
                WatchModeController.RealtimeNow = () => real;
            }

            internal void Ghost(int row) => Engine.ghostStates[row] = new GhostPlaybackState();

            internal void WatchRow(int row)
            {
                Set("watchedRecordingIndex", row);
                Set("watchedRecordingId", RecordingStore.CommittedRecordings[row].RecordingId);
            }

            private void Set(string field, object value) => typeof(WatchModeController)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Watch, value);

            internal bool OnHisWay => (bool)typeof(WatchModeController)
                .GetField("kerbalOnHisWay", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Watch);

            internal bool ChangingRows => (bool)typeof(WatchModeController)
                .GetProperty("KerbalIsChangingRows", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(Watch);

            // What EnterWatchMode does to the follow when the player steps to another ship.
            internal void PlayerSwitchesTo(int row)
            {
                typeof(WatchModeController).GetMethod("ResetKerbalFollow", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(Watch, null);
                WatchRow(row);
            }

            internal bool Frame(double atUT, float atReal)
            {
                ut = atUT;
                real = atReal;
                return Watch.TryFollowKerbal();
            }

            public void Dispose()
            {
                WatchModeController.CurrentUTNow = prevUT;
                WatchModeController.RealtimeNow = prevReal;
            }
        }

        [Fact]
        public void TheWatchGoesOutWithHim_AndBackIn()
        {
            List<Recording> rows = OutAndBackIn();
            using (var rig = new Rig(rows, Jeb, 0, 1, 2, 3))
            {
                Assert.False(rig.Frame(50, 1f));
                Assert.True(rig.Frame(100.02, 2f));
                Assert.Equal(rows[2].RecordedVesselGuid, rig.Watch.WatchedIdentityGuid);
                Assert.False(rig.Frame(150, 3f));
                Assert.True(rig.Frame(200.02, 4f));
                Assert.False(rig.Frame(250, 5f));
                Assert.Equal(new[] { 2, 3 }, rig.Transfers);
                Assert.Equal(rows[3].RecordedVesselGuid, rig.Watch.WatchedIdentityGuid);
                Assert.Contains(logLines, l => l.Contains("[CameraFollow]") && l.Contains("'" + Jeb + "' from=#0 a0 to=#2 b0"));
            }
        }

        // catches: the view dropped, and the watch left with the empty ship, when his pod separates.
        [Fact]
        public void HisPartSeparates_TheWatchGoesWithIt()
        {
            List<Recording> Rows() => new List<Recording>
            {
                Row("ship", 0, 300, PodWith(Jeb), At(0.2, (Pod, 0, Jeb)), At(100.6)),
                Row("lander", 100, 300, PodWith(Jeb), At(100.6, (Pod, 0, Jeb))),
            };
            using (var rig = new Rig(Rows(), Jeb, 0, 1))
            {
                Assert.False(rig.Frame(97, 1f));
                Assert.False(rig.ChangingRows);
                Assert.False(rig.Frame(99.5, 2f));
                Assert.True(rig.ChangingRows);
                Assert.True(rig.Frame(100.02, 3f));
                Assert.False(rig.Frame(103, 4f));
                Assert.Equal(new[] { 1 }, rig.Transfers);
            }
            RecordingStore.ResetForTesting();
            // Its ghost is late: he is waited for, with the separation left open for the follow of the controllers.
            using (var rig = new Rig(Rows(), Jeb, 0))
            {
                rig.Frame(99.5, 2f);
                Assert.False(rig.Frame(100.02, 3f));
                Assert.True(rig.ChangingRows);
                rig.Ghost(1);
                Assert.True(rig.Frame(100.3, 3.3f));
            }
        }

        // The other kerbal's eyes, and any view that is nobody's, stay with the ship as before.
        [Fact]
        public void AnyOtherView_StaysWithTheShip()
        {
            using (var rig = new Rig(OutAndBackIn(), null, 0, 1, 2, 3))
            {
                Assert.False(rig.Frame(50, 1f));
                Assert.False(rig.Frame(100.02, 2f));
                Assert.Empty(rig.Transfers);
            }
            using (var rig = new Rig(OutAndBackIn(), Bill, 0, 1, 2, 3))
            {
                Assert.False(rig.Frame(50, 1f));
                Assert.True(rig.Frame(100.02, 2f));
                Assert.Equal(new[] { 1 }, rig.Transfers);
            }
        }

        // catches: the ship's own hand-over at its end taking the watch away from him.
        [Fact]
        public void AtTheShipsEnd_HisRowIsTheNextTarget()
        {
            List<Recording> rows = OutAndBackIn();
            using (var rig = new Rig(rows, Jeb, 0, 1, 2, 3))
            {
                rig.Frame(50, 1f);
                Assert.False(rig.Frame(99.99, 2f));
                WatchModeController.CurrentUTNow = () => 100.02;
                Assert.Equal(2, rig.Watch.FindNextWatchTarget(0, rows[0]));
                rig.Viewed = null;
                Assert.Equal(-1, rig.Watch.FindNextWatchTarget(0, rows[0]));
            }
        }

        [Fact]
        public void HisGhostIsNotThereYet_TheViewWaits_ThenGoes_OrGivesUp()
        {
            using (var rig = new Rig(OutAndBackIn(), Jeb, 0, 1))
            {
                rig.Frame(50, 1f);
                Assert.False(rig.Frame(100.02, 2f));
                Assert.True(rig.OnHisWay);
                rig.Ghost(2);
                Assert.True(rig.Frame(100.3, 2.3f));
                Assert.False(rig.OnHisWay);
            }
            RecordingStore.ResetForTesting();
            using (var rig = new Rig(OutAndBackIn(), Jeb, 0, 1, 2))
            {
                rig.Refuses = true;
                rig.Frame(50, 1f);
                Assert.False(rig.Frame(100.02, 2f));
                Assert.False(rig.Frame(104, 6.9f));
                Assert.True(rig.OnHisWay);
                Assert.False(rig.Frame(104.2, 7.1f));
                Assert.False(rig.OnHisWay);
                // Given up: a ghost that comes later no longer pulls the camera away.
                rig.Refuses = false;
                Assert.False(rig.Frame(110, 13f));
                Assert.Empty(rig.Transfers);
                Assert.Contains(logLines, l => l.Contains("no longer follows the kerbal") && l.Contains("gave up on #2"));
            }
        }

        // catches: [ and ] or a Profile jump taken back in the next frame.
        [Fact]
        public void ThePlayersSwitch_AndAProfileJump_Win()
        {
            using (var rig = new Rig(OutAndBackIn(), Jeb, 0, 1, 2, 3))
            {
                rig.Frame(50, 1f);
                rig.Frame(100.02, 2f);
                rig.PlayerSwitchesTo(1);
                Assert.False(rig.Frame(150, 3f));
                // Back on his row he is followed again.
                rig.PlayerSwitchesTo(2);
                Assert.False(rig.Frame(160, 4f));
                Assert.True(rig.Frame(200.02, 5f));
            }
            RecordingStore.ResetForTesting();
            using (var rig = new Rig(OutAndBackIn(), Jeb, 0, 1, 2, 3))
            {
                rig.Frame(50, 1f);
                RewatchHooks.JumpFollowActive = () => true;
                Assert.False(rig.Frame(100.02, 2f));
                RewatchHooks.JumpFollowActive = null;
                Assert.False(rig.Frame(101, 3f));
                Assert.Empty(rig.Transfers);
            }
        }

        // catches: at high warp his next ghost hidden until the watch has to move to it.
        [Fact]
        public void HisNextRow_IsBuiltAheadOfTimeAtHighWarp()
        {
            using (var rig = new Rig(OutAndBackIn(), Jeb, 0))
            {
                Assert.Equal(-1, rig.Watch.KerbalRowForWarp(0, 40));
                rig.Frame(40, 1f);
                Assert.Equal(2, rig.Watch.KerbalRowForWarp(0, 40));
                Assert.Equal(-1, rig.Watch.KerbalRowForWarp(1, 40));
                rig.Viewed = null;
                rig.Frame(41, 2f);
                Assert.Equal(-1, rig.Watch.KerbalRowForWarp(0, 41));
            }
        }

        // The kerbal is asked first, in the frame and at a row's end; a switch by the player lets go of him.
        [Fact]
        public void SourceGate_TheFollowRunsBeforeTheShipsOwn()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string update = FarWatchSource.Body(watch, "internal void UpdateWatchCamera()");
            Before(update, "if (ProcessWatchEndHoldTimer())", "if (TryFollowKerbal())");
            Before(update, "if (TryFollowKerbal())", "TryFollowControlAtContinuingSplit()");
            // A split he is taken away by stays open until he is followed or given up.
            Before(update, "if (!KerbalIsChangingRows)", "ResetControlSplitFollow(watchedRecordingId, CurrentUTNow());");
            Before(FarWatchSource.Body(watch, "internal int FindNextWatchTarget(int currentIndex, Recording currentRec)"),
                "FindKerbalRow(currentIndex", "GhostPlaybackLogic.FindNextWatchTarget(");
            Before(FarWatchSource.Body(watch, "internal void EnterWatchMode(int index)"),
                "ResetKerbalFollow();", "ExitWatchMode(skipCameraRestore: true);");
        }

        private static void Before(string text, string first, string second)
        {
            int a = text.IndexOf(first, StringComparison.Ordinal), b = text.IndexOf(second, StringComparison.Ordinal);
            Assert.True(a >= 0 && b > a, first + " @" + a + " before " + second + " @" + b);
        }
    }
}
