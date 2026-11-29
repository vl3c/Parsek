using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The science data tracker's pure core (ScienceHoldings.Diff and the shell's pure
    /// decisions): every way stock and For Science! 1.6.0 move data between holders, read at
    /// the vessel / kerbal level the vessel Log shows (a subject that only changes part on one
    /// vessel writes nothing). Part names and subject ids are the real ones
    /// (mk1pod.v2, sensorThermometer, sensorBarometer, GooExperiment, science.module,
    /// restock-sciencebox-stack-1, kerbalEVA).
    /// </summary>
    [Collection("Sequential")]
    public class ScienceHoldingsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppress;

        private const uint ShipPid = 1, EvaPid = 2, OtherPid = 3, StrangerPid = 4;
        private const string ShipRec = "rec-ship", EvaRec = "rec-eva", OtherRec = "rec-other";
        private const string Crew = "crewReport@KerbinSrfLandedLaunchPad";
        private const string Temp = "temperatureScan@KerbinFlyingLowShores";
        private const string TempHigh = "temperatureScan@KerbinInSpaceHigh";
        private const string Baro = "barometerScan@KerbinFlyingHigh";
        private const string Goo = "mysteryGoo@KerbinSrfLandedLaunchPad";
        private const string Bay = "mobileMaterialsLab@KerbinInSpaceLow";

        public ScienceHoldingsTests()
        {
            priorSuppress = ParsekLog.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorSuppress;
        }

        // --- Builders ---

        private static ScienceHolderState H(uint flightId, string part, string experiment = null,
            uint vessel = ShipPid, string rec = ShipRec, string kerbal = null, int module = 0,
            params string[] subjects)
            => new ScienceHolderState
            {
                FlightId = flightId, ModuleIndex = module, PartPersistentId = flightId + 1000,
                PartName = part, VesselPid = vessel,
                VesselName = vessel == ShipPid ? "Kerbal X" : vessel == EvaPid ? "Jebediah Kerman" : "Other Ship",
                RecordingId = rec, KerbalName = kerbal, ExperimentId = experiment,
                Subjects = new List<string>(subjects),
            };

        private static ScienceHolderState Pod(params string[] s) => H(10, "mk1pod.v2", module: 3, subjects: s);
        private static ScienceHolderState Thermo(params string[] s) => H(20, "sensorThermometer", "temperatureScan", subjects: s);
        private static ScienceHolderState Baro_(params string[] s) => H(21, "sensorBarometer", "barometerScan", subjects: s);
        private static ScienceHolderState GooPod(params string[] s) => H(22, "GooExperiment", "mysteryGoo", subjects: s);
        private static ScienceHolderState MatBay(params string[] s) => H(23, "science.module", "mobileMaterialsLab", subjects: s);
        private static ScienceHolderState Box(params string[] s) => H(40, "restock-sciencebox-stack-1", subjects: s);
        private static ScienceHolderState Jeb(params string[] s)
            => H(50, "kerbalEVA", vessel: EvaPid, rec: EvaRec, kerbal: "Jebediah Kerman", subjects: s);

        private static ScienceTransmitterState Antenna(bool busy = false, params string[] queued)
            => new ScienceTransmitterState
            {
                FlightId = 60, PartPersistentId = 1060, PartName = "longAntenna", VesselPid = ShipPid,
                VesselName = "Kerbal X", RecordingId = ShipRec, Busy = busy, Queued = new List<string>(queued),
            };

        private static ScienceLabState Lab(params string[] processed)
            => new ScienceLabState
            {
                FlightId = 70, PartPersistentId = 1070, PartName = "Large.Crewed.Lab", VesselPid = ShipPid,
                VesselName = "Kerbal X", RecordingId = ShipRec, Processed = new List<string>(processed),
            };

        private static ScienceHoldingsSnapshot Snap(params object[] items)
        {
            var s = new ScienceHoldingsSnapshot();
            foreach (object o in items)
            {
                if (o is ScienceHolderState h)
                {
                    s.Holders.Add(h);
                    s.VesselPids.Add(h.VesselPid);
                }
                else if (o is ScienceLabState l) s.Labs.Add(l);
                else if (o is ScienceTransmitterState t) s.Transmitters.Add(t);
            }
            return s;
        }

        private static ScienceHoldingsDiffResult Diff(ScienceHoldingsSnapshot prev, ScienceHoldingsSnapshot cur,
            ScienceHoldingsEvents events = null, List<SciencePendingSend> pending = null, double ut = 100)
            => ScienceHoldings.Diff(prev, cur, events, pending, ut);

        private static ScienceDataMove Only(ScienceHoldingsDiffResult r, string rec)
            => Assert.Single(r.Writes.Where(w => w.RecordingId == rec)).Move;

        /// <summary>The tracker's loop over a run of checks: each diff starts from the last
        /// snapshot without the gains it carried. Returns every diff's result.</summary>
        private static List<ScienceHoldingsDiffResult> Run(params ScienceHoldingsSnapshot[] checks)
        {
            var unsettled = new List<ScienceUnsettled>();
            var pending = new List<SciencePendingSend>();
            var results = new List<ScienceHoldingsDiffResult>();
            ScienceHoldingsSnapshot last = checks[0];
            for (int i = 1; i < checks.Length; i++)
            {
                results.Add(ScienceHoldings.Diff(last, checks[i], null, pending, 100 + i, unsettled));
                last = ScienceHoldings.WithoutUnsettled(checks[i], unsettled);
            }
            return results;
        }

        private static List<ScienceDataMoveWrite> AllWrites(List<ScienceHoldingsDiffResult> results)
            => results.SelectMany(r => r.Writes).ToList();

        // --- Stock's late dump (ModuleScienceExperiment.resetExperiment yields before dumpData) ---

        [Fact]
        public void LateDump_EvaTake_IsOneMoveOnceTheExperimentLetsGo()
        {
            List<ScienceHoldingsDiffResult> r = Run(
                Snap(Thermo(Temp), Jeb()),
                Snap(Thermo(Temp), Jeb(Temp)),
                Snap(Thermo(), Jeb(Temp)));

            Assert.Empty(r[0].Writes);
            Assert.Equal(1, r[0].Unsettled);
            Assert.Equal(1, r[1].Moved);
            Assert.Equal(0, r[1].Discarded);
            Assert.Equal(0, r[1].Appeared);
            List<ScienceDataMoveWrite> writes = AllWrites(r);
            Assert.Equal(2, writes.Count);
            ScienceDataMove left = writes.Single(w => w.RecordingId == ShipRec).Move;
            Assert.Equal(ScienceDataMoveCause.Moved, left.Cause);
            Assert.Equal("Jebediah Kerman", left.CounterpartKerbal);
            Assert.Equal(1050u, left.CounterpartPartPersistentId);
            Assert.Equal(1020u, writes.Single(w => w.RecordingId == EvaRec).Move.CounterpartPartPersistentId);
            // The move keeps the moment the kerbal first held the data.
            Assert.All(writes, w => Assert.Equal(101, w.Move.UT));
        }

        [Fact]
        public void LateDump_SweepIntoThePod_WritesNothing()
        {
            List<ScienceHoldingsDiffResult> r = Run(
                Snap(Pod(), Thermo(Temp), Baro_(Baro)),
                Snap(Pod(Temp, Baro), Thermo(Temp), Baro_(Baro)),
                Snap(Pod(Temp, Baro), Thermo(), Baro_()));

            Assert.Empty(AllWrites(r));
            Assert.Equal(2, r[0].Unsettled);
            Assert.Equal(0, r[0].RunsInto);
            Assert.Equal(2, r[1].WithinVessel);
            Assert.Equal(0, r[1].Discarded);
        }

        [Fact]
        public void LateDump_LabProcessing_IsProcessedInThatLab()
        {
            List<ScienceHoldingsDiffResult> r = Run(
                Snap(MatBay(Bay), Lab()),
                Snap(MatBay(Bay), Lab(Bay)),
                Snap(MatBay(), Lab(Bay)));

            Assert.Equal(1, r[0].Unsettled);
            ScienceDataMove m = Assert.Single(AllWrites(r)).Move;
            Assert.Equal(ScienceDataMoveCause.ProcessedInLab, m.Cause);
            Assert.Equal("science.module", m.PartName);
            Assert.Equal("Large.Crewed.Lab", m.CounterpartPartName);
            Assert.Equal(1070u, m.CounterpartPartPersistentId);
        }

        [Fact]
        public void LateDump_AcrossSeveralChecks_StillOneMoveAtTheFirstMoment()
        {
            // The magnetometer's retract animation: the experiment keeps the data for seconds.
            var checks = new List<ScienceHoldingsSnapshot> { Snap(Thermo(Temp), Jeb()) };
            for (int i = 0; i < 6; i++) checks.Add(Snap(Thermo(Temp), Jeb(Temp)));
            checks.Add(Snap(Thermo(), Jeb(Temp)));
            List<ScienceHoldingsDiffResult> r = Run(checks.ToArray());

            Assert.All(r.Take(6), x => Assert.Equal(1, x.Unsettled));
            Assert.Equal(1, r[6].Moved);
            Assert.Equal(2, AllWrites(r).Count);
            Assert.All(AllWrites(r), w => Assert.Equal(101, w.Move.UT));
        }

        [Fact]
        public void LateDump_IntoAKerbalWhoJustAppeared_IsAMove()
        {
            List<ScienceHoldingsDiffResult> r = Run(
                Snap(Thermo(Temp)),
                Snap(Thermo(Temp), Jeb(Temp)),
                Snap(Thermo(), Jeb(Temp)));

            Assert.Equal(1, r[0].Unsettled);
            Assert.Equal(1, r[1].Moved);
            Assert.Equal(2, AllWrites(r).Count);
        }

        [Fact]
        public void AGainTheOldHolderNeverLetsGo_IsClassifiedAtTheTimeout()
        {
            var checks = new List<ScienceHoldingsSnapshot> { Snap(Pod(), Thermo(Temp)) };
            for (int i = 0; i < ScienceHoldings.MaxUnsettledChecks; i++) checks.Add(Snap(Pod(Temp), Thermo(Temp)));
            List<ScienceHoldingsDiffResult> r = Run(checks.ToArray());

            ScienceDataMove m = Assert.Single(AllWrites(r)).Move;
            Assert.Equal(ScienceDataMoveCause.RunIntoHolder, m.Cause);
            Assert.Equal(101, m.UT);
            Assert.Equal(1, r.Sum(x => x.UnsettledTimeouts));
        }

        [Fact]
        public void ALoadingHolderWithACopy_IsNeverARecord()
        {
            // A vessel loads holding a subject another vessel's holder also keeps.
            ScienceHolderState otherBox = H(80, "restock-sciencebox-stack-1", vessel: OtherPid, rec: OtherRec,
                subjects: new[] { Goo });
            var checks = new List<ScienceHoldingsSnapshot> { Snap(GooPod(Goo)) };
            for (int i = 0; i < ScienceHoldings.MaxUnsettledChecks + 1; i++) checks.Add(Snap(GooPod(Goo), otherBox));
            List<ScienceHoldingsDiffResult> r = Run(checks.ToArray());

            Assert.Empty(AllWrites(r));
            Assert.Equal(1, r.Sum(x => x.NewHolderTimeouts));
        }

        [Fact]
        public void WithoutUnsettled_RemovesTheCarriedGainsFromACopy()
        {
            ScienceHoldingsSnapshot snap = Snap(Pod(Temp, Crew), Lab(Bay));
            var unsettled = new List<ScienceUnsettled>
            {
                new ScienceUnsettled { Kind = ScienceUnsettledKind.Holder, Key = ScienceHoldings.HolderKey(10, 3), Subject = Temp },
                new ScienceUnsettled { Kind = ScienceUnsettledKind.Lab, Key = 70, Subject = Bay },
            };
            ScienceHoldingsSnapshot copy = ScienceHoldings.WithoutUnsettled(snap, unsettled);

            Assert.Equal(new[] { Crew }, copy.Holders[0].Subjects);
            Assert.Empty(copy.Labs[0].Processed);
            Assert.Equal(new[] { Temp, Crew }, snap.Holders[0].Subjects);
            Assert.Equal(new[] { Bay }, snap.Labs[0].Processed);
            Assert.Same(snap, ScienceHoldings.WithoutUnsettled(snap, new List<ScienceUnsettled>()));
        }

        [Fact]
        public void Tick_AThrowingReadNeverEscapes_AndWarnsRateLimited()
        {
            // Headless, the loaded-vessel read throws like a mod's broken container would.
            var tracker = new ScienceHoldingsTracker();
            RecordingTree tree = TrackerTree();
            tracker.Tick(tree, null, 5f, 1);
            tracker.Tick(tree, null, 7f, 2);
            Assert.Single(logLines, l => l.Contains("[ScienceData]") && l.Contains("[WARN]")
                                         && l.Contains("Science data check failed and was skipped"));
        }

        // --- Moves between holders ---

        [Fact]
        public void EvaKerbalTakesData_IsOneMoveRecordedOnBothVessels()
        {
            var r = Diff(Snap(Thermo(Temp), Jeb()), Snap(Thermo(), Jeb(Temp)), ut: 250.5);

            Assert.Equal(1, r.Moved);
            Assert.Equal(1, r.MoveCount);
            ScienceDataMove left = Only(r, ShipRec);
            Assert.Equal(ScienceDataMoveSide.Left, left.Side);
            Assert.Equal(ScienceDataMoveCause.Moved, left.Cause);
            Assert.Equal("sensorThermometer", left.PartName);
            Assert.Equal(1020u, left.PartPersistentId);
            Assert.Equal(Temp, left.SubjectId);
            Assert.Equal("Jebediah Kerman", left.CounterpartKerbal);
            Assert.Null(left.CounterpartVesselName);
            Assert.Equal(EvaRec, left.CounterpartRecordingId);
            Assert.Equal(250.5, left.UT);
            ScienceDataMove arrived = Only(r, EvaRec);
            Assert.Equal(ScienceDataMoveSide.Arrived, arrived.Side);
            Assert.Equal("Jebediah Kerman", arrived.HolderKerbal);
            Assert.Equal("sensorThermometer", arrived.CounterpartPartName);
            Assert.Equal("Kerbal X", arrived.CounterpartVesselName);
            Assert.Equal(ShipRec, arrived.CounterpartRecordingId);
        }

        [Fact]
        public void KerbalBoards_TheVanishedKerbalsDataPairsWithThePod()
        {
            // The EVA vessel is gone after the board; its data is in the pod.
            var r = Diff(Snap(Pod(), Jeb(Temp, Crew)), Snap(Pod(Temp, Crew)));

            Assert.Equal(2, r.Moved);
            Assert.Equal(1, r.VanishedHolders);
            Assert.Equal(0, r.VanishedUnpaired);
            var arrivals = r.Writes.Where(w => w.RecordingId == ShipRec).Select(w => w.Move).ToList();
            Assert.Equal(2, arrivals.Count);
            Assert.All(arrivals, m =>
            {
                Assert.Equal(ScienceDataMoveSide.Arrived, m.Side);
                Assert.Equal("mk1pod.v2", m.PartName);
                Assert.Equal("Jebediah Kerman", m.CounterpartKerbal);
            });
            Assert.Equal(2, r.Writes.Count(w => w.RecordingId == EvaRec && w.Move.Side == ScienceDataMoveSide.Left));
        }

        [Fact]
        public void StockCollectAll_WithinOneVessel_WritesNothing()
        {
            var r = Diff(Snap(Pod(), Thermo(Temp), Baro_(Baro), GooPod(Goo)),
                Snap(Pod(Temp, Baro, Goo), Thermo(), Baro_(), GooPod()));

            Assert.Equal(3, r.WithinVessel);
            Assert.Equal(0, r.MoveCount);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void ContainerToContainerOnOneVessel_WritesNothing()
        {
            var r = Diff(Snap(Pod(Crew, Goo), Box()), Snap(Pod(), Box(Crew, Goo)));
            Assert.Equal(2, r.WithinVessel);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void EvaKerbalOutAndTakingDataInOneCheck_IsAMoveToTheNewKerbal()
        {
            // The kerbal's EVA vessel did not exist at the last check.
            var r = Diff(Snap(Thermo(Temp)), Snap(Thermo(), Jeb(Temp)));

            Assert.Equal(1, r.Moved);
            Assert.Equal(1, r.NewHolders);
            Assert.Equal(ScienceDataMoveCause.Moved, Only(r, ShipRec).Cause);
            Assert.Equal("Jebediah Kerman", Only(r, ShipRec).CounterpartKerbal);
            Assert.Equal(ScienceDataMoveSide.Arrived, Only(r, EvaRec).Side);
        }

        [Fact]
        public void SplitCarriesAHolderOntoARecordedVessel_IsOneRecordOnTheVesselItLeft()
        {
            // A decouple: the Goo canister is now on a new vessel the tree records.
            ScienceHolderState carried = H(22, "GooExperiment", "mysteryGoo", vessel: OtherPid, rec: OtherRec,
                subjects: new[] { Goo, Crew });
            var prev = Snap(Pod(), GooPod(Goo, Crew));
            var r = Diff(prev, Snap(Pod(), carried));

            Assert.Equal(2, r.WentWithPart);
            Assert.Equal(2, r.MoveCount);
            Assert.All(r.Writes, w =>
            {
                Assert.Equal(ShipRec, w.RecordingId);
                Assert.Equal(ScienceDataMoveSide.Left, w.Move.Side);
                Assert.Equal(ScienceDataMoveCause.WentWithPart, w.Move.Cause);
                Assert.Equal("GooExperiment", w.Move.PartName);
                Assert.Equal("Other Ship", w.Move.CounterpartVesselName);
                Assert.Equal(OtherRec, w.Move.CounterpartRecordingId);
            });
            Assert.Equal(new[] { Crew, Goo }, r.Writes.Select(w => w.Move.SubjectId).OrderBy(x => x, StringComparer.Ordinal));
        }

        [Fact]
        public void SplitOntoAVesselTheTreeDoesNotRecord_WritesNothing()
        {
            ScienceHolderState carried = H(22, "GooExperiment", "mysteryGoo", vessel: OtherPid, rec: null,
                subjects: new[] { Goo });
            var r = Diff(Snap(Pod(), GooPod(Goo)), Snap(Pod(), carried));
            Assert.Equal(1, r.SplitUnrecorded);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void SplitOfAnEmptyHolder_WritesNothing()
        {
            ScienceHolderState carried = H(22, "GooExperiment", "mysteryGoo", vessel: OtherPid, rec: OtherRec);
            var r = Diff(Snap(Pod(Crew), GooPod()), Snap(Pod(Crew), carried));
            Assert.Equal(0, r.MoveCount);
            Assert.Equal(0, r.SplitUnrecorded);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void DockingMergesTwoVesselsWithData_WritesNothing()
        {
            // The partner's holder joins this vessel; both vessels existed before.
            ScienceHolderState partnerBox = H(80, "restock-sciencebox-stack-1", vessel: OtherPid, rec: OtherRec,
                subjects: new[] { Goo });
            ScienceHolderState dockedBox = H(80, "restock-sciencebox-stack-1", subjects: new[] { Goo });
            var r = Diff(Snap(Pod(Crew), partnerBox), Snap(Pod(Crew), dockedBox));
            Assert.Equal(0, r.MoveCount);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void MoveIntoAnotherVesselsContainer_NamesThatVessel()
        {
            ScienceHolderState otherBox = H(80, "restock-sciencebox-stack-1", vessel: OtherPid, rec: OtherRec);
            ScienceHolderState otherBoxFull = H(80, "restock-sciencebox-stack-1", vessel: OtherPid, rec: OtherRec,
                subjects: new[] { Goo });
            var r = Diff(Snap(GooPod(Goo), otherBox), Snap(GooPod(), otherBoxFull));

            ScienceDataMove left = Only(r, ShipRec);
            Assert.Equal("restock-sciencebox-stack-1", left.CounterpartPartName);
            Assert.Equal("Other Ship", left.CounterpartVesselName);
            Assert.Equal(OtherRec, left.CounterpartRecordingId);
            Assert.Equal("Kerbal X", Only(r, OtherRec).CounterpartVesselName);
        }

        [Fact]
        public void ArrivalPairsWithASourceOnItsOwnVesselFirst()
        {
            ScienceHolderState far = H(80, "sensorThermometer", "temperatureScan", vessel: OtherPid, rec: OtherRec,
                subjects: new[] { Temp });
            ScienceHolderState farEmpty = H(80, "sensorThermometer", "temperatureScan", vessel: OtherPid, rec: OtherRec);
            var r = Diff(Snap(far, Thermo(Temp), Pod()), Snap(farEmpty, Thermo(), Pod(Temp)));

            // The pod's arrival is the ship's own thermometer: no record on the ship.
            Assert.Equal(1, r.WithinVessel);
            Assert.Equal(0, r.Moved);
            Assert.Empty(r.Writes.Where(w => w.RecordingId == ShipRec));
            // The other vessel's copy found no destination: discarded there.
            Assert.Equal(ScienceDataMoveCause.Discarded, Only(r, OtherRec).Cause);
        }

        [Fact]
        public void WithinAndBetweenVesselsInOneCheck_OnlyTheCrossingIsAMove()
        {
            // Jeb stores his report in the pod while the thermometer's scan also goes to the pod.
            var r = Diff(Snap(Pod(), Thermo(Temp), Jeb(Crew)), Snap(Pod(Temp, Crew), Thermo(), Jeb()));
            Assert.Equal(1, r.WithinVessel);
            Assert.Equal(1, r.Moved);
            ScienceDataMove arrived = Only(r, ShipRec);
            Assert.Equal(Crew, arrived.SubjectId);
            Assert.Equal("Jebediah Kerman", arrived.CounterpartKerbal);
        }

        [Fact]
        public void CounterpartTheTreeDoesNotRecord_WritesOnlyTheRecordedSide()
        {
            ScienceHolderState stranger = H(90, "kerbalEVA", vessel: StrangerPid, rec: null, kerbal: "Bill Kerman");
            ScienceHolderState strangerFull = H(90, "kerbalEVA", vessel: StrangerPid, rec: null, kerbal: "Bill Kerman",
                subjects: new[] { Temp });
            var r = Diff(Snap(Thermo(Temp), stranger), Snap(Thermo(), strangerFull));

            Assert.Equal(1, r.SkippedSides);
            ScienceDataMove left = Assert.Single(r.Writes).Move;
            Assert.Equal("Bill Kerman", left.CounterpartKerbal);
            Assert.Null(left.CounterpartRecordingId);
        }

        [Fact]
        public void RepeatedSubjects_CountOneForOne()
        {
            var r = Diff(Snap(Pod(Crew, Crew), Jeb()), Snap(Pod(Crew), Jeb(Crew)));
            Assert.Equal(1, r.Moved);
            Assert.Equal(2, r.Writes.Count);
        }

        // --- For Science! 1.6.0 ---

        [Fact]
        public void ForScienceTransfer_DuplicateThrownAway_IsADiscardNamingTheCopy()
        {
            // TransferScience: StoreData(dumpRepeats: true) into the pod, which already keeps
            // the thermometer's subject; the barometer's new subject moving into the pod is
            // within the vessel and writes nothing.
            var r = Diff(Snap(Pod(Temp), Thermo(Temp), Baro_(Baro)),
                Snap(Pod(Temp, Baro), Thermo(), Baro_()));

            Assert.Equal(0, r.Moved);
            Assert.Equal(1, r.WithinVessel);
            Assert.Single(r.Writes);
            Assert.Equal(1, r.Discarded);
            Assert.Equal(1, r.Duplicates);
            ScienceDataMove dup = r.Writes.Select(w => w.Move).Single(m => m.Cause == ScienceDataMoveCause.Discarded);
            Assert.Equal(ScienceDataMoveSide.Left, dup.Side);
            Assert.Equal("sensorThermometer", dup.PartName);
            Assert.Equal(Temp, dup.SubjectId);
            Assert.Equal("mk1pod.v2", dup.CounterpartPartName);
            Assert.Null(dup.CounterpartVesselName);
        }

        [Fact]
        public void ForScienceRun_DataStraightIntoTheContainer_IsARunOfTheVesselsExperiment()
        {
            // RunScience: AddData into the vessel's first container, no OnExperimentDeployed,
            // the thermometer stays empty (Deployed = False).
            var r = Diff(Snap(Pod(), Thermo()), Snap(Pod(TempHigh), Thermo()));

            Assert.Equal(1, r.RunsInto);
            ScienceDataMove run = Assert.Single(r.Writes).Move;
            Assert.Equal(ScienceDataMoveSide.Arrived, run.Side);
            Assert.Equal(ScienceDataMoveCause.RunIntoHolder, run.Cause);
            Assert.Equal("mk1pod.v2", run.PartName);
            Assert.Equal(TempHigh, run.SubjectId);
            Assert.Equal("sensorThermometer", run.CounterpartPartName);
        }

        [Fact]
        public void StockRunSweptIntoThePodInOneCheck_WritesNothing()
        {
            // The run's part event is its row; the sweep into the pod is within the vessel.
            var events = new ScienceHoldingsEvents();
            events.Runs.Add(new KeyValuePair<uint, string>(20, Temp));
            var r = Diff(Snap(Pod(), Thermo()), Snap(Pod(Temp), Thermo()), events);

            Assert.Equal(1, r.WithinVessel);
            Assert.Empty(events.Runs);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void ForScienceSweepIntoTheFirstContainer_WritesNothing()
        {
            // For Science! moves every experiment's data into the vessel's first container.
            var r = Diff(Snap(Pod(), Thermo(Temp), Baro_(Baro), GooPod(Goo), MatBay(Bay)),
                Snap(Pod(Temp, Baro, Goo, Bay), Thermo(), Baro_(), GooPod(), MatBay()));
            Assert.Equal(4, r.WithinVessel);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void ForScienceSteadyState_NoChange_NoMoves()
        {
            ScienceHoldingsSnapshot s = Snap(Pod(Temp, Crew), Thermo(), Baro_(), Antenna());
            var r = Diff(s, Snap(Pod(Temp, Crew), Thermo(), Baro_(), Antenna()));
            Assert.Equal(0, r.MoveCount);
            Assert.Empty(r.Writes);
        }

        // --- Runs, appearances, loads ---

        [Fact]
        public void StockRun_IntoTheExperimentItself_WritesNoMove()
        {
            var events = new ScienceHoldingsEvents();
            events.Runs.Add(new KeyValuePair<uint, string>(23, Bay));
            var r = Diff(Snap(MatBay()), Snap(MatBay(Bay)), events);

            Assert.Equal(1, r.Runs);
            Assert.Empty(r.Writes);
            Assert.Empty(events.Runs);
        }

        [Fact]
        public void DataFromNowhere_WithNoMatchingExperiment_Appears()
        {
            var r = Diff(Snap(Box()), Snap(Box(Goo)));
            Assert.Equal(1, r.Appeared);
            Assert.Equal(ScienceDataMoveCause.Appeared, Assert.Single(r.Writes).Move.Cause);
        }

        [Fact]
        public void AHolderThatLoads_IsNotAMove()
        {
            var r = Diff(Snap(Pod()), Snap(Pod(), Box(Goo, Crew)));
            Assert.Equal(1, r.NewHolders);
            Assert.Empty(r.Writes);
        }

        [Fact]
        public void AHolderThatLeavesWithItsData_DecoupleOrUnload_IsNotAMove()
        {
            var r = Diff(Snap(Pod(), GooPod(Goo)), Snap(Pod()));
            Assert.Equal(1, r.VanishedHolders);
            Assert.Equal(1, r.VanishedUnpaired);
            Assert.Empty(r.Writes);
        }

        // --- Data leaving ---

        [Fact]
        public void PartDestroyed_DataLostWithIt()
        {
            var events = new ScienceHoldingsEvents();
            events.DiedFlightIds.Add(22);
            var r = Diff(Snap(Pod(), GooPod(Goo)), Snap(Pod()), events);

            Assert.Equal(1, r.Lost);
            Assert.Equal(0, r.VanishedHolders);
            ScienceDataMove lost = Assert.Single(r.Writes).Move;
            Assert.Equal(ScienceDataMoveCause.LostWithPart, lost.Cause);
            Assert.Equal("GooExperiment", lost.PartName);
        }

        [Fact]
        public void ResetOrDiscard_WithNoCopyLeft_IsDiscarded()
        {
            var r = Diff(Snap(Thermo(Temp)), Snap(Thermo()));
            ScienceDataMove m = Assert.Single(r.Writes).Move;
            Assert.Equal(ScienceDataMoveCause.Discarded, m.Cause);
            Assert.Null(m.CounterpartPartName);
            Assert.Equal(0, r.Duplicates);
        }

        [Fact]
        public void TransmitQueued_IsSentByThatTransmitter_AndStaysPending()
        {
            var pending = new List<SciencePendingSend>();
            var r = Diff(Snap(Pod(Crew), Antenna()), Snap(Pod(), Antenna(true, Crew)), pending: pending);

            Assert.Equal(1, r.Transmitted);
            ScienceDataMove m = Assert.Single(r.Writes).Move;
            Assert.Equal(ScienceDataMoveCause.Transmitted, m.Cause);
            Assert.Equal("longAntenna", m.CounterpartPartName);
            Assert.Equal(ShipRec, m.CounterpartRecordingId);
            SciencePendingSend p = Assert.Single(pending);
            Assert.Equal(Crew, p.SubjectId);
            Assert.Equal("longAntenna", p.TransmitterPartName);
        }

        [Fact]
        public void TransmitAlreadySending_OffTheQueue_IsStillSent()
        {
            var r = Diff(Snap(Pod(Crew), Antenna()), Snap(Pod(), Antenna(true)));
            Assert.Equal(ScienceDataMoveCause.Transmitted, Assert.Single(r.Writes).Move.Cause);
        }

        [Fact]
        public void TransmitFinishedBetweenChecks_IsSentByTheVesselsTransmitter()
        {
            var events = new ScienceHoldingsEvents();
            events.SentSubjects.Add(Crew);
            var pending = new List<SciencePendingSend>();
            var r = Diff(Snap(Pod(Crew), Antenna()), Snap(Pod(), Antenna()), events, pending);

            ScienceDataMove m = Assert.Single(r.Writes).Move;
            Assert.Equal(ScienceDataMoveCause.Transmitted, m.Cause);
            Assert.Equal("longAntenna", m.CounterpartPartName);
            // The send is over: nothing can come back.
            Assert.Empty(pending);
        }

        [Fact]
        public void AbortedTransmission_DataReturnsToTheHolder()
        {
            var pending = new List<SciencePendingSend>
            {
                new SciencePendingSend { SubjectId = Crew, VesselPid = ShipPid, TransmitterPartName = "longAntenna" }
            };
            var r = Diff(Snap(Pod(), Antenna(true)), Snap(Pod(Crew), Antenna()), pending: pending);

            Assert.Equal(1, r.Returned);
            ScienceDataMove m = Assert.Single(r.Writes).Move;
            Assert.Equal(ScienceDataMoveCause.ReturnedFromTransmitter, m.Cause);
            Assert.Equal(ScienceDataMoveSide.Arrived, m.Side);
            Assert.Equal("longAntenna", m.CounterpartPartName);
            Assert.Empty(pending);
        }

        [Fact]
        public void AbortedTransmissionFromTheQueue_ReturnsWithNoPendingEntry()
        {
            var r = Diff(Snap(Pod(), Antenna(false, Crew)), Snap(Pod(Crew), Antenna()));
            Assert.Equal(ScienceDataMoveCause.ReturnedFromTransmitter, Assert.Single(r.Writes).Move.Cause);
        }

        [Fact]
        public void LabProcessing_IsProcessedInThatLab()
        {
            var r = Diff(Snap(Pod(Crew), Lab()), Snap(Pod(), Lab(Crew)));
            Assert.Equal(1, r.Processed);
            ScienceDataMove m = Assert.Single(r.Writes).Move;
            Assert.Equal(ScienceDataMoveCause.ProcessedInLab, m.Cause);
            Assert.Equal("Large.Crewed.Lab", m.CounterpartPartName);
        }

        [Fact]
        public void DiffWithoutABaseline_IsEmpty()
        {
            Assert.Empty(Diff(null, Snap(Pod(Crew))).Writes);
            Assert.Empty(Diff(Snap(Pod(Crew)), null).Writes);
        }

        // --- Pure helpers ---

        [Fact]
        public void MultisetMinus_RemovesOneForOne()
        {
            Assert.Equal(new[] { "a", "b" },
                ScienceHoldings.MultisetMinus(new List<string> { "a", "a", "b", "c" }, new List<string> { "a", "c" }));
            Assert.Empty(ScienceHoldings.MultisetMinus(null, new List<string> { "a" }));
            Assert.Equal(new[] { "a" }, ScienceHoldings.MultisetMinus(new List<string> { "a" }, null));
        }

        [Theory]
        [InlineData("crewReport@KerbinSrfLandedLaunchPad", "crewReport")]
        [InlineData("mysteryGoo", "mysteryGoo")]
        [InlineData("@Kerbin", null)]
        [InlineData("", null)]
        public void ExperimentIdOfSubject_IsTheTextBeforeTheAt(string subject, string expected)
            => Assert.Equal(expected, ScienceHoldings.ExperimentIdOfSubject(subject));

        [Fact]
        public void HolderKey_SeparatesModulesOfOnePart()
        {
            Assert.NotEqual(ScienceHoldings.HolderKey(10, 0), ScienceHoldings.HolderKey(10, 1));
            Assert.NotEqual(ScienceHoldings.HolderKey(10, 0), ScienceHoldings.HolderKey(11, 0));
        }

        private static ScienceHolderCount Count(uint flightId, int module, uint vessel, int count)
            => new ScienceHolderCount { Key = ScienceHoldings.HolderKey(flightId, module), VesselPid = vessel, Count = count };

        [Fact]
        public void Signature_ChangesWithACountOrAVessel_AndIsStableOtherwise()
        {
            var holders = new List<ScienceHolderCount> { Count(10, 3, ShipPid, 2) };
            var labs = new List<KeyValuePair<uint, int>> { new KeyValuePair<uint, int>(70, 0) };
            var tx = new List<KeyValuePair<uint, int>> { new KeyValuePair<uint, int>(60, 0) };
            long a = ScienceHoldings.Signature(holders, labs, tx);
            Assert.Equal(a, ScienceHoldings.Signature(
                new List<ScienceHolderCount>(holders), new List<KeyValuePair<uint, int>>(labs),
                new List<KeyValuePair<uint, int>>(tx)));
            holders[0] = Count(10, 3, ShipPid, 3);
            Assert.NotEqual(a, ScienceHoldings.Signature(holders, labs, tx));
            // A split moves a holder onto another vessel without changing any count.
            holders[0] = Count(10, 3, OtherPid, 2);
            Assert.NotEqual(a, ScienceHoldings.Signature(holders, labs, tx));
            holders[0] = Count(10, 3, ShipPid, 2);
            tx[0] = new KeyValuePair<uint, int>(60, 1);
            Assert.NotEqual(a, ScienceHoldings.Signature(holders, labs, tx));
        }

        [Theory]
        [InlineData(false, -1, 10, 0.5f, 1.0f, false)]
        [InlineData(false, -1, 10, 1.0f, 1.0f, true)]
        [InlineData(true, 10, 10, 0.2f, 1.0f, false)]
        [InlineData(true, 10, 11, 0.2f, 1.0f, true)]
        public void ShouldCheck_OnTheFrameAfterAnEventOrWhenTheIntervalPassed(
            bool requested, int requestFrame, int frame, float now, float next, bool expected)
            => Assert.Equal(expected, ScienceHoldingsTracker.ShouldCheck(requested, requestFrame, frame, now, next));

        private static RecordingTree TrackerTree()
        {
            var tree = new RecordingTree { Id = "t", ActiveRecordingId = ShipRec };
            tree.Recordings[ShipRec] = new Recording { RecordingId = ShipRec, VesselPersistentId = ShipPid };
            tree.Recordings[EvaRec] = new Recording { RecordingId = EvaRec, VesselPersistentId = EvaPid };
            tree.BackgroundMap[EvaPid] = EvaRec;
            tree.BackgroundMap[OtherPid] = "rec-missing";
            return tree;
        }

        [Fact]
        public void ResolveRecordingId_ActiveWhileRecordingThatVessel_ElseBackground_ElseNull()
        {
            RecordingTree tree = TrackerTree();
            Assert.Equal(ShipRec, ScienceHoldingsTracker.ResolveRecordingId(tree, true, ShipPid, ShipPid));
            Assert.Null(ScienceHoldingsTracker.ResolveRecordingId(tree, false, ShipPid, ShipPid));
            Assert.Equal(EvaRec, ScienceHoldingsTracker.ResolveRecordingId(tree, true, ShipPid, EvaPid));
            Assert.Null(ScienceHoldingsTracker.ResolveRecordingId(tree, true, ShipPid, OtherPid));
            Assert.Null(ScienceHoldingsTracker.ResolveRecordingId(tree, true, ShipPid, StrangerPid));
            Assert.Null(ScienceHoldingsTracker.ResolveRecordingId(null, true, ShipPid, ShipPid));
        }

        [Fact]
        public void HasUnboundTreeHolder_OnlyForAChangedHolderOfARecordedVesselWithNoRecording()
        {
            var recorded = new HashSet<uint> { ShipPid };
            ScienceHolderState unboundEmpty = H(10, "mk1pod.v2", rec: null);
            ScienceHolderState unboundFull = H(10, "mk1pod.v2", rec: null, subjects: new[] { Crew });
            Assert.True(ScienceHoldingsTracker.HasUnboundTreeHolder(Snap(unboundEmpty), Snap(unboundFull), recorded));
            Assert.False(ScienceHoldingsTracker.HasUnboundTreeHolder(Snap(unboundFull), Snap(H(10, "mk1pod.v2", rec: null,
                subjects: new[] { Crew })), recorded));
            Assert.True(ScienceHoldingsTracker.HasUnboundTreeHolder(Snap(), Snap(unboundFull), recorded));
            Assert.False(ScienceHoldingsTracker.HasUnboundTreeHolder(Snap(Pod()), Snap(Pod(Crew)), recorded));
            Assert.False(ScienceHoldingsTracker.HasUnboundTreeHolder(Snap(unboundEmpty), Snap(unboundFull),
                new HashSet<uint> { OtherPid }));
            Assert.False(ScienceHoldingsTracker.HasUnboundTreeHolder(null, Snap(unboundFull), recorded));
        }

        [Fact]
        public void HasUnboundTreeHolder_WaitsForTheSplitBranchOfACarriedHolder()
        {
            var recorded = new HashSet<uint> { ShipPid };
            ScienceHolderState carriedUnbound = H(22, "GooExperiment", "mysteryGoo", vessel: OtherPid, rec: null,
                subjects: new[] { Goo });
            ScienceHolderState carriedBound = H(22, "GooExperiment", "mysteryGoo", vessel: OtherPid, rec: OtherRec,
                subjects: new[] { Goo });
            var prev = Snap(Pod(), GooPod(Goo));
            Assert.True(ScienceHoldingsTracker.HasUnboundTreeHolder(prev, Snap(Pod(), carriedUnbound), recorded));
            Assert.False(ScienceHoldingsTracker.HasUnboundTreeHolder(prev, Snap(Pod(), carriedBound), recorded));
            // A dock partner existed at the last check: no wait.
            var prevWithPartner = Snap(Pod(), GooPod(Goo), H(99, "mk1pod.v2", vessel: OtherPid, rec: null));
            Assert.False(ScienceHoldingsTracker.HasUnboundTreeHolder(prevWithPartner, Snap(Pod(), carriedUnbound),
                recorded));
            // An empty carried holder: no wait.
            Assert.False(ScienceHoldingsTracker.HasUnboundTreeHolder(Snap(Pod(), GooPod()),
                Snap(Pod(), H(22, "GooExperiment", "mysteryGoo", vessel: OtherPid, rec: null)), recorded));
        }

        [Fact]
        public void ApplyWrites_InsertsByUtOntoTheRecording_AndLogsEachMove()
        {
            RecordingTree tree = TrackerTree();
            var r = Diff(Snap(Thermo(Temp), Jeb()), Snap(Thermo(), Jeb(Temp)), ut: 300);
            r.Writes.Add(new ScienceDataMoveWrite
            {
                RecordingId = "rec-gone",
                Move = new ScienceDataMove { UT = 300, SubjectId = Temp }
            });

            int written = new ScienceHoldingsTracker().ApplyWrites(tree, r);

            Assert.Equal(2, written);
            Assert.Single(tree.Recordings[ShipRec].ScienceDataMoves);
            Assert.Single(tree.Recordings[EvaRec].ScienceDataMoves);
            Assert.Equal(2, logLines.Count(l => l.Contains("[ScienceData]") && l.Contains("Data move: rec=")));
            Assert.Contains(logLines, l => l.Contains("[ScienceData]") && l.Contains("not in the tree"));
            Assert.Contains(logLines, l => l.Contains("otherKerbal='Jebediah Kerman'") && l.Contains("rec=rec-ship"));
        }

        [Fact]
        public void ApplyWrites_AtTheCap_WarnsOncePerRecording()
        {
            RecordingTree tree = TrackerTree();
            var full = new List<ScienceDataMove>();
            for (int i = 0; i < ScienceDataMoveList.MaxMovesPerRecording; i++)
                full.Add(new ScienceDataMove { UT = i, SubjectId = Crew });
            tree.Recordings[ShipRec].ScienceDataMoves = full;
            var tracker = new ScienceHoldingsTracker();
            var r = Diff(Snap(Thermo(Temp, Temp)), Snap(Thermo()));
            Assert.Equal(2, r.Writes.Count);

            Assert.Equal(0, tracker.ApplyWrites(tree, r));
            Assert.Equal(0, tracker.ApplyWrites(tree, r));

            Assert.Single(logLines, l => l.Contains("[WARN]") && l.Contains("Move cap reached: rec=rec-ship"));
            Assert.Equal(ScienceDataMoveList.MaxMovesPerRecording, full.Count);
        }

        [Fact]
        public void FormatDiffSummary_IsInvariantAndNamesEveryCount()
        {
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var r = Diff(Snap(Pod(Temp), Thermo(Temp), Baro_(Baro)), Snap(Pod(Temp, Baro), Thermo(), Baro_()));
                string line = ScienceHoldingsTracker.FormatDiffSummary(r, 3, 3);
                Assert.Equal("Holdings diff: holders=3 moves=1 written=3 moved=0 transmitted=0 lab=0 lost=0 " +
                             "discarded=1 duplicates=1 returned=0 runInto=0 appeared=0 runs=0 wentWith=0 " +
                             "withinVessel=1 splitUnrecorded=0 skippedSides=0 vanishedHolders=0 " +
                             "vanishedUnpaired=0 newHolders=0 unsettled=0 unsettledTimeouts=0 newHolderTimeouts=0", line);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = previous;
            }
        }
    }
}
