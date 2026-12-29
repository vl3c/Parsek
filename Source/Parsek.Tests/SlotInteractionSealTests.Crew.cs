using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Rule 10 of design section 1.8 (owner, 2026-12-29): once a kerbal who was aboard a Re-Fly
    /// slot's vessel at the separation has been on a later saved flight, that slot is closed for
    /// good. Mission A's stage (slot 1) crashes with Jebediah aboard; mission J is his next flight.
    /// </summary>
    public partial class SlotInteractionSealTests
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Bob = "Bob Kerman";
        private const string Val = "Valentina Kerman";
        private const string Rookie = "Corbert Kerman";
        private const double NextFlightUT = 2000.0;

        /// <summary>Seats <paramref name="kerbals"/> in <paramref name="rec"/>; <c>Owner&lt;Flier</c>
        /// is a stand-in in his owner's seat, written the way the recorder writes it.</summary>
        private static Recording Aboard(Recording rec, params string[] kerbals)
        {
            var snapshot = new ConfigNode("VESSEL");
            ConfigNode part = snapshot.AddNode("PART");
            part.AddValue("name", "mk1pod.v2");
            foreach (string kerbal in kerbals)
            {
                string[] pair = kerbal.Split('<');
                part.AddValue("crew", pair[0]);
                if (pair.Length == 2)
                    (snapshot.GetNode(KerbalsModule.SeatedStandInNodeName)
                        ?? snapshot.AddNode(KerbalsModule.SeatedStandInNodeName)).AddValue("seat", pair[0] + "|" + pair[1]);
            }
            rec.GhostVisualSnapshot = snapshot;
            return rec;
        }

        /// <summary>Mission A with <paramref name="stageCrew"/> in the stage that crashes; the station
        /// keeps Bob, the ship before the separation held them all.</summary>
        private static RecordingTree MissionAWithCrew(params string[] stageCrew)
        {
            RecordingTree a = MissionA();
            Aboard(a.Recordings["a_root"], stageCrew.Concat(new[] { Bob }).ToArray());
            Aboard(a.Recordings["a_station"], Bob);
            Aboard(a.Recordings["a_stage"], stageCrew);
            return a;
        }

        private static RecordingTree NextFlight(string id, params string[] crew)
            => Tree("tree_" + id, Aboard(Rec(id, "tree_" + id, 77u, "cccccccc000000000000000000000001",
                NextFlightUT, NextFlightUT + 100, TerminalState.Recovered), crew));

        private static bool CrewClaim(RecordingTree slotTree, string slotRec, out SlotInteractionSeal.SealingClaim claim,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null, ICollection<string> excluded = null,
            double rewindUT = RpUT, string bp = "bp_sep", params RecordingTree[] others)
        {
            var trees = new List<RecordingTree> { slotTree };
            trees.AddRange(others);
            return SlotInteractionSeal.TryFindCrewClaim(rewindUT, Slot(slotTree, slotRec), slotRec, slotTree.Id,
                trees, supersedes, bp, excluded, r => EffectiveState.WhoFlew(r), out claim);
        }

        // ---------------------------------------------------------------- who closes it

        // catches: a crash whose dead kerbal has flown again staying open (he would be in two places).
        [Fact]
        public void Crew_AKerbalOfTheCrashFliesAgain_ClosesIt_TheOtherHalfStaysOpen()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(CrewClaim(a, "a_stage", out claim, others: NextFlight("j", Jeb, Val)));
            Assert.Equal(SlotInteractionSeal.CrewReasonCode, claim.ReasonCode);
            Assert.Equal(SlotInteractionSeal.KindCrew, claim.Kind);
            Assert.Equal(Jeb, claim.CrewName);
            Assert.Equal("j", claim.ClaimantRecordingId);
            Assert.Equal("tree_j", claim.TreeId);
            Assert.Equal(NextFlightUT, claim.UT);
            Assert.Equal("Jebediah Kerman has flown again since - this flight is sealed", claim.PlayerReason);
            Assert.False(claim.IdentityPositive);
            Assert.False(CrewClaim(a, "a_station", out claim, others: NextFlight("j", Jeb, Val)));
        }

        [Fact]
        public void Crew_AFlightWithOthersOrFromBeforeTheSeparation_DoesNotCloseIt()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(CrewClaim(a, "a_stage", out claim, others: NextFlight("v", Val)));
            // His own earlier flight, and one flown earlier in time after a rewind.
            RecordingTree early = NextFlight("j", Jeb);
            early.Recordings["j"].ExplicitStartUT = 100;
            early.Recordings["j"].ExplicitEndUT = 9000;
            Assert.False(CrewClaim(a, "a_stage", out claim, others: early));
            // Debris carries nobody anywhere, and a flight is no saved one until it is committed.
            RecordingTree debris = NextFlight("j", Jeb);
            debris.Recordings["j"].IsDebris = true;
            Assert.False(CrewClaim(a, "a_stage", out claim, others: debris));
            RecordingTree running = NextFlight("j", Jeb);
            running.Recordings["j"].MergeState = MergeState.NotCommitted;
            Assert.False(CrewClaim(a, "a_stage", out claim, others: running));
        }

        // catches: reading the seat's owner instead of the kerbal who sat there, both ways round.
        [Fact]
        public void Crew_AStandInIsHimself_NotTheKerbalHeStandsInFor()
        {
            SlotInteractionSeal.SealingClaim claim;
            // Jeb died; a stand-in flies in his seat: Jeb's crash stays open.
            RecordingTree a = MissionAWithCrew(Jeb);
            Assert.False(CrewClaim(a, "a_stage", out claim, others: NextFlight("s", Jeb + "<" + Rookie)));
            // The stand-in died in Jeb's seat: Jeb's own flight closes nothing, the stand-in's does.
            a = MissionAWithCrew(Jeb + "<" + Rookie);
            Assert.False(CrewClaim(a, "a_stage", out claim, others: NextFlight("j", Jeb)));
            Assert.True(CrewClaim(a, "a_stage", out claim, others: NextFlight("s", Val + "<" + Rookie)));
            Assert.Equal(Rookie, claim.CrewName);
        }

        [Fact]
        public void Crew_TheEarliestFlightIsNamed()
        {
            RecordingTree a = MissionAWithCrew(Jeb, Val);
            RecordingTree later = NextFlight("later", Jeb), earlier = NextFlight("earlier", Val);
            earlier.Recordings["earlier"].ExplicitStartUT = NextFlightUT - 500;
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(CrewClaim(a, "a_stage", out claim, others: new[] { later, earlier }));
            Assert.Equal(Val, claim.CrewName);
        }

        // ---------------------------------------------------------------- the piece's own branch

        // catches: the piece's own later recordings (an EVA of its crew, a switch back to it) closing it.
        [Fact]
        public void Crew_ThePiecesOwnBranch_DoesNotCloseIt()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            Recording walk = Rec("a_walk", "tree_a", 91u, null, 420, 470, TerminalState.Boarded, parentBp: "bp_eva");
            walk.EvaCrewName = Jeb;
            a.AddOrReplaceRecording(walk);
            a.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_eva", UT = 420, Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { "a_stage" },
                ChildRecordingIds = new List<string> { "a_walk" },
            });
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(CrewClaim(a, "a_stage", out claim));
            // The same tree's recording that the piece never reached is another flight of his.
            a.AddOrReplaceRecording(Aboard(Rec("a_again", "tree_a", 92u, null, 3000, 3100, TerminalState.Landed), Jeb));
            Assert.True(CrewClaim(a, "a_stage", out claim));
            Assert.Equal("a_again", claim.ClaimantRecordingId);
        }

        // catches: the Re-Fly of the slot closing it (its fork, before and after the merge writes the
        // row), and a recording a Re-Fly replaced counting although it never happened any more.
        [Fact]
        public void Crew_AReFlyForkAndAReplacedRecording_DoNotCloseIt()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            a.AddOrReplaceRecording(Aboard(Rec("a_fork", "tree_a", 93u, null, RpUT + 1, 600, TerminalState.Landed), Jeb));
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(CrewClaim(a, "a_stage", out claim));
            Assert.False(CrewClaim(a, "a_stage", out claim, excluded: new HashSet<string> { "a_fork" }));
            var toFork = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { OldRecordingId = "a_stage", NewRecordingId = "a_fork" },
            };
            Assert.False(CrewClaim(a, "a_stage", out claim, supersedes: toFork));

            a = MissionAWithCrew(Jeb);
            a.AddOrReplaceRecording(Aboard(Rec("a_old", "tree_a", 94u, null, 900, 950, TerminalState.Destroyed), Jeb));
            var replaced = new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { OldRecordingId = "a_old", NewRecordingId = "a_elsewhere" },
            };
            Assert.True(CrewClaim(a, "a_stage", out claim));
            Assert.False(CrewClaim(a, "a_stage", out claim, supersedes: replaced));
        }

        // The half that flies on after a breakup keeps its recording from before, whose start crew
        // still names the kerbals of the piece that broke off, and so do its later chain segments.
        // catches: the survivor's slot closing over the piece's kerbal, and the piece's slot closing
        // over the survivor's own later segment.
        [Fact]
        public void Crew_ABreakupsSurvivor_DoesNotCountTheKerbalsOfThePieces()
        {
            RecordingTree a = Tree("tree_k",
                Aboard(Rec("k_ship", "tree_k", 1u, null, 10, 100, null), Jeb, Bob),
                Aboard(Rec("k_ship2", "tree_k", 1u, null, 100, 200, TerminalState.Landed), Jeb, Bob),
                Aboard(Rec("k_piece", "tree_k", 2u, null, 50, 60, TerminalState.Destroyed, parentBp: "bp_break"), Jeb));
            for (int i = 0; i < 2; i++)
            {
                Recording segment = a.Recordings[i == 0 ? "k_ship" : "k_ship2"];
                segment.ChainId = "chain";
                segment.ChainIndex = i;
            }
            a.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_break", UT = 50, Type = BranchPointType.Breakup,
                ParentRecordingIds = new List<string> { "k_ship" },
                ChildRecordingIds = new List<string> { "k_piece" },
            });
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(CrewClaim(a, "k_piece", out claim, rewindUT: 50, bp: "bp_break"));
            Assert.False(CrewClaim(a, "k_ship", out claim, rewindUT: 50, bp: "bp_break", others: NextFlight("j", Jeb)));
            Assert.True(CrewClaim(a, "k_piece", out claim, rewindUT: 50, bp: "bp_break", others: NextFlight("j", Jeb)));
            Assert.True(CrewClaim(a, "k_ship", out claim, rewindUT: 50, bp: "bp_break", others: NextFlight("b", Bob)));
        }

        // The ship's recording is cut at 40 by the real optimizer pass, before the breakup at 50: the
        // breakup's parent link moves to a later piece, while the slot keeps the first one's id.
        // catches: the survivor's slot closing over a kerbal who had left with the piece.
        [Fact]
        public void Crew_ABreakupAfterAnOptimizerCut_StillTakesThePiecesKerbalsOffTheShip()
        {
            Recording ship = Aboard(Rec("k_ship", "tree_k", 1u, null, 10, 100, TerminalState.Destroyed), Jeb, Bob);
            ship.TrackSections.Add(CutSection(SegmentEnvironment.Atmospheric, 10, 40));
            ship.TrackSections.Add(CutSection(SegmentEnvironment.ExoBallistic, 40, 100));
            ship.Points.Clear();
            foreach (TrackSection section in ship.TrackSections) ship.Points.AddRange(section.frames);
            RecordingTree a = Tree("tree_k", ship,
                Aboard(Rec("k_piece", "tree_k", 2u, null, 50, 60, TerminalState.Destroyed, parentBp: "bp_break"), Bob));
            a.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_break", UT = 50, Type = BranchPointType.Breakup,
                ParentRecordingIds = new List<string> { "k_ship" },
                ChildRecordingIds = new List<string> { "k_piece" },
            });
            Commit(a);
            CommittedListOptimizer.RunOptimizationPass();

            Assert.NotEqual("k_ship", a.BranchPoints[0].ParentRecordingIds[0]);
            SlotInteractionSeal.SealingClaim claim;
            Assert.False(CrewClaim(a, "k_ship", out claim, rewindUT: 50, bp: "bp_break", others: NextFlight("b", Bob)));
            Assert.True(CrewClaim(a, "k_ship", out claim, rewindUT: 50, bp: "bp_break", others: NextFlight("j", Jeb)));
            Assert.True(CrewClaim(a, "k_piece", out claim, rewindUT: 50, bp: "bp_break", others: NextFlight("b", Bob)));
        }

        private static TrackSection CutSection(SegmentEnvironment environment, double startUT, double endUT)
        {
            var frames = new List<TrajectoryPoint>();
            for (double ut = startUT; ut <= endUT; ut += 5)
                frames.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", altitude = ut * 1750 });
            return new TrackSection
            {
                environment = environment, referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT, endUT = endUT, frames = frames,
            };
        }

        // ---------------------------------------------------------------- the gates

        // catches: the Unfinished Flights row and the start gate offering the closed crash, and the
        // verdict cache keeping "open" over the commit that closes it.
        [Fact]
        public void Live_TheCrashStopsBeingOffered_AndTheGateSaysWhy()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            Commit(a);
            RewindPoint rp = InstallScenario(RpA());
            string reason;
            Assert.True(UnfinishedFlightClassifier.TryQualify(a.Recordings["a_stage"], rp.ChildSlots[1], rp, out reason), reason);
            Assert.True(RewindInvoker.CanInvoke(rp, rp.ChildSlots[1], out reason), reason);

            Commit(NextFlight("j", Jeb));

            Assert.False(UnfinishedFlightClassifier.TryQualify(a.Recordings["a_stage"], rp.ChildSlots[1], rp, out reason));
            Assert.Equal(SlotInteractionSeal.CrewReasonCode, reason);
            Assert.False(EffectiveState.IsUnfinishedFlight(a.Recordings["a_stage"]));
            Assert.False(RewindInvoker.CanInvoke(rp, rp.ChildSlots[1], out reason));
            Assert.Equal(SlotInteractionSeal.CrewPlayerReason(Jeb), reason);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("CanInvoke: refused rp=rp_a slot=1 tree=tree_j route=<none> kind=crew bp=<none> claimUT=2000.0 claimant=j")
                && l.Contains("reason=" + SlotInteractionSeal.CrewReasonCode));
            Assert.Contains(logLines, l => l.Contains("[UnfinishedFlights]")
                && l.Contains("Interaction seal: rp=rp_a slot=1 sealed by crew='Jebediah Kerman' tree=tree_j ut=2000.0 claimant=j slotRec=a_stage"));
            Assert.True(RewindInvoker.CanInvoke(rp, rp.ChildSlots[0], out reason), reason);
        }

        // catches: the crew claim written into the tip's MergeState, or counted as a doubtful vessel match.
        [Fact]
        public void Persist_ACrewClaim_IsComputedOnly()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            Commit(a);
            Commit(NextFlight("j", Jeb));
            RewindPoint rp = InstallScenario(RpA());
            WireReaper();
            var r = SupersedeCommit.PersistInteractionSeals(ParsekScenario.Instance, "test");
            Assert.Equal(0, r.Sealed);
            Assert.Equal(0, r.NotWrittenPidOnly);
            Assert.Equal(MergeState.CommittedProvisional, Tip(a, "a_stage").MergeState);
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[1], null, null, out claim));
            Assert.Equal(Jeb, claim.CrewName);
        }

        // A later use of the vessel is named before a later flight of its crew: it is the older rule,
        // and the one that gets written.
        [Fact]
        public void Live_AVesselClaimIsNamedFirst()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            Commit(a);
            Commit(MissionBDocks());
            Commit(NextFlight("b", Bob));
            RewindPoint rp = InstallScenario(RpA());
            SlotInteractionSeal.SealingClaim claim;
            Assert.True(SlotInteractionSeal.IsSlotSealed(rp, rp.ChildSlots[0], null, null, out claim));
            Assert.Null(claim.CrewName);
            Assert.Equal(SlotInteractionSeal.ReasonCode, claim.ReasonCode);
        }

        // catches: a merge of a Re-Fly whose slot a crew flight closed going through.
        [Fact]
        public void Merge_ASlotClosedByItsCrew_IsRefused_TheAttemptItselfIsNot()
        {
            RecordingTree a;
            RecordingTree pending = InstallStationSession(out a);
            Aboard(Tip(a, "a_station"), Bob);
            Aboard(Tip(a, "a_refly"), Bob);
            List<GameAction> rows;
            ReFlyMergeDominanceVerdict v = ReFlyMergeDominance.EvaluateForMerge(pending, "dialog-open", out rows);
            Assert.NotEqual(ReFlyMergeDominance.InteractionSealPool, v.Pool);

            Commit(NextFlight("b", Bob));
            EffectiveState.ResetCachesForTesting();
            v = ReFlyMergeDominance.EvaluateForMerge(pending, "dialog-open", out rows);
            Assert.Equal(ReFlyMergeDominance.InteractionSealPool, v.Pool);
            Assert.Equal(SlotInteractionSeal.CrewReasonCode, v.SealReasonCode);
            Assert.Equal(SlotInteractionSeal.CrewPlayerReason(Bob) + ".", ReFlyMergeDominance.DescribeRefusal(v));
        }

        // ---------------------------------------------------------------- before he is seated

        // catches: no note for a kerbal whose flight closes the crash, a note for a kerbal of a flight
        // that is closed or cannot be flown again, and one before the clock reaches the separation.
        [Fact]
        public void ClosingCrew_IsTheCrewOfEveryFlightThatCanStillBeFlownAgain()
        {
            RecordingTree a = MissionAWithCrew(Jeb);
            Commit(a);
            RewindPoint rp = InstallScenario(RpA());

            ReFlyClosingCrew.Refresh(1500, "test");
            ReFlyClosingCrew.Closing closing;
            Assert.True(ReFlyClosingCrew.TryGet(Jeb, out closing));
            Assert.Equal("a_stage", closing.VesselName);
            Assert.Equal(RpUT, closing.SeparationUT);
            Assert.Equal(1, closing.Flights);
            // The other half is safe in orbit and can be flown again too: its Bob is aboard it.
            Assert.True(ReFlyClosingCrew.Closes(Bob));
            Assert.False(ReFlyClosingCrew.Closes(Val));
            Assert.Contains(logLines, l => l.Contains(
                "Re-Fly crew note: slots=2 open=2 kerbals whose next flight closes a Re-Fly=[Bob Kerman, Jebediah Kerman]"));

            ReFlyClosingCrew.Refresh(RpUT - 1, "test");
            Assert.False(ReFlyClosingCrew.Closes(Jeb));

            rp.Corrupted = true;
            ReFlyClosingCrew.Refresh(1500, "test");
            Assert.False(ReFlyClosingCrew.Closes(Jeb));
            rp.Corrupted = false;

            Commit(NextFlight("j", Jeb));
            ReFlyClosingCrew.Refresh(2500, "test");
            Assert.False(ReFlyClosingCrew.Closes(Jeb));
            Assert.True(ReFlyClosingCrew.Closes(Bob));

            // Another save: nothing carried over.
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { RewindPoints = new List<RewindPoint>() });
            Assert.False(ReFlyClosingCrew.Closes(Bob));
        }
    }

    /// <summary>What the crew dialog says and whom Parsek picks (rule 10 of rewind design 1.8).</summary>
    public class ReFlyCrewNoteTests
    {
        private static string Date(double ut) => "Y1, D0" + ut.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);

        [Fact]
        public void Note_NamesTheShipTheSeparationAndWhatCloses()
        {
            var one = new ReFlyClosingCrew.Closing { VesselName = "Kerbal X", SeparationUT = 7, Flights = 1 };
            Assert.Equal("Jebediah Kerman was aboard Kerbal X, which can still be flown again from its separation on Y1, D07. "
                + "Once a new flight with Jebediah Kerman is saved, that Re-Fly is closed.",
                ReservationExplanation.ReFlyCrewNote("Jebediah Kerman", one, Date));
            one.Flights = 3;
            Assert.Equal("Jebediah Kerman was aboard Kerbal X, which can still be flown again from its separation on Y1, D07 "
                + "(and 2 more flights). Once a new flight with Jebediah Kerman is saved, those Re-Flies are closed.",
                ReservationExplanation.ReFlyCrewNote("Jebediah Kerman", one, Date));
            Assert.Equal("Pilot, closes a Re-Fly", ReservationExplanation.ReFlyCrewTraitLine("Pilot"));
        }

        // catches: the note marking or blocking the row (text only, owner ruling 2026-12-06), or
        // standing beside a refusal.
        [Fact]
        public void Note_LeavesTheRowLive_AndGivesWayToARefusal()
        {
            var closing = new ReFlyClosingCrew.Closing { VesselName = "Kerbal X", SeparationUT = 7, Flights = 1 };
            StockUiDecoration d = StockUiCrewDialogDecoration.Decide(
                "Jeb", false, KerbalReservationKind.NotManaged, null, null, Date, double.NaN, closing);
            Assert.NotNull(d.Note);
            Assert.False(d.Marked);
            Assert.False(d.Blocked);
            Assert.Null(d.Why);
            Assert.Equal(StockUiDecorationKind.None, d.Kind);
            Assert.Null(StockUiCrewDialogDecoration.TraitLineStatus(d));

            d = StockUiCrewDialogDecoration.Decide(
                "Jeb", true, KerbalReservationKind.ReservedRetired, null, null, Date, double.NaN, closing);
            Assert.True(d.Blocked);
            Assert.Null(d.Note);
        }

        [Theory]
        [InlineData("Jeb,Ann", "", "Jeb", 1)]
        [InlineData("Jeb,Ann", "Ann", "Jeb", 0)] // nobody else may fly: he does
        [InlineData("Jeb,Ann", "Jeb,Ann", "", -1)]
        [InlineData("Ann,Jeb", "", "", 0)]
        public void Fill_TakesHimLast(string rows, string refused, string closes, int expected)
        {
            Assert.Equal(expected, StockUiCrewDialogDecoration.PickFillRow(rows.Split(','),
                n => refused.Split(',').Contains(n), n => closes.Split(',').Contains(n)));
        }
    }
}
