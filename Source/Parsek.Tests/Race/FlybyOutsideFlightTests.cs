using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// A fly-by of a ship nobody was flying counts for that ship (multiplayer R7-05; design 7.8): with the date its
    /// recorded orbit gives, and only while nothing touched the ship before.
    /// </summary>
    [Collection("Sequential")]
    public class FlybyOutsideFlightTests : IDisposable
    {
        private const string Hash = "00ff00ff00ff00ff";
        private const string Guid1 = "11111111111111111111111111111111", Guid2 = "22222222222222222222222222222222";
        private const double Left = 2000, Reported = 20000;

        private readonly List<string> logLines = new List<string>();
        private readonly OrbitSegment toMun;
        private readonly double crossing;

        public FlybyOutsideFlightTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            FactCapture.ArmForLoadedSave(true, "test");
            toMun = OrbitTo("Mun", 700000, 12500000, Left, Reported, out crossing);
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            FactCapture.ArmForLoadedSave(false, "test");
            FactCapture.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            MissionStore.ResetForTesting();
            GroupHierarchyStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            VesselNameStore.ResetForTesting();
            StandWindowQuery.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        // ------------------------------------------------------------------ the bodies and the orbits

        /// <summary>The stock bodies of the frozen table; the elements a KSP save has for them.</summary>
        internal static ReachedBody? Stock(string name)
        {
            SplitRuleV4.Body b = SplitRuleV4.BodyOf(name);
            if (!b.Known || string.IsNullOrEmpty(b.Parent))
                return null;
            return new ReachedBody
            {
                Around = b.Parent, GravParameterAround = SplitRuleV4.BodyOf(b.Parent).GravParameter, SphereRadius = b.SoiRadius,
                Orbit = new OrbitSegment
                {
                    bodyName = b.Name, semiMajorAxis = b.Sma, eccentricity = b.Ecc, inclination = b.Inc, longitudeOfAscendingNode = b.Lan,
                    argumentOfPeriapsis = b.ArgPe, meanAnomalyAtEpoch = b.MeanAnomalyAtEpoch, epoch = 0,
                },
            };
        }

        /// <summary>An orbit that starts at its low point and first meets the body in the ten minutes before the date.</summary>
        internal static OrbitSegment OrbitTo(string body, double low, double high, double from, double before, out double entry)
        {
            ReachedBody to = Stock(body).Value;
            for (int degrees = 0; degrees < 3600; degrees++)
            {
                var orbit = new OrbitSegment
                {
                    bodyName = to.Around, semiMajorAxis = (low + high) / 2, eccentricity = (high - low) / (high + low), inclination = 0.1,
                    longitudeOfAscendingNode = 30, argumentOfPeriapsis = degrees / 10.0, epoch = from,
                };
                if (SphereEntry.TryFind(orbit, to.Orbit, to.GravParameterAround, to.SphereRadius, (from + before) / 2, (before - from) / 2 - 1, out entry)
                    && entry > before - 600)
                    return orbit;
            }
            throw new InvalidOperationException("no orbit leads to " + body);
        }

        private static OrbitSegment Turned(OrbitSegment orbit, double degrees)
        {
            orbit.argumentOfPeriapsis += degrees;
            return orbit;
        }

        /// <summary>
        /// Real careers: a ship on rails that went into another body has the orbit before and the orbit after, cut where
        /// stock changed them. The way there gives the same second, for the elements as they are stored.
        /// </summary>
        [Fact]
        public void TheRecordedOrbit_GivesTheSecondStockChangedItAt()
        {
            var seen = new List<string>();
            double worst = 0;
            foreach (string save in new[] { "cs-career-mun1", "cs-career-mun4" })
            {
                foreach (Recording rec in RivalFlightFlattenTests.LoadTrees(Path.Combine(FixtureCorpus.HarnessSavesRoot(), save)).SelectMany(t => t.Recordings.Values))
                {
                    for (int i = 1; i < rec.OrbitSegments.Count; i++)
                    {
                        OrbitSegment before = rec.OrbitSegments[i - 1], after = rec.OrbitSegments[i];
                        ReachedBody? to = Stock(after.bodyName);
                        if (to == null || to.Value.Around != before.bodyName || after.isPredicted)
                            continue;
                        double entry;
                        bool found = SphereEntry.TryFind(before, to.Value.Orbit, to.Value.GravParameterAround, to.Value.SphereRadius, after.startUT, 300, out entry);
                        worst = Math.Max(worst, found ? Math.Abs(entry - after.epoch) : double.PositiveInfinity);
                        seen.Add(FormattableString.Invariant($"{save} {rec.RecordingId} {before.bodyName}->{after.bodyName} start={after.startUT} epoch={after.epoch} entry={entry}"));
                    }
                }
            }
            Assert.True(seen.Count >= 4 && worst < 0.005, string.Join("\n", seen));
        }

        // ------------------------------------------------------------------ one player's timeline

        /// <summary>A probe whose flight ended at <see cref="Left"/> on the way to the Mun, unless the test turns it.</summary>
        private Recording Probe(string id = "probe", double end = Left, OrbitSegment? orbit = null, uint pid = 7, string guid = Guid1)
        {
            OrbitSegment on = orbit ?? toMun;
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("type", "Probe");
            snapshot.AddValue("sit", "ORBITING");
            var rec = new Recording
            {
                RecordingId = id, VesselName = "Mun probe", ExplicitStartUT = end - 1000, ExplicitEndUT = end, MergeState = MergeState.Immutable,
                PrecHash = Hash, GhostSnapshotHash = Hash, VesselSnapshot = snapshot, VesselPersistentId = pid, RecordedVesselGuid = guid,
            };
            LeaveOn(rec, on);
            return rec;
        }

        /// <summary>The flight ends in orbit, on this one.</summary>
        internal static void LeaveOn(Recording rec, OrbitSegment orbit)
        {
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = orbit.bodyName;
            rec.TerminalOrbitSemiMajorAxis = orbit.semiMajorAxis;
            rec.TerminalOrbitEccentricity = orbit.eccentricity;
            rec.TerminalOrbitInclination = orbit.inclination;
            rec.TerminalOrbitLAN = orbit.longitudeOfAscendingNode;
            rec.TerminalOrbitArgumentOfPeriapsis = orbit.argumentOfPeriapsis;
            rec.TerminalOrbitMeanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch;
            rec.TerminalOrbitEpoch = orbit.epoch;
        }

        private static void AddTree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = "Tree " + id, RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
            {
                rec.TreeId = id;
                tree.AddOrReplaceRecording(rec);
                RecordingStore.AddCommittedInternal(rec);
            }
            RecordingStore.AddCommittedTreeInternal(tree);
        }

        /// <summary>Another ship, on the pad at the time.</summary>
        private void FlyAnother()
        {
            Recording other = Probe("other", 21000, null, 9, Guid2);
            other.ExplicitStartUT = 19000;
            other.TerminalStateValue = TerminalState.Recovered;
            AddTree("t-other", other);
        }

        /// <summary>Stock says it at <see cref="Reported"/>; what the ledger and the capture make of it.</summary>
        private void Reach(string recorded = null, uint pid = 7, string guid = Guid1, bool recordedNow = false, double? crossed = null, string id = "Mun/Flyby")
        {
            Ledger.AddAction(new GameAction { Type = GameActionType.MilestoneAchievement, ActionId = id, MilestoneId = id, UT = Reported, RecordingId = recorded });
            FlybyCapture.Note(id, Reported, crossed ?? crossing + 0.4, recordedNow, pid, guid, "Mun probe");
        }

        private static byte[] Share(Func<string, ReachedBody?> bodies = null)
        {
            PublicState state = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false)
                { ReachedBody = bodies ?? Stock }.Snapshot(null).Shared;
            Standing standing = RaceSync.Compose(state, new StandingLook { DisplayName = "Ana", Look = 1, SiteSlot = 0 }, default(StandingGame));
            standing.PlayerId = "p_11111111111111111111111111111111";
            standing.Seq = 1;
            standing.ExportedRealTime = new DateTime(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);
            // The files are written by the exchange, which is not here.
            standing.Recordings.ForEach(r => r.Prec = r.Ghost = Hash);
            for (int i = 0; i < standing.Trees.Count; i++)
                standing.Trees[i] = new StandingTree { Id = standing.Trees[i].Id, Hash = Hash, Proof = Hash + Hash + Hash + Hash };
            standing.Milestones.AddRange(MilestoneTable.Build(state, new List<StandingMilestone>(), new Dictionary<string, int>(), 1).Rows);
            return StandingCodec.Write(standing, RaceFormat.Current);
        }

        private static Standing Read(byte[] file)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(file, out standing, out reason), reason);
            return standing;
        }

        /// <summary>
        /// The entry on another player's PC, from the bytes of the file and nothing else: <c>flight@date</c> and why it
        /// does not count. That PC knows no fly-by, no recording and no body.
        /// </summary>
        private static string OnTheBoardOfARival(byte[] file, string milestone = "Mun/Flyby")
        {
            Reset();
            Standing ana = Read(file);
            var bob = new Standing { PlayerId = "p_2", Seq = 1, FormatClass = RaceFormatClass.Current, Look = new StandingLook { DisplayName = "Bob" } };
            RaceBoard board = RaceBoard.Compute(new RaceManifest { LadderId = RaceFormat.LadderStandard1 },
                RacePlayerRecords.Build(new[] { new RivalStandingVerdict { PlayerId = ana.PlayerId, Shared = ana, Kept = seq => null } }, bob.PlayerId, bob.Look, bob, null, seq => null),
                null);
            BoardRow row = BoardFixture.Row(board, milestone);
            int player = board.Players.ToList().FindIndex(p => p.PlayerId == ana.PlayerId);
            BoardEntry entry = Assert.Single(row.Cells[player].Entries);
            Assert.Equal(entry.Unproved == null, row.Holders.Contains(player));
            return (entry.Unproved ?? "counts") + " @" + entry.Reached.UT.ToString("F2", CultureInfo.InvariantCulture) + " " + Assert.Single(ana.Milestones).RecordingId;
        }

        private string Counts(string flight)
        {
            return "counts @" + (Math.Floor(crossing * 100) / 100).ToString("F2", CultureInfo.InvariantCulture) + " " + flight;
        }

        /// <summary>In the Space Center or the Tracking Station: the ledger names no flight, and gives the end of the time step.</summary>
        [Fact]
        public void AShipNobodyFlies_IsCredited_WithTheDateOfItsOrbit()
        {
            AddTree("t1", Probe());
            Reach();
            Assert.True(crossing < Reported - 1);
            Assert.Equal(Counts("probe"), OnTheBoardOfARival(Share()));
        }

        /// <summary>The ledger names the flight that was being recorded; it stays as it is, and the share says better.</summary>
        [Fact]
        public void WithAnotherShipFlown_TheShipThatWasThereIsCredited()
        {
            AddTree("t1", Probe());
            FlyAnother();
            Reach("other");
            byte[] file = Share();
            Assert.Equal("other", Assert.Single(Ledger.Actions).RecordingId);
            Assert.Equal(Reported, Ledger.Actions[0].UT);
            Assert.Contains(logLines, l => l.Contains("[RaceExport] Fly-by of a ship nobody was flying: id=Mun/Flyby reported=20000.00") && l.Contains("flight=probe how=on-its-orbit"));
            Assert.Equal(Counts("probe"), OnTheBoardOfARival(file));
        }

        /// <summary>The other flight was taken back later: what the probe did stays.</summary>
        [Fact]
        public void TheFlightTheLedgerNamesIsGone_TheProbeKeepsIt()
        {
            AddTree("t1", Probe());
            Reach("discarded");
            Assert.Equal(Counts("probe"), OnTheBoardOfARival(Share()));
        }

        /// <summary>A share says the same after the save was loaded, or it would look like a new date.</summary>
        [Fact]
        public void TheShare_IsTheSameAfterALoad()
        {
            AddTree("t1", Probe());
            Reach();
            byte[] first = Share();
            var node = new RaceFactsNode();
            node.Note(false, new StandingMark[0], null, FactCapture.Flybys());
            var saved = new ConfigNode(node.ChildNodeName);
            node.Save(saved);
            FactCapture.ArmForLoadedSave(false, "test");
            FactCapture.ResetForTesting();
            FactCapture.ArmForLoadedSave(true, "test");
            Assert.Empty(FactCapture.Flybys());
            var loaded = new RaceFactsNode();
            loaded.Load(saved);
            loaded.Flybys.ForEach(f => Assert.True(FactCapture.NoteFlyby(f)));
            Assert.Equal(Encoding.UTF8.GetString(first), Encoding.UTF8.GetString(Share()));
        }

        /// <summary>The player took the probe over later, long after it was there.</summary>
        [Fact]
        public void FlownOnAfterwards_ItStillCounts()
        {
            Recording next = Probe("next", 40000);
            next.ExplicitStartUT = 39000;
            AddTree("t1", Probe());
            AddTree("t2", next);
            Reach();
            Assert.Equal(Counts("probe"), OnTheBoardOfARival(Share()));
        }

        /// <summary>The stage it dropped crosses the border first, and nothing shows where that was.</summary>
        [Fact]
        public void ADroppedStageThatIsThereFirst_CountsForTheShipOfItsMission()
        {
            Recording stage = Probe("stage", Left, null, 8, Guid2);
            stage.IsDebris = true;
            stage.TerminalStateValue = null;
            stage.VesselSnapshot = null;
            AddTree("t1", Probe(), stage);
            Reach(null, 8, Guid2, false, crossing - 3);
            Assert.Equal(Counts("probe"), OnTheBoardOfARival(Share()));
        }

        /// <summary>A stage in the background of the flown ship has a flight that covers the date.</summary>
        [Fact]
        public void DuringAFlightOfItsOwn_ItIsBookedToThatFlight()
        {
            Recording longer = Probe("longer", Reported + 100);
            longer.ExplicitStartUT = 1000;
            AddTree("t1", longer);
            FlyAnother();
            Reach("other");
            Standing shared = Read(Share());
            Assert.Null(shared.Milestones[0].Coast);
            Assert.Equal("longer", shared.Milestones[0].RecordingId);
        }

        [Fact]
        public void AFlownShip_KeepsItsFlight_AndIsDatedByTheCrossing()
        {
            Recording flown = Probe("flown", Reported + 100);
            flown.ExplicitStartUT = 1000;
            AddTree("t1", flown);
            Reach("flown", recordedNow: true, crossed: 19990.25);
            Assert.Equal("counts @19990.25 flown", OnTheBoardOfARival(Share()));
        }

        public enum Before { DockedOrRecovered, OnAnotherOrbit, TooEarly, NeverRecorded, OtherLaunchOfTheCraft, UnknownBodies }

        /// <summary>Everything else stays as it was: the date is on the board and does not count.</summary>
        [Theory]
        [InlineData(Before.DockedOrRecovered)]
        [InlineData(Before.OnAnotherOrbit)]
        [InlineData(Before.TooEarly)]
        [InlineData(Before.NeverRecorded)]
        [InlineData(Before.OtherLaunchOfTheCraft)]
        [InlineData(Before.UnknownBodies)]
        public void WithoutAShipLeftOnThatWay_NothingShowsIt(Before what)
        {
            if (what != Before.NeverRecorded)
                AddTree("t1", Probe(orbit: what == Before.OnAnotherOrbit ? Turned(toMun, 90) : toMun));
            if (what == Before.DockedOrRecovered)
                Ledger.AddAction(new GameAction { ActionId = "x", Type = GameActionType.VesselEnded, RecordingId = "probe", UT = 10000 });
            FlyAnother();
            Reach("other", guid: what == Before.OtherLaunchOfTheCraft ? Guid2 : Guid1, crossed: what == Before.TooEarly ? crossing - 500 : (double?)null);
            string said = OnTheBoardOfARival(Share(what == Before.UnknownBodies ? name => null : (Func<string, ReachedBody?>)null));
            Assert.StartsWith(FlightCover.NoFlight + " @", said);
        }

        /// <summary>A save from before this has no such facts, and its rows are shared as they were.</summary>
        [Fact]
        public void ARowWithoutAFact_IsSharedAsItIs()
        {
            AddTree("t1", Probe());
            Ledger.AddAction(new GameAction { Type = GameActionType.MilestoneAchievement, ActionId = "m", MilestoneId = "Mun/Flyby", UT = Reported });
            Assert.StartsWith(FlightCover.NoFlight + " @20000.00", OnTheBoardOfARival(Share()));
        }

        // ------------------------------------------------------------------ the check on every PC

        public enum Change { None, Date, NoShipLeft, ShipTakenBefore, OrbitTurned, OtherBody, NoOrbit, OrbitNoGameHas, EndlessOrbit }

        /// <summary>A date after the end of the flight needs all of it: the ship left alone, and an orbit that is there then.</summary>
        [Theory]
        [InlineData(Change.None, true)]
        [InlineData(Change.Date, false)]
        [InlineData(Change.NoShipLeft, false)]
        [InlineData(Change.ShipTakenBefore, false)]
        [InlineData(Change.OrbitTurned, false)]
        [InlineData(Change.OtherBody, false)]
        [InlineData(Change.NoOrbit, false)]
        [InlineData(Change.OrbitNoGameHas, false)]
        [InlineData(Change.EndlessOrbit, false)]
        public void ADateAfterTheFlight_CountsOnlyWithAWayThere(Change what, bool counts)
        {
            AddTree("t1", Probe());
            Reach();
            Standing standing = Read(Share());
            StandingMilestone row = standing.Milestones[0];
            StandingLeftover ship = Assert.Single(standing.Leftovers);
            OrbitSegment orbit = row.Coast.LastOrbit;
            switch (what)
            {
                case Change.Date: row.UT -= 60; break;
                case Change.NoShipLeft: standing.Leftovers.Clear(); break;
                case Change.ShipTakenBefore: ship.UntilUT = row.UT - 5; standing.Leftovers[0] = ship; break;
                case Change.OrbitTurned: orbit = Turned(orbit, 5); break;
                case Change.OtherBody: row.MilestoneId = "Minmus/Flyby"; break;
                case Change.OrbitNoGameHas: orbit.semiMajorAxis = double.NaN; break;
                case Change.EndlessOrbit: orbit.eccentricity = 1; break;
            }
            row.Coast = what == Change.NoOrbit ? null : new CoastToBody(orbit, row.Coast.Reached, row.Coast.GravParameter, row.Coast.SphereRadius);
            Assert.Equal(counts ? null : FlightCover.NotCovered, new FlightCover(standing.Recordings, standing.Leftovers).WhyNotProved(row));
        }

        [Fact]
        public void AWayThatDoesNotRead_IsNoStanding()
        {
            AddTree("t1", Probe());
            Reach();
            string text = Encoding.UTF8.GetString(Share());
            Assert.Contains("COAST", text);
            foreach (string key in new[] { "gravParameter", "sma", "sphereRadius", "epoch" })
            {
                int at = text.LastIndexOf("\t" + key + " = ", StringComparison.Ordinal), end = text.IndexOf('\n', at);
                string torn = text.Remove(at, end - at + 1);
                Standing read;
                string reason;
                Assert.False(StandingCodec.TryRead(StandingCodec.WithProof(Encoding.UTF8.GetBytes(torn.Substring(0, torn.LastIndexOf("// ", StringComparison.Ordinal)))), out read, out reason));
                Assert.Equal(RaceLinkCodec.MissingPrefix + key, reason);
            }
        }

        // ------------------------------------------------------------------ what is noted

        /// <summary>Single player: the switch is off, and nothing is noted or logged.</summary>
        [Fact]
        public void OutsideAMultiplayerSave_NothingIsNoted()
        {
            FactCapture.ArmForLoadedSave(false, "test");
            FlybyCapture.Note("Mun/Flyby", 100, 99, false, 7, Guid1, "Mun probe");
            Assert.Empty(FactCapture.Flybys());
            Assert.DoesNotContain(logLines, l => l.Contains("Fly-by noted"));
        }

        [Fact]
        public void ANotedFlyby_SaysWhatTheOracleReads_Once()
        {
            AddTree("t1", Probe());
            FlybyCapture.Note("Mun/Flyby", 20000, 19876.5, false, 7, Guid1, "Mun probe");
            FlybyCapture.Note("Mun/Flyby", 20000, 19876.5, false, 7, Guid1, "Mun probe");
            string line = Assert.Single(logLines.FindAll(l => l.Contains("Fly-by noted")));
            Assert.EndsWith("[FactCapture] Fly-by noted: id=Mun/Flyby ut=20000.00 crossed=19876.50 recordedNow=False flight=probe pid=7 vessel='Mun probe'", line);
            Assert.Equal("probe", Assert.Single(FactCapture.Flybys()).RecordingId);
        }

        [Theory]
        [InlineData(19500, 20000, 1000, 19500)]
        [InlineData(18000, 20000, 1000, 20000)]
        [InlineData(20001, 20000, 1000, 20000)]
        [InlineData(double.NaN, 20000, 1000, 20000)]
        [InlineData(20000, 20000, 0.02, 20000)]
        public void TheCrossing_IsTheStartOfTheNewOrbit_WhenThatIsWithinTheLastStep(double epoch, double ut, double step, double crossed)
        {
            Assert.Equal(crossed, FlybyCapture.CrossedAt(epoch, ut, step));
        }
    }
}
