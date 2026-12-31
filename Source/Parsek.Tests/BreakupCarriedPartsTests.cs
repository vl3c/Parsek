using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that breaks up piece by piece explodes only the parts it really lost at each step (todo
    /// BREAKUP-EXPLODES-THE-WHOLE-SHIP-EACH-STEP, the Poll probe in the owner's Jool rewatch of
    /// 2026-12-26: recordings of 9, 8 and 6 parts, each Destroyed where the next begins).
    /// </summary>
    [Collection("Sequential")]
    public class BreakupCarriedPartsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public BreakupCarriedPartsTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode Snapshot(params uint[] pids)
        {
            var node = new ConfigNode("VESSEL");
            foreach (uint pid in pids)
            {
                ConfigNode part = node.AddNode("PART");
                part.AddValue("name", "probe");
                part.AddValue("persistentId", pid.ToString());
            }
            return node;
        }

        private static Recording Rec(string id, double start, double end, TerminalState terminal, params uint[] pids)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = "Poll 1", TreeId = "tree", TerminalStateValue = terminal,
                ExplicitStartUT = start, ExplicitEndUT = end, GhostVisualSnapshot = Snapshot(pids),
            };
            rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Jool", altitude = 9000 });
            if (end > start)
                rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Jool", altitude = 8000 });
            return rec;
        }

        private static BranchPoint Split(string id, double ut, string parent, BranchPointType type = BranchPointType.Breakup)
            => new BranchPoint { Id = id, UT = ut, Type = type, ParentRecordingIds = new List<string> { parent } };

        private static RecordingTree Tree(BranchPoint[] splits, params Recording[] recordings)
        {
            var tree = new RecordingTree { Id = "tree", TreeName = "Jool" };
            foreach (Recording rec in recordings)
                tree.AddOrReplaceRecording(rec);
            tree.BranchPoints.AddRange(splits);
            return tree;
        }

        private static Recording From(string split, Recording rec)
        {
            rec.ParentBranchPointId = split;
            return rec;
        }

        private static uint[] Sorted(HashSet<uint> pids) => pids?.OrderBy(p => p).ToArray();

        /// <summary>The parts the ending of <paramref name="rec"/> explodes, all of them still on the ghost.</summary>
        private static uint[] Exploded(Recording rec, HashSet<uint> carriedOn)
        {
            var pids = new List<uint>();
            GhostPlaybackLogic.CollectVesselEndBlastParts(rec.GhostVisualSnapshot,
                new HashSet<uint>(VesselSnapshotOps.CollectPartPersistentIds(rec.GhostVisualSnapshot)),
                pid => new Vector3d(pid, 0, 0), name => 0.5f, 0.0, pids, new List<Vector3d>(), new List<double>(),
                carriedOnPids: carriedOn);
            return pids.ToArray();
        }

        [Fact]
        public void EachStepExplodesOnlyWhatItLost()
        {
            Recording nine = Rec("nine", 0, 100, TerminalState.Destroyed, 1, 2, 3, 4, 5, 6, 7, 8, 9);
            // The piece's first sample comes half a second late in flights before 1.0.6; its breakup does not.
            Recording eight = From("bp1", Rec("eight", 100.5, 101.2, TerminalState.Destroyed, 2, 3, 4, 5, 6, 7, 8, 9));
            Recording six = From("bp2", Rec("six", 101.2, 102.6, TerminalState.Destroyed, 4, 5, 6, 7, 8, 9));
            RecordingTree tree = Tree(
                new[] { Split("bp1", 100, "nine"), Split("bp2", 101.2, "eight") }, nine, eight, six);

            Assert.Equal(new uint[] { 1 }, Exploded(nine, BreakupCarriedParts.Find(nine, tree, out int pieces)));
            Assert.Equal(1, pieces);
            Assert.Equal(new uint[] { 2, 3 }, Exploded(eight, BreakupCarriedParts.Find(eight, tree, out _)));
            // The last one has no piece: it goes whole.
            Assert.Null(BreakupCarriedParts.Find(six, tree, out pieces));
            Assert.Equal(0, pieces);
            Assert.Equal(6, Exploded(six, null).Length);
        }

        [Fact]
        public void DebrisCarriesItsPartsToo_AndSeveralPiecesAddUp()
        {
            Recording ship = Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2, 3, 4);
            Recording left = From("bp", Rec("left", 100, 130, TerminalState.Destroyed, 2));
            left.IsDebris = true;
            Recording right = From("bp", Rec("right", 100, 160, TerminalState.Landed, 3));
            HashSet<uint> carried = BreakupCarriedParts.Find(
                ship, Tree(new[] { Split("bp", 100, "ship") }, ship, left, right), out int pieces);
            Assert.Equal(new uint[] { 2, 3 }, Sorted(carried));
            Assert.Equal(2, pieces);
        }

        [Fact]
        public void APieceGoneAtOnce_ExplodesWithTheShip()
        {
            Recording ship = Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2, 3);
            Recording gone = From("bp", Rec("gone", 100, 100, TerminalState.Destroyed, 2));
            Recording blink = From("bp", Rec("blink", 100, 100.04, TerminalState.Destroyed, 3));
            Assert.Null(BreakupCarriedParts.Find(
                ship, Tree(new[] { Split("bp", 100, "ship") }, ship, gone, blink), out _));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.3)]
        public void APieceGoneBeforeItsWindowClosed_ExplodesWithTheShip(double splitAfterFirstBreak)
        {
            // As the recorder writes it: dated by the window's first break, one sample when it came off.
            double diesAt = 100 + splitAfterFirstBreak;
            Recording ship = Rec("ship", 0, diesAt, TerminalState.Destroyed, 1, 2, 3);
            BranchPoint split = Split("bp", 100, "ship");
            split.CoalesceWindow = 0.5;
            split.BreakupDuration = splitAfterFirstBreak;
            RecordingTree tree = Tree(new[] { split }, ship);
            Recording piece = ParsekFlight.CreateBreakupChildRecording(tree, split, 42, null, true, "Debris",
                Rec("shape", 0, 1, TerminalState.Destroyed, 2, 3).GhostVisualSnapshot,
                new TrajectoryPoint { ut = diesAt, bodyName = "Kerbin" }, 0, "ship");
            Assert.Single(piece.Points);
            Assert.Null(BreakupCarriedParts.Find(ship, tree, out _));
        }

        [Theory]
        // The coalescer dates the split by its first joint break; the ship died later in the same window.
        [InlineData(99.6, true)]
        [InlineData(100.0, true)]
        // A stage dropped long before the crash.
        [InlineData(60.0, false)]
        // A later split of what was left.
        [InlineData(101.0, false)]
        public void OnlyASplitWhereTheRecordingEndsCounts(double splitUT, bool expected)
        {
            Recording ship = Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2);
            Recording piece = From("bp", Rec("piece", splitUT, 200, TerminalState.Landed, 2));
            Assert.Equal(expected, BreakupCarriedParts.Find(
                ship, Tree(new[] { Split("bp", splitUT, "ship") }, ship, piece), out _) != null);
        }

        [Fact]
        public void AShipThatFliesOn_AndAnotherShipsPieces_AreNotAsked()
        {
            Recording piece = From("bp", Rec("piece", 100, 200, TerminalState.Landed, 2));
            // The root survived the joint break: the recording did not end Destroyed.
            Recording survivor = Rec("ship", 0, 100, TerminalState.SubOrbital, 1, 2);
            Assert.Null(BreakupCarriedParts.Find(
                survivor, Tree(new[] { Split("bp", 100, "ship") }, survivor, piece), out _));
            // Same craft, same moment, but the piece came off the sister ship (part ids are craft-baked).
            Recording ship = Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2);
            Assert.Null(BreakupCarriedParts.Find(
                ship, Tree(new[] { Split("bp", 100, "sister") }, ship, piece), out _));
            // A dock is no split.
            Assert.Null(BreakupCarriedParts.Find(
                ship, Tree(new[] { Split("bp", 100, "ship", BranchPointType.Dock) }, ship, piece), out _));
        }

        [Fact]
        public void TheLinkOfTheEndedRecordingIsEnough()
        {
            // A chain's last piece holds the link while the branch point still names the chain's head.
            Recording tail = Rec("tail", 50, 100, TerminalState.Destroyed, 1, 2);
            tail.ChildBranchPointId = "bp";
            Recording piece = From("bp", Rec("piece", 100, 200, TerminalState.Landed, 2));
            Assert.Equal(new uint[] { 2 }, Sorted(BreakupCarriedParts.Find(
                tail, Tree(new[] { Split("bp", 100, "head") }, tail, piece), out _)));
        }

        [Fact]
        public void OfEnding_ReadsTheCommittedTree_AlsoForAFurtherShipsRow()
        {
            Recording ship = Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2, 3);
            Recording piece = From("bp", Rec("piece", 100, 200, TerminalState.Landed, 2, 3));
            RecordingStore.AddCommittedTreeForTesting(Tree(new[] { Split("bp", 100, "ship") }, ship, piece));

            Assert.Equal(new uint[] { 2, 3 }, Sorted(BreakupCarriedParts.OfEnding(ship)));
            Assert.Contains(logLines, l => l.Contains("[ExplosionFx]")
                && l.Contains("Breakup ending: rec=ship \"Poll 1\" endUT=100.00 goes on in pieces=1 carriedParts=2"));

            var row = new MockTrajectory { TerminalStateValue = TerminalState.Destroyed, RecordingId = "ship#ship2" };
            Assert.Equal(new uint[] { 2, 3 }, Sorted(BreakupCarriedParts.OfEnding(row)));
            Assert.Null(BreakupCarriedParts.OfEnding(null));
            Assert.Null(BreakupCarriedParts.OfEnding(piece));
        }

        [Fact]
        public void EverySceneAsksBeforeItExplodes()
        {
            Assert.Contains("engine.ResolvePartsCarriedOn = BreakupCarriedParts.OfEnding;", Code("Controllers", "ParsekFlight.cs"));
            Assert.Contains("ResolvePartsCarriedOn?.Invoke(traj)))", Code("Ghost", "GhostPlaybackEngine.SpawnDestroy.cs"));
            Assert.Contains("BreakupCarriedParts.OfEnding(rec);", Code("Controllers", "ParsekKSC.cs"));
            Assert.Contains("BreakupCarriedParts.OfEnding(previewRecording)", Code("Controllers", "ParsekFlightPlaybackHost.cs"));
        }

        [Fact]
        public void AnEndingThatLostNothing_SaysSoInTheSpaceCenter()
        {
            Assert.Equal("Ending for ghost #2 \"Poll 1\": nothing drawn (every part left flies on in a piece of the breakup)"
                + " vesselLength=3.0m", GhostPlaybackLogic.FormatKscEndingLine(2, "Poll 1", 3.0f, true, allCarriedOn: true));
        }

        // ---- the ship stays drawn until its next recording's ghost is (SeamCarry) ----

        private static Recording Ends(string split, Recording rec)
        {
            rec.ChildBranchPointId = split;
            return rec;
        }

        [Fact]
        public void EachStepIsASeam_TheLastOneIsNot()
        {
            Recording nine = Ends("bp1", Rec("nine", 0, 100, TerminalState.Destroyed, 1, 2, 3, 4));
            Recording eight = Ends("bp2", From("bp1", Rec("eight", 100.02, 101.2, TerminalState.Destroyed, 2, 3, 4)));
            Recording six = From("bp2", Rec("six", 101.2, 102.6, TerminalState.Destroyed, 3, 4));
            List<SeamCarryLink> links = SeamCarry.BuildLinks(new[] { nine, eight, six });
            Assert.Equal(new[] { 0, 1 }, links.Select(l => l.From));
            Assert.Equal(new[] { 1 }, links[0].Successors);
            Assert.Equal(100.02, links[0].UntilUT, 6);
            Assert.All(links, l => Assert.True(l.WaitsForBuild));
        }

        // catches: a ghost kept where no ship goes on: only debris, a kerbal who got out, a piece gone at once.
        [Fact]
        public void NoSeam_WhereTheShipIsReallyGone()
        {
            Recording Ship() => Ends("bp", Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2));
            Recording debris = From("bp", Rec("debris", 100.02, 130, TerminalState.Destroyed, 2));
            debris.IsDebris = true;
            Recording kerbal = From("bp", Rec("kerbal", 100.02, 130, TerminalState.Landed, 7));
            kerbal.EvaCrewName = "Bob Kerman";
            Recording gone = From("bp", Rec("gone", 100.02, 100.05, TerminalState.Destroyed, 2));
            Assert.Empty(SeamCarry.BuildLinks(new[] { Ship() }));
            Assert.Empty(SeamCarry.BuildLinks(new[] { Ship(), debris, kerbal, gone }));
            Assert.Null(BreakupCarriedParts.Find(
                Ship(), Tree(new[] { Split("bp", 100, "ship") }, debris, kerbal, gone), out _, shipsOnly: true));
        }

        [Fact]
        public void TheOldGhostKeepsThePartsOfTheShipAlone_DebrisIsDrawnByItsOwn()
        {
            Recording ship = Ends("bp", Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2, 3, 4));
            Recording rest = From("bp", Rec("rest", 100.02, 160, TerminalState.Landed, 3, 4));
            Recording debris = From("bp", Rec("debris", 100.02, 130, TerminalState.Destroyed, 2));
            debris.IsDebris = true;
            RecordingStore.AddCommittedTreeForTesting(Tree(new[] { Split("bp", 100, "ship") }, ship, rest, debris));

            HashSet<uint> kept = BreakupCarriedParts.OfNextShips(ship);
            Assert.Equal(new uint[] { 3, 4 }, Sorted(kept));
            Assert.Equal(new uint[] { 2, 3, 4 }, Sorted(BreakupCarriedParts.OfEnding(ship)));
            Assert.Null(BreakupCarriedParts.OfNextShips(rest));

            var state = new GhostPlaybackState { logicalPartIds = new HashSet<uint> { 1, 2, 3, 4 } };
            Assert.Equal(new uint[] { 1, 2 }, GhostPlaybackLogic.TakePartsExcept(state, kept).OrderBy(p => p));
            Assert.Equal(new uint[] { 3, 4 }, Sorted(state.logicalPartIds));
            Assert.Empty(GhostPlaybackLogic.TakePartsExcept(state, kept));
        }

        private static GhostPlaybackState DrawnGhost()
        {
            // Alive to Unity's null check without native code.
            var ghost = (GameObject)FormatterServices.GetUninitializedObject(typeof(GameObject));
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(ghost, new IntPtr(1));
            return new GhostPlaybackState { ghost = ghost };
        }

        [Theory]
        // clock, a ship goes on, carried (it ends at 100, the next one starts at 100.02 and is never built)
        [InlineData(100.01, true, true)]
        [InlineData(100.3, true, true)]
        [InlineData(100.6, true, false)]
        [InlineData(100.01, false, false)]
        public void TheEngineCarriesTheBrokenShip_OnlyWhileAShipGoesOn_AndNotForLong(double ut, bool goesOn, bool carried)
        {
            Recording ship = Ends("bp", Rec("ship", 0, 100, TerminalState.Destroyed, 1, 2));
            Recording rest = From("bp", Rec("rest", 100.02, 160, TerminalState.Landed, 2));
            var flags = new TrajectoryPlaybackFlags[2];
            new SeamCarryTable().Stamp(flags, new List<Recording> { ship, rest }, 1);
            int asked = 0;
            var engine = new GhostPlaybackEngine(null)
            {
                ResolvePartsOfNextShips = t => { asked++; return goesOn ? new HashSet<uint> { 2 } : null; },
            };
            GhostPlaybackState state = DrawnGhost();
            Assert.False(engine.IsCarriedAcrossSeam(0, ship, flags[0], 99.9, state, out _));
            Assert.Equal(0, asked);
            Assert.Equal(carried, engine.IsCarriedAcrossSeam(0, ship, flags[0], ut, state, out _));
            Assert.Equal(carried, engine.IsCarriedAcrossSeam(0, ship, flags[0], ut, state, out _));
            // The recordings are asked once a ghost, and not at all once the wait is over.
            Assert.Equal(ut > 100.52 ? 0 : 1, asked);
        }

        [Fact]
        public void ThePartEventsOfTheLastTickAreNotAppliedToTheCarriedShip()
        {
            Assert.Equal(99.97, GhostPlaybackEngine.PartsUTOfABreakup(new GhostPlaybackState { drawnUT = 99.97 }, 100), 6);
            Assert.Equal(100, GhostPlaybackEngine.PartsUTOfABreakup(new GhostPlaybackState(), 100), 6);
        }

        [Fact]
        public void TheLostPartsExplodeAtTheEnd_NotWhenTheGhostGoes_AndOnlyOnce()
        {
            string render = Code("Ghost", "GhostPlaybackEngine.InRangeRender.cs");
            Assert.Contains("if (brokeUp && seamBaseUT + carrySeconds > traj.EndUT)", render);
            Assert.Contains("LosePartsAtSeam(i, traj, state, ctx.warpRate);", render);
            string end = Code("Ghost", "GhostPlaybackEngine.SpawnDestroy.cs");
            int spent = end.IndexOf("if (EndCarriedBreakup(state, traj, recIdx))", StringComparison.Ordinal);
            Assert.InRange(spent, 1, end.IndexOf("PlayDestroyedExplosion(state, traj, recIdx);", StringComparison.Ordinal));
            Assert.Contains("engine.ResolvePartsOfNextShips = BreakupCarriedParts.OfNextShips;", Code("Controllers", "ParsekFlight.cs"));
        }

        // The Space Center builds a ghost in the frame it starts, so it has nothing to wait for: the explosion is not held back.
        [Fact]
        public void TheSpaceCenterDoesNotHoldABrokenShip()
        {
            string ksc = Code("Controllers", "ParsekKSC.cs");
            Assert.Contains("out double heldUT) && !BreaksUpAtItsEnd(rec)", ksc);
            Assert.Contains("if (!BreaksUpAtItsEnd(rec)) GhostPlaybackLogic.HoldAtSeam(",
                System.Text.RegularExpressions.Regex.Replace(ksc, "\\s+", " "));
        }

        private static string Code(string folder, string file) => SourceScanText.ReadCode(Path.Combine(
            SyntheticRecordingTests.ResolveProjectRoot(), "Source", "Parsek", folder, file));
    }
}
