using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Missions half of the Profile (design-mission-profile.md sections 5, 9, 11.1): the
    /// line builder on synthetic trees (docks either way, stagings batched, debris dropped,
    /// short EVAs), the empty state, the log lines, and row independence on a real flight.
    /// </summary>
    [Collection("Sequential")]
    public class MissionProfileBuilderTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public MissionProfileBuilderTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
        }

        // ------------------------------------------------------------------ synthetic trees

        private static Recording Leg(ProfilePiece piece, double start, double end, uint pid,
            TerminalState? terminal = null, string chain = null, int chainIndex = -1)
        {
            Recording r = piece.Build();
            r.ExplicitStartUT = start;
            r.ExplicitEndUT = end;
            r.VesselPersistentId = pid;
            r.TerminalStateValue = terminal;
            r.ChainId = chain;
            r.ChainIndex = chainIndex;
            r.Controllers = new List<ControllerInfo> { new ControllerInfo { type = "ProbeCore" } };
            return r;
        }

        private static BranchPoint BP(string id, BranchPointType type, double ut, string[] parents, string[] children,
            string cause = null)
            => new BranchPoint
            {
                Id = id, Type = type, UT = ut, SplitCause = cause,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string>(children),
            };

        private static RecordingTree Tree(string root, IEnumerable<Recording> recs, IEnumerable<BranchPoint> bps)
        {
            var tree = new RecordingTree { Id = "t-" + root, RootRecordingId = root, TreeName = "Synthetic" };
            foreach (Recording r in recs) tree.Recordings[r.RecordingId] = r;
            foreach (BranchPoint b in bps) tree.BranchPoints.Add(b);
            foreach (BranchPoint b in bps)
            {
                foreach (string c in b.ChildRecordingIds) tree.Recordings[c].ParentBranchPointId = b.Id;
                // A parent's ChildBranchPointId is the branch point its leg ENDS at.
                foreach (string p in b.ParentRecordingIds)
                    if (Math.Abs(tree.Recordings[p].EndUT - b.UT) < 1e-6) tree.Recordings[p].ChildBranchPointId = b.Id;
            }
            return tree;
        }

        private static MissionProfile Build(RecordingTree tree, ICollection<string> partners = null,
            Func<BranchPoint, string, string> partnerResolver = null,
            IReadOnlyList<RecordingTree> committed = null, Func<string, string> treeMissionName = null,
            Mission mission = null)
            => MissionProfileBuilder.BuildProfile(new MissionProfileRequest
            {
                Mission = mission ?? new Mission("m", tree.Id, "Synthetic"),
                Tree = tree,
                PartnerLegIds = partners,
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                MergePartnerResolver = partnerResolver,
                DateFormatter = ut => "D" + ut.ToString("F0", CultureInfo.InvariantCulture),
                CommittedTrees = committed,
                TreeMissionName = treeMissionName,
            });

        private static ProfilePiece Orbiting(string id, double t0, double t1)
            => new ProfilePiece(id).Cp(t0, t1, "Kerbin", 680000, 0.005);

        // catches: "no delta-v" beside a delta-v figure in the same hover (S11-G4).
        [Fact]
        public void InferredOrbit_ExplainsAMissingDeltaVOnlyWhenNoneIsShown()
        {
            Assert.Equal(" Orbit after inferred from the altitude holding at 140 km.",
                MissionProfileBuilder.InferredOrbitSentence(140000.0, deltaVShown: true));
            Assert.Equal(" Orbit after inferred from the altitude holding at 140 km; no orbit sample, so no delta-v.",
                MissionProfileBuilder.InferredOrbitSentence(140000.0, deltaVShown: false));
        }

        // catches: the dock read from the wrong side: this mission's ship was the side KSP
        // kept (its leg does not end Docked), so the partner came aboard.
        [Fact]
        public void Dock_PartnerAbsorbed_ReadsDockedPartnerAboard()
        {
            var recs = new[]
            {
                Leg(Orbiting("ship", 0, 100), 0, 100, 1),
                Leg(Orbiting("station", 0, 100), 0, 100, 2),
                Leg(Orbiting("combined", 100, 300), 100, 300, 1, TerminalState.Orbiting),
            };
            recs[0].VesselName = "Ship";
            recs[1].VesselName = "Station";
            recs[2].VesselName = "Ship";
            RecordingTree tree = Tree("ship", recs, new[]
            {
                BP("dock", BranchPointType.Dock, 100, new[] { "ship", "station" }, new[] { "combined" }),
            });
            MissionProfile p = Build(tree, new HashSet<string> { "station" });
            MissionProfileLine ship = MissionProfileLineBuilder.All(p.Lines).First(l => l.LineId == "ship");
            ProfileAnchorInput dock = ship.Anchors.Single(a => a.Kind == ProfileEventKind.Docking);
            Assert.False(dock.OwnShipAbsorbed);
            Assert.Equal("Station", dock.RefName);
            Assert.Contains(p.Rows, r => r.Element == "Docked: Station aboard");
        }

        // catches (4.5): the rendezvous walk handed no partner line: the co-parent of a
        // two-parent dock is the partner, its own legs before the dock its line.
        [Fact]
        public void Dock_TwoParents_PartnerLineIsTheCoParent()
        {
            var recs = new[]
            {
                Leg(Orbiting("ship", 0, 100), 0, 100, 1),
                Leg(Orbiting("station", 0, 100), 0, 100, 2),
                Leg(Orbiting("combined", 100, 300), 100, 300, 1, TerminalState.Orbiting),
            };
            RecordingTree tree = Tree("ship", recs, new[]
            {
                BP("dock", BranchPointType.Dock, 100, new[] { "ship", "station" }, new[] { "combined" }),
            });
            MissionProfile p = Build(tree, new HashSet<string> { "station" });
            ProfileAnchorInput dock = MissionProfileLineBuilder.All(p.Lines).First(l => l.LineId == "ship")
                .Anchors.Single(a => a.Kind == ProfileEventKind.Docking);
            Assert.Equal(new[] { "station" }, dock.PartnerPieces.Select(r => r.RecordingId).ToArray());
        }

        // catches (4.5): a partner recorded by another mission (a single-parent dock claiming
        // its pid) left without a line: its legs in the other committed tree that start before
        // the dock are read, the ones after it are not.
        [Fact]
        public void Dock_ClaimedPartnerInAnotherTree_PartnerLineFromThatTree()
        {
            List<RecordingTree> trees = OtherMissionDockPair(1000);
            // Another tree's recording counts as the partner only by its launch guid (a pid
            // alone repeats on every launch of the craft): the depot and the claim carry it.
            trees[0].Recordings["depot"].RecordedVesselGuid = PartnerGuid;
            trees[1].BranchPoints.Single(b => b.Id == "dock").TargetVesselGuid = PartnerGuid;
            MissionProfile p = Build(trees[1], committed: trees);
            ProfileAnchorInput dock = MissionProfileLineBuilder.All(p.Lines).First(l => l.LineId == "freighter")
                .Anchors.Single(a => a.Kind == ProfileEventKind.Docking);
            Assert.Equal(new[] { "depot" }, dock.PartnerPieces.Select(r => r.RecordingId).ToArray());
            Assert.Null(MissionProfileLineBuilder.All(Build(trees[1]).Lines).First(l => l.LineId == "freighter")
                .Anchors.Single(a => a.Kind == ProfileEventKind.Docking).PartnerPieces);
        }

        // catches (step 1 review): a named maneuver's group row marked as a data gap because
        // its first firing's own orbit after is the hand-flown coast inside the maneuver.
        [Fact]
        public void ManeuverGroupRow_InnerFiringAddsNoDataGap()
        {
            ProfilePiece piece = new ProfilePiece("ship").Cp(0, 1000, "Kerbin", 680000, 0.005)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, "Kerbin", 90000, 90000).Engine(999, 1009)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1060, "Kerbin", 90000, 95000)
                .Sec(SegmentEnvironment.ExoPropulsive, 1060, 1070, "Kerbin", 95000, 95000).Engine(1059, 1069)
                .Cp(1070, 2000, "Kerbin", 700000, 0.01)
                .Dv(0, DeltaVTrigger.Start, 3000)
                .Dv(999, DeltaVTrigger.BurnStart, 3000).Dv(1009, DeltaVTrigger.BurnEnd, 2980)
                .Dv(1059, DeltaVTrigger.BurnStart, 2980).Dv(1069, DeltaVTrigger.BurnEnd, 2960)
                .Ends(TerminalState.Orbiting, "Kerbin", 700000, 0.01, 2000);
            RecordingTree tree = Tree("ship", new[] { Leg(piece, 0, 2000, 1, TerminalState.Orbiting) }, new BranchPoint[0]);
            MissionProfile p = Build(tree);
            MissionProfileRow group = p.Rows.Single(r => r.Element == "Orbit changes (2)");
            Assert.True(group.HasSpent, group.Spent);
            Assert.False(group.HasDataGap);
        }

        // catches (4.8.3, last paragraph): a probe released on the parent's Mun transfer whose
        // recording ends in mid-coast read alone as a Kerbin orbit; the builder hands it the
        // parent's leg at the separation.
        [Fact]
        public void ChildReleasedOnTheLeg_EndsMidCoast_OpensInTheParentsTransfer()
        {
            ProfilePiece ship = new ProfilePiece("ship").Cp(0, 1000, "Kerbin", 680000, 0.005)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1025, "Kerbin", 80000, 80000).Engine(999, 1024)
                .Cp(1025, 5000, "Kerbin", 6400000, 0.894).Cp(5000, 9000, "Mun", -500000, 1.7)
                .Ends(TerminalState.Orbiting, "Mun", -500000, 1.7, 9000);
            Recording root = Leg(ship, 0, 9000, 1, TerminalState.Orbiting);
            root.VesselName = "Ship";
            ProfilePiece released = new ProfilePiece("probe", "Probe").Cp(3000, 4000, "Kerbin", 6400000, 0.894)
                .Ends(TerminalState.Orbiting, "Kerbin", 6400000, 0.894, 4000);
            Recording probe = Leg(released, 3000, 4000, 7, TerminalState.Orbiting);
            probe.VesselName = "Probe";
            probe.ParentAnchorRecordingId = "ship";
            RecordingTree tree = Tree("ship", new[] { root, probe }, new[]
            {
                BP("sep", BranchPointType.JointBreak, 3000, new[] { "ship" }, new[] { "probe" }, "DECOUPLE"),
            });
            MissionProfile p = Build(tree);
            MissionProfileLine line = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "probe");
            Assert.Equal("Transfer", string.Join(",", line.Plan.Phases.Select(ph => ph.Kind.ToString())));
            Assert.Equal("Mun", line.Plan.Phases[0].TargetBody);
            Assert.Contains(p.Rows, r => r.LineId == "probe" && r.Element == "Transfer to Mun");
        }

        // catches (4.9 conclusion 5): a span or an ending read from the finalizer's prediction
        // shown as if flown: the hover says which part is predicted.
        [Fact]
        public void PredictedTail_PhaseAndEndHoversSaySo()
        {
            ProfilePiece piece = new ProfilePiece("drop").Cp(0, 1000, "Kerbin", 680000, 0.005)
                .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1010, "Kerbin", 80000, 80000).Engine(999, 1009)
                .Sec(SegmentEnvironment.ExoBallistic, 1010, 1050, "Kerbin", 84000, 84500);
            Recording rec = Leg(piece, 0, 1780, 1, TerminalState.Destroyed);
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1050, endUT = 1780, epoch = 1050, meanAnomalyAtEpoch = Math.PI, bodyName = "Kerbin",
                semiMajorAxis = 640000, eccentricity = 0.07, isPredicted = true,
            });
            MissionProfile p = Build(Tree("drop", new[] { rec }, new BranchPoint[0]));
            MissionProfileRow reentry = p.Rows.Single(r => r.PhaseKind == ProfilePhaseKind.Reentry);
            Assert.EndsWith(MissionProfileBuilder.PredictedSentence, reentry.Hover);
            MissionProfileRow deorbit = p.Rows.Single(r => r.PhaseKind == ProfilePhaseKind.Deorbit);
            Assert.Contains("is predicted: the recording stopped", deorbit.Hover);
            MissionProfileRow orbit = p.Rows.Single(r => r.PhaseKind == ProfilePhaseKind.Orbit);
            Assert.DoesNotContain("predicted", orbit.Hover);
            MissionProfileRow end = p.Rows.Single(r => r.EventKind == ProfileEventKind.End);
            Assert.EndsWith(MissionProfileBuilder.PredictedSentence, end.Hover);
            MissionProfileRow burn = p.Rows.Single(r => r.EventKind == ProfileEventKind.Burn);
            Assert.DoesNotContain("predicted", burn.Hover);
        }

        // Two missions: a depot (this mission, pid 42, recorded 0..depotEnd) and a freighter of
        // another mission that docks onto it at 500 and undocks at 600. The dock and the undock
        // live in the freighter's tree only.
        private static List<RecordingTree> OtherMissionDockPair(double depotEnd)
        {
            Recording depot = Leg(Orbiting("depot", 0, depotEnd), 0, depotEnd, 42, TerminalState.Orbiting);
            depot.VesselName = "Depot";
            depot.Controllers.Add(new ControllerInfo { type = "CrewedPod" });
            RecordingTree mine = Tree("depot", new[] { depot }, new BranchPoint[0]);
            var recs = new[]
            {
                Leg(Orbiting("freighter", 400, 500), 400, 500, 7, TerminalState.Docked),
                Leg(Orbiting("stack", 500, 600), 500, 600, 7),
                Leg(Orbiting("freighterBack", 600, 700), 600, 700, 7, TerminalState.Orbiting),
                Leg(Orbiting("depotBack", 600, 700), 600, 700, 42, TerminalState.Orbiting),
            };
            recs[0].VesselName = recs[1].VesselName = recs[2].VesselName = "Freighter";
            recs[3].VesselName = "Depot";
            BranchPoint dock = BP("dock", BranchPointType.Dock, 500, new[] { "freighter" }, new[] { "stack" });
            dock.TargetVesselPersistentId = 42;
            RecordingTree other = Tree("freighter", recs, new[]
            {
                dock,
                BP("undock", BranchPointType.Undock, 600, new[] { "stack" }, new[] { "freighterBack", "depotBack" }),
            });
            return new List<RecordingTree> { mine, other };
        }

        private static string MissionOf(string treeId) => treeId == "t-freighter" ? "Cargo Run" : null;

        // ------------------------------------------------------------------ partner pieces

        private const string PartnerGuid = "0b1e2f3a4b5c6d7e8f9a0b1c2d3e4f50";
        private const string OtherLaunchGuid = "9f8e7d6c5b4a39281706f5e4d3c2b1a0";

        // This mission: the ship (pid 1) and the partner (pid 42, launched in this tree) dock at
        // 500 (a two-parent dock). Another committed tree holds recordings of pid 42 that start
        // before the dock, with the given guids; "o-sup" is superseded by "o-fork".
        private static List<Recording> PartnerPiecesOf(string partnerGuid, out RecordingTree mine,
            params (string id, string guid)[] otherRecs)
        {
            Recording ship = Leg(Orbiting("ship", 0, 500), 0, 500, 1, TerminalState.Docked);
            Recording partner = Leg(Orbiting("partner", 100, 500), 100, 500, 42, TerminalState.Docked);
            partner.RecordedVesselGuid = partnerGuid;
            Recording ownEarlier = Leg(Orbiting("partnerEarly", 50, 100), 50, 100, 42);
            ownEarlier.RecordedVesselGuid = null;
            Recording stack = Leg(Orbiting("stack", 500, 600), 500, 600, 1, TerminalState.Orbiting);
            mine = Tree("ship", new[] { ship, partner, ownEarlier, stack },
                new[] { BP("dock", BranchPointType.Dock, 500, new[] { "ship", "partner" }, new[] { "stack" }) });
            var others = new List<Recording>();
            foreach (var (id, guid) in otherRecs)
            {
                Recording r = Leg(Orbiting(id, 10, 90), 10, 90, 42, TerminalState.Orbiting);
                r.RecordedVesselGuid = guid;
                others.Add(r);
            }
            Recording fork = Leg(Orbiting("o-fork", 10, 90), 10, 90, 777, TerminalState.Orbiting);
            others.Add(fork);
            RecordingTree other = Tree(others[0].RecordingId, others, new BranchPoint[0]);
            var req = new MissionProfileRequest
            {
                Tree = mine,
                CommittedTrees = new List<RecordingTree> { mine, other },
                SupersedeRelations = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation { RelationId = "rel", OldRecordingId = "o-sup", NewRecordingId = "o-fork", UT = 50 },
                },
            };
            List<Recording> pieces = MissionProfileLineBuilder.PartnerPieces(
                req, mine.BranchPoints[0], "ship", new HashSet<string> { "ship", "stack" });
            return pieces ?? new List<Recording>();
        }

        private static string Ids(List<Recording> pieces) => string.Join(",", pieces.Select(r => r.RecordingId).OrderBy(x => x, StringComparer.Ordinal));

        // catches (todo PROFILE-STEP2-REVIEW-LEFTOVERS item 4, supersede half): the partner's
        // line before a dock read every committed tree with no supersede filter, so a recording
        // a Re-Fly replaced still fed the rendezvous partner orbit.
        [Fact]
        public void PartnerPieces_SupersededRecordingInAnotherTree_Excluded()
        {
            List<Recording> pieces = PartnerPiecesOf(PartnerGuid, out _, ("o-same", PartnerGuid), ("o-sup", PartnerGuid));
            Assert.Equal("o-same,partner,partnerEarly", Ids(pieces));
        }

        // catches (item 4, identity half): another tree's recording with the partner's pid and
        // an unknown guid counted as the partner (pid-only), although a pid is baked into the
        // craft file and repeats on every launch of it. In another tree only a guid that names
        // the partner's identity counts; in the partner's own tree an unknown guid still does.
        [Fact]
        public void PartnerPieces_OtherTree_NeedsThePartnersGuid()
        {
            List<Recording> pieces = PartnerPiecesOf(PartnerGuid, out _,
                ("o-same", PartnerGuid), ("o-unknown", null), ("o-other", OtherLaunchGuid));
            Assert.Equal("o-same,partner,partnerEarly", Ids(pieces));
        }

        // catches (item 4, unknown partner): a partner whose own guid is unknown matched every
        // committed tree's recording of its pid. With no guid to prove identity, another tree's
        // recordings are left out and the partner's own tree is read alone.
        [Fact]
        public void PartnerPieces_PartnerGuidUnknown_ReadsItsOwnTreeOnly()
        {
            List<Recording> pieces = PartnerPiecesOf(null, out _,
                ("o-same", PartnerGuid), ("o-unknown", null), ("o-other", OtherLaunchGuid));
            Assert.Equal("partner,partnerEarly", Ids(pieces));
        }

        // catches: a dock another mission recorded onto this mission's vessel placed outside the
        // phase covering it, out of UT order with the line's own events, expanded, or missing
        // its undock (design 3.2); and the header hover losing the final composition (2.4).
        [Fact]
        public void OtherMissionDock_InsideTheLine_SitsInTheCoveringPhase()
        {
            List<RecordingTree> trees = OtherMissionDockPair(1000);
            MissionProfile p = Build(trees[0], committed: trees, treeMissionName: MissionOf);
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));
            List<MissionProfileRow> others = p.Rows.Where(r => r.IsOtherMission).ToList();
            Assert.True(others.Count == 2, rows);
            Assert.Equal("Docked: Freighter (mission 'Cargo Run')", others[0].Element);
            Assert.Equal("Undocked: Freighter (mission 'Cargo Run')", others[1].Element);
            Assert.Equal(500, others[0].UT);
            Assert.Equal(600, others[1].UT);
            MissionProfileRow phase = p.Rows.Single(r => r.Kind == MissionProfileRowKind.Phase);
            MissionProfileRow end = p.Rows.Single(r => r.EventKind == ProfileEventKind.End);
            foreach (MissionProfileRow r in others)
            {
                Assert.False(r.IsAfterLineEnd);
                Assert.False(r.HasCaret);
                Assert.Equal(phase.Key, r.ParentKey);
                Assert.Equal(phase.Depth + 1, r.Depth);
                Assert.True(p.Rows.IndexOf(r) < p.Rows.IndexOf(end), rows);
                Assert.Equal("", r.Result);
            }
            Assert.Equal("Docked: Freighter (mission 'Cargo Run'): docked by another mission, which recorded "
                + "it; named here, not expanded.", others[0].Hover);
            Assert.Single(p.Rows, r => r.Kind == MissionProfileRowKind.Line);
            Assert.Equal(2, p.OtherMissionEvents);
            Assert.Contains(logLines, l => l.Contains("[Profile]")
                && l.Contains("Profile docked by another mission:") && l.Contains("links=1 docks=1 undocks=1")
                && l.Contains("afterLineEnd=0 unmatched=0 excluded=0"));
            MissionProfileRow header = p.Rows.Single(r => r.Kind == MissionProfileRowKind.Line);
            Assert.EndsWith(". Aboard: pod x1, probe x1.", header.Hover, StringComparison.Ordinal);

            // Without the committed trees there is nothing to name.
            Assert.DoesNotContain(Build(trees[0]).Rows, r => r.IsOtherMission);
        }

        // catches: a dock made after this mission's recording stopped drawn inside the last
        // phase as if recorded, or before the End row, instead of after it with the
        // not-recorded-here hover; and the other tree's name standing in for a missing mission.
        [Fact]
        public void OtherMissionDock_AfterTheLineEnd_FollowsTheEndRow()
        {
            List<RecordingTree> trees = OtherMissionDockPair(300);
            trees[1].TreeName = "Freighter tree";
            MissionProfile p = Build(trees[0], committed: trees);
            List<MissionProfileRow> others = p.Rows.Where(r => r.IsOtherMission).ToList();
            Assert.Equal(2, others.Count);
            int end = p.Rows.FindIndex(r => r.EventKind == ProfileEventKind.End);
            Assert.Equal(end + 1, p.Rows.IndexOf(others[0]));
            Assert.Equal(end + 2, p.Rows.IndexOf(others[1]));
            Assert.All(others, r => Assert.True(r.IsAfterLineEnd));
            Assert.All(others, r => Assert.Equal(p.Rows[end].ParentKey, r.ParentKey));
            Assert.All(others, r => Assert.Equal("not recorded here", r.Result));
            Assert.Equal("Docked: Freighter (mission 'Freighter tree')", others[0].Element);
            Assert.Equal("Undocked: Freighter (mission 'Freighter tree'): undocked by another mission after "
                + "this recording ended; not recorded here.", others[1].Hover);
            Assert.Contains(logLines, l => l.Contains("Profile docked by another mission:") && l.Contains("afterLineEnd=2"));
        }

        // catches: a dock inside an interval the mission excludes still drawn (the include set
        // removes every event inside an excluded interval).
        [Fact]
        public void OtherMissionDock_InsideAnExcludedInterval_IsDropped()
        {
            List<RecordingTree> trees = OtherMissionDockPair(1000);
            var mission = new Mission("m", trees[0].Id, "Synthetic");
            mission.ExcludedIntervalKeys.Add("depot");
            MissionProfile p = Build(trees[0], committed: trees, treeMissionName: MissionOf, mission: mission);
            Assert.DoesNotContain(p.Rows, r => r.IsOtherMission);
            Assert.Contains(logLines, l => l.Contains("Profile docked by another mission:") && l.Contains("excluded=2"));
        }

        // catches: the own-ship-absorbed reading lost: the ship's leg ends Docked into a
        // partner leg, so the line reads "Docked to <partner>".
        [Fact]
        public void Dock_OwnShipAbsorbed_ReadsDockedToPartner()
        {
            var recs = new[]
            {
                Leg(Orbiting("ship", 0, 100), 0, 100, 1, TerminalState.Docked),
                Leg(Orbiting("combined", 100, 300), 100, 300, 2, TerminalState.Orbiting),
            };
            recs[0].VesselName = "Ship";
            recs[1].VesselName = "Station";
            RecordingTree tree = Tree("ship", recs, new[]
            {
                BP("dock", BranchPointType.Dock, 100, new[] { "ship" }, new[] { "combined" }),
            });
            MissionProfile p = Build(tree, new HashSet<string> { "combined" }, (bp, viewer) => "Station (mission 'Depot')");
            ProfileAnchorInput dock = MissionProfileLineBuilder.All(p.Lines).SelectMany(l => l.Anchors)
                .Single(a => a.Kind == ProfileEventKind.Docking);
            Assert.True(dock.OwnShipAbsorbed);
            Assert.Contains(p.Rows, r => r.Element == "Docked to Station (mission 'Depot')");
        }

        // catches: debris drawn as a line, stagings at one moment not batched like the Log,
        // or a controlled child not opening its own line under the separation event.
        [Fact]
        public void Separations_DebrisBatchedAsStagings_ControlledChildNested()
        {
            Recording root = Leg(Orbiting("root", 0, 1000), 0, 1000, 1, TerminalState.Orbiting);
            root.VesselName = "Ship";
            Recording d1 = Leg(Orbiting("d1", 100, 200), 100, 200, 5, TerminalState.Destroyed);
            Recording d2 = Leg(Orbiting("d2", 100.05, 200), 100.05, 200, 6, TerminalState.Orbiting);
            d1.IsDebris = d2.IsDebris = true;
            Recording probe = Leg(Orbiting("probe", 500, 1000), 500, 1000, 7, TerminalState.Orbiting);
            probe.VesselName = "Probe";
            // A decoupled controlled child is anchored to its parent (an offshoot, not the
            // vessel continuing).
            probe.ParentAnchorRecordingId = "root";
            RecordingTree tree = Tree("root", new[] { root, d1, d2, probe }, new[]
            {
                BP("s1", BranchPointType.JointBreak, 100, new[] { "root" }, new[] { "d1" }, "DECOUPLE"),
                BP("s2", BranchPointType.JointBreak, 100.05, new[] { "root" }, new[] { "d2" }, "DECOUPLE"),
                BP("sep", BranchPointType.JointBreak, 500, new[] { "root" }, new[] { "probe" }, "DECOUPLE"),
            });
            MissionProfile p = Build(tree);
            var lines = MissionProfileLineBuilder.All(p.Lines).ToList();
            Assert.DoesNotContain(lines, l => l.LineId == "d1" || l.LineId == "d2");
            MissionProfileLine rootLine = lines.First(l => l.LineId == "root");
            Assert.True(rootLine.Anchors.Count(a => a.Kind == ProfileEventKind.StageSeparation) == 1,
                string.Join(",", lines.Select(l => l.LineId + ":" + string.Join("/", l.Pieces.Select(x => x.RecordingId))
                    + "[" + string.Join("/", l.Anchors.Select(a => a.Kind + "@" + a.UT)) + "]")));
            ProfileAnchorInput stage = rootLine.Anchors.Single(a => a.Kind == ProfileEventKind.StageSeparation);
            Assert.Equal(2, stage.Count);
            Assert.Equal("destroyed, in orbit", stage.RefName);
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));
            Assert.True(p.Rows.Count(r => r.Element == "Separated: Probe") == 1, rows);
            MissionProfileRow sepRow = p.Rows.Single(r => r.Element == "Separated: Probe");
            MissionProfileRow probeHeader = p.Rows.Single(r => r.Kind == MissionProfileRowKind.Line && r.LineId == "probe");
            Assert.Equal(sepRow.Depth + 1, probeHeader.Depth);
            Assert.Equal(sepRow.Key, probeHeader.ParentKey);
            Assert.Contains(p.Rows, r => r.Element == "Stage separation (2 pieces)"
                && r.Hover == "Stage separation (2 pieces): destroyed, in orbit.");
        }

        // catches: a chain with a hole (index 0 then 2) splitting the vessel into two lines.
        [Fact]
        public void ChainHole_IsOneLine()
        {
            Recording a = Leg(Orbiting("c0", 0, 1000), 0, 1000, 1, null, "chain", 0);
            Recording c = Leg(Orbiting("c2", 1000, 2000), 1000, 2000, 1, TerminalState.Orbiting, "chain", 2);
            a.VesselName = c.VesselName = "Ship";
            RecordingTree tree = Tree("c0", new[] { a, c }, new BranchPoint[0]);
            MissionProfile p = Build(tree);
            MissionProfileLine line = MissionProfileLineBuilder.All(p.Lines).Single(l => l.IsDrawn);
            Assert.Equal(new[] { "c0", "c2" }, line.Pieces.Select(r => r.RecordingId).ToArray());
            Assert.Equal("Orbit", string.Join(",", line.Plan.Phases.Select(ph => ph.Kind.ToString())));
        }

        // catches: a short EVA (out and back aboard within two minutes) drawn as a child line
        // instead of one event row, or a long EVA collapsed.
        [Fact]
        public void ShortEva_CollapsesToOneEventRow_LongEvaKeepsItsLine()
        {
            RecordingTree Shape(double evaSeconds)
            {
                Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
                Recording shipDuring = Leg(Orbiting("during", 100, 100 + evaSeconds), 100, 100 + evaSeconds, 1, TerminalState.Boarded);
                Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                    .Sec(SegmentEnvironment.ExoBallistic, 100, 100 + evaSeconds), 100, 100 + evaSeconds, 9, TerminalState.Boarded);
                kerbal.EvaCrewName = "Jebediah Kerman";
                Recording after = Leg(Orbiting("after", 100 + evaSeconds, 500), 100 + evaSeconds, 500, 1, TerminalState.Orbiting);
                foreach (Recording r in new[] { ship, shipDuring, after }) r.VesselName = "Ship";
                kerbal.VesselName = "Jebediah Kerman";
                RecordingTree t = Tree("ship", new[] { ship, shipDuring, kerbal, after }, new[]
                {
                    BP("eva", BranchPointType.EVA, 100, new[] { "ship" }, new[] { "during", "jeb" }),
                    BP("board", BranchPointType.Board, 100 + evaSeconds, new[] { "jeb", "during" }, new[] { "after" }),
                });
                return t;
            }
            MissionProfile shortEva = Build(Shape(3));
            Assert.Contains(shortEva.Rows, r => r.Element == "EVA: Jebediah Kerman (3s), boarded");
            Assert.DoesNotContain(shortEva.Rows, r => r.Kind == MissionProfileRowKind.Line && r.Element.StartsWith("EVA:", StringComparison.Ordinal));
            Assert.True(MissionProfileLineBuilder.All(shortEva.Lines).Single(l => l.IsPerson).CollapsedToEvent);

            // Rule R4: a long EVA is ONE row, the kerbal's header in the EVA event's place.
            MissionProfile longEva = Build(Shape(400));
            MissionProfileRow evaRow = Assert.Single(longEva.Rows, r => r.Element == "EVA: Jebediah Kerman");
            Assert.Equal(MissionProfileRowKind.Line, evaRow.Kind);
        }

        // catches: a ground part an EVA kerbal placed read as the kerbal's continuation (it is
        // child[0] of its GroundPartPlaced branch point), so the kerbal's line took the part's
        // Landed end seconds after placement and a Mission Rewatch watching the kerbal ended
        // there (Steam play test 2026-12-10, todo REWATCH-ENDS-AT-PLACED-GROUND-PART).
        [Fact]
        public void PlacedGroundPart_IsNotTheKerbalsContinuation_TheLineEndsAtTheBoard()
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
            Recording shipDuring = Leg(Orbiting("during", 100, 500), 100, 500, 1, TerminalState.Boarded);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.SurfaceMobile, 100, 500), 100, 500, 9, TerminalState.Boarded);
            kerbal.EvaCrewName = "Jebediah Kerman";
            Recording panel = Leg(new ProfilePiece("panel", "Panel")
                .Sec(SegmentEnvironment.SurfaceStationary, 150, 165), 150, 165, 20, TerminalState.Landed);
            Recording panel2 = Leg(new ProfilePiece("panel2", "Panel")
                .Sec(SegmentEnvironment.SurfaceStationary, 200, 215), 200, 215, 21, TerminalState.Landed);
            Recording after = Leg(Orbiting("after", 500, 900), 500, 900, 1, TerminalState.Orbiting);
            foreach (Recording r in new[] { ship, shipDuring, after }) r.VesselName = "Ship";
            kerbal.VesselName = "Jebediah Kerman";
            RecordingTree t = Tree("ship", new[] { ship, shipDuring, kerbal, panel, panel2, after }, new[]
            {
                BP("eva", BranchPointType.EVA, 100, new[] { "ship" }, new[] { "during", "jeb" }),
                BP("place1", BranchPointType.GroundPartPlaced, 150, new[] { "jeb" }, new[] { "panel" }),
                BP("place2", BranchPointType.GroundPartPlaced, 200, new[] { "jeb" }, new[] { "panel2" }),
                BP("board", BranchPointType.Board, 500, new[] { "jeb", "during" }, new[] { "after" }),
            });

            MissionStructure s = MissionStructureBuilder.Build(t);
            Assert.Equal("after", MissionThroughLineBuilder.ContinuationSuccessor(s, s.LegsById["jeb"]));

            MissionProfile p = Build(t);
            MissionProfileLine kerbalLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.IsPerson);
            Assert.DoesNotContain(kerbalLine.Pieces, r => r.RecordingId == "panel" || r.RecordingId == "panel2");
            double end = RewatchLineEndReads.WatchedLineEndUT(p, "jeb", out string lineId, out string why);
            Assert.True(double.IsNaN(end), "the kerbal's line must not end at the placed part: end=" + end + " why=" + why);
            Assert.Equal("line-ends-boarded", why);
        }

        // An EVA kerbal who places two ground parts on the surface and boards again; each
        // part's recording ends Landed (or with partTerminal) 15 s after its placement.
        private static RecordingTree PlacedPartsShape(TerminalState partTerminal = TerminalState.Landed,
            bool firstPartMoves = false)
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
            Recording shipDuring = Leg(Orbiting("during", 100, 500), 100, 500, 1, TerminalState.Boarded);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.SurfaceMobile, 100, 500), 100, 500, 9, TerminalState.Boarded);
            kerbal.EvaCrewName = "Jebediah Kerman";
            ProfilePiece panelPiece = new ProfilePiece("panel", "Panel")
                .Sec(SegmentEnvironment.SurfaceStationary, 150, 165);
            if (firstPartMoves)
                panelPiece = new ProfilePiece("panel", "Panel")
                    .Sec(SegmentEnvironment.SurfaceStationary, 150, 160)
                    .Sec(SegmentEnvironment.Atmospheric, 160, 200, alt0: 5, alt1: 2000)
                    .Sec(SegmentEnvironment.SurfaceStationary, 200, 215);
            Recording panel = Leg(panelPiece, 150, firstPartMoves ? 215 : 165, 20, partTerminal);
            Recording panel2 = Leg(new ProfilePiece("panel2", "Panel")
                .Sec(SegmentEnvironment.SurfaceStationary, 300, 315), 300, 315, 21, TerminalState.Landed);
            Recording after = Leg(Orbiting("after", 500, 900), 500, 900, 1, TerminalState.Orbiting);
            foreach (Recording r in new[] { ship, shipDuring, after }) r.VesselName = "Ship";
            kerbal.VesselName = "Jebediah Kerman";
            return Tree("ship", new[] { ship, shipDuring, kerbal, panel, panel2, after }, new[]
            {
                BP("eva", BranchPointType.EVA, 100, new[] { "ship" }, new[] { "during", "jeb" }),
                BP("place1", BranchPointType.GroundPartPlaced, 150, new[] { "jeb" }, new[] { "panel" }),
                BP("place2", BranchPointType.GroundPartPlaced, 300, new[] { "jeb" }, new[] { "panel2" }),
                BP("board", BranchPointType.Board, 500, new[] { "jeb", "during" }, new[] { "after" }),
            });
        }

        // catches (rule R1, Steam play test 2026-12-19): a placed part that only stayed where it
        // was put drawn as four rows (Part placed, its line header, On the surface, End: Landed)
        // instead of the Part placed row alone; the part's line re-drawn by the kerbal line's
        // trailing child walk; or the row handing a rewatch jump to the part's line.
        [Fact]
        public void PlacedGroundPart_QuietPart_IsOneEventRow()
        {
            MissionProfile p = Build(PlacedPartsShape());
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));

            List<MissionProfileRow> placed = p.Rows.Where(r => r.Element == "Part placed: Panel").ToList();
            Assert.True(placed.Count == 2, rows);
            foreach (MissionProfileRow r in placed)
            {
                Assert.Equal(MissionProfileRowKind.Event, r.Kind);
                Assert.Equal(ProfileEventKind.PartPlaced, r.EventKind);
                Assert.False(r.HasCaret);
                Assert.Equal("jeb", r.LineId);
                Assert.Equal("Landed", r.Result);
                Assert.EndsWith(" It stays where it was placed.", r.Hover);
                Assert.True(RewatchJumpRows.IsMoment(r));
                Assert.Equal("jeb", RewatchJumpRows.BuildRequest(p.Rows, r, "test").LineId);
            }
            Assert.DoesNotContain(p.Rows, r => r.LineId == "panel" || r.LineId == "panel2");
            Assert.DoesNotContain(p.Rows, r => r.ParentKey != null && placed.Any(pr => pr.Key == r.ParentKey));
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Profile build:")
                && l.Contains("quietParts=2") && l.Contains("lonePhasesDropped=1") && l.Contains("evaFolded=1"));
        }

        // catches: a rewatch whose `[` / `]` lands on a quiet placed part marking no row while
        // the part is watched (its line draws none): the mark must fall back to the part's own
        // Part placed row, and only once its placement has passed.
        [Fact]
        public void QuietPlacedPart_Watched_MarksItsPartPlacedRow()
        {
            MissionProfile p = Build(PlacedPartsShape());
            MissionProfileRow first = p.Rows.Single(r => r.Element == "Part placed: Panel" && r.UT == 150);
            MissionProfileRow second = p.Rows.Single(r => r.Element == "Part placed: Panel" && r.UT == 300);
            Assert.Equal(new[] { "panel" }, first.FoldedLineIds);
            Assert.Equal(new[] { "panel2" }, second.FoldedLineIds);

            Assert.Equal("panel", RewatchJumpRows.ResolveMarkedLineId(p, "panel"));
            Assert.Equal(first.Key, RewatchJumpRows.FindCurrentRowKey(p.Rows, "panel", 160));
            Assert.Equal(second.Key, RewatchJumpRows.FindCurrentRowKey(p.Rows, "panel2", 310));
            Assert.Null(RewatchJumpRows.FindCurrentRowKey(p.Rows, "panel2", 200));
            // Watching the kerbal still marks his own rows, and the row's jump still watches him.
            Assert.Equal(second.Key, RewatchJumpRows.FindCurrentRowKey(p.Rows, "jeb", 310));
            Assert.Equal("jeb", RewatchJumpRows.BuildRequest(p.Rows, first, "test").LineId);
            Assert.Empty(p.Rows.Single(r => r.Kind == MissionProfileRowKind.Line && r.LineId == "jeb").FoldedLineIds);
        }

        // catches: R1 swallowing a placed part that did something after its placement (it was
        // destroyed, or it moved): such a part keeps its own line under the Part placed row.
        [Theory]
        [InlineData(TerminalState.Destroyed, false)]
        [InlineData(TerminalState.Landed, true)]
        public void PlacedGroundPart_ThatDidSomething_KeepsItsLine(TerminalState terminal, bool moves)
        {
            MissionProfile p = Build(PlacedPartsShape(terminal, moves));
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));
            MissionProfileLine panelLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "panel");
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(panelLine), rows);

            MissionProfileRow placed = p.Rows.First(r => r.Element == "Part placed: Panel" && r.UT == 150);
            Assert.True(placed.HasCaret, rows);
            MissionProfileRow header = p.Rows.Single(r => r.Kind == MissionProfileRowKind.Line && r.LineId == "panel");
            Assert.Equal(placed.Key, header.ParentKey);
            Assert.Contains(p.Rows, r => r.Kind == MissionProfileRowKind.Phase && r.LineId == "panel");
            // The other part stayed put and is still one row.
            Assert.DoesNotContain(p.Rows, r => r.LineId == "panel2");
            Assert.Contains(logLines, l => l.Contains("Profile build:") && l.Contains("quietParts=1"));
        }

        // catches: the quiet-part test reading a line it must keep (one with a drawn child, a
        // clipped span or another mission's dock, a person, or a missing plan) as quiet.
        [Fact]
        public void IsQuietPlacedPart_RefusesEveryLineThatCarriesMore()
        {
            MissionProfile p = Build(PlacedPartsShape());
            MissionProfileLine part = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "panel");
            MissionProfileLine kerbal = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "jeb");
            Assert.True(MissionProfileBuilder.IsQuietPlacedPart(part));
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(null));
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(kerbal));
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(new MissionProfileLine { LineId = "x" }));

            part.Children.Add(new MissionProfileLine { LineId = "c", Plan = kerbal.Plan });
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(part));
            part.Children.Clear();
            part.ExcludedSpans.Add(new ProfileSpan());
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(part));
            part.ExcludedSpans.Clear();
            part.OtherMissionDocks.Add(new ProfileOtherMissionDock());
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(part));
            part.OtherMissionDocks.Clear();
            part.Reflown = true;
            Assert.False(MissionProfileBuilder.IsQuietPlacedPart(part));
            part.Reflown = false;
            Assert.True(MissionProfileBuilder.IsQuietPlacedPart(part));
        }

        // A probe that burns up from 500: at 505 a piece splits off, which splits again at 506,
        // whose own last part goes at 507. shipEnd: when the probe's own recording ends.
        private static RecordingTree BreakupShape(double shipEnd = 505, TerminalState shipTerminal = TerminalState.Destroyed,
            double secondPieceEnd = 507, TerminalState secondPieceTerminal = TerminalState.Destroyed,
            BranchPointType split = BranchPointType.JointBreak)
        {
            Recording ship = Leg(new ProfilePiece("ship", "Probe").Cp(0, 500, "Kerbin", 640000, 0.1)
                .Sec(SegmentEnvironment.Atmospheric, 500, shipEnd, alt0: 69000, alt1: 60000), 0, shipEnd, 1, shipTerminal);
            Recording half = Leg(new ProfilePiece("half", "Probe")
                .Sec(SegmentEnvironment.Atmospheric, 505, 506, alt0: 60000, alt1: 58000), 505, 506, 2, TerminalState.Destroyed);
            Recording core = Leg(new ProfilePiece("core", "Probe")
                .Sec(SegmentEnvironment.Atmospheric, 506, secondPieceEnd, alt0: 58000, alt1: 1000),
                506, secondPieceEnd, 3, secondPieceTerminal);
            Recording tank = Leg(new ProfilePiece("tank", "Probe Debris")
                .Sec(SegmentEnvironment.Atmospheric, secondPieceEnd - 0.1, secondPieceEnd), secondPieceEnd - 0.1,
                secondPieceEnd, 4, TerminalState.Destroyed);
            tank.IsDebris = true;
            // As the recorder writes a piece that comes off: anchored to what it came off.
            half.ParentAnchorRecordingId = "ship";
            core.ParentAnchorRecordingId = "half";
            tank.ParentAnchorRecordingId = "core";
            return Tree("ship", new[] { ship, half, core, tank }, new[]
            {
                BP("b1", split, 505, new[] { "ship" }, new[] { "half" }, "DECOUPLE"),
                BP("b2", BranchPointType.JointBreak, 506, new[] { "half" }, new[] { "core" }, "DECOUPLE"),
                BP("b3", BranchPointType.JointBreak, secondPieceEnd - 0.1, new[] { "core" }, new[] { "tank" }, "DECOUPLE"),
            });
        }

        // catches (rule R5, owner 2026-12-26): a probe that came apart as it burned up drawn as a
        // chain of separations, each piece with its own header, Flight and End: Destroyed; the
        // pieces listed as vessels in the Summary; or a watched piece marking no row.
        [Theory]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Breakup)]
        public void ShipDestroyedAsItBrokeUp_IsOneBreakupAndOneEnd(BranchPointType split)
        {
            MissionProfile p = Build(BreakupShape(split: split));
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));

            MissionProfileRow breakup = p.Rows.Single(r => r.EventKind == ProfileEventKind.Breakup);
            Assert.Equal("Breakup (3 pieces)", breakup.Element);
            Assert.Equal("Breakup (3 pieces): the ship came apart as it was destroyed, and no piece survived.", breakup.Hover);
            Assert.Equal(505, breakup.UT);
            Assert.False(breakup.HasCaret);
            Assert.Equal(new[] { "half", "core" }, breakup.FoldedLineIds);
            Assert.True(p.Rows.Count(r => r.Element == "End: Destroyed") == 1, rows);
            Assert.True(p.Rows.IndexOf(breakup) < p.Rows.FindIndex(r => r.Element == "End: Destroyed"), rows);
            Assert.DoesNotContain(p.Rows, r => r.EventKind == ProfileEventKind.Separation
                || r.EventKind == ProfileEventKind.StageSeparation || r.LineId == "half" || r.LineId == "core");
            Assert.Equal("Vessels: Probe (Destroyed)", p.SummaryFacts.Single(f => f.StartsWith("Vessels:", StringComparison.Ordinal)));

            Assert.Equal(breakup.Key, RewatchJumpRows.FindCurrentRowKey(p.Rows, "half", 505.5));
            Assert.Equal(breakup.Key, RewatchJumpRows.FindCurrentRowKey(p.Rows, "core", 506.5));
            Assert.Equal("ship", RewatchJumpRows.BuildRequest(p.Rows, breakup, "test").LineId);
            Assert.Contains(logLines, l => l.Contains("Profile build:") && l.Contains("breakups=1 breakupLinesFolded=2"));
        }

        // catches: R5 swallowing a separation that was one. The ship flew on after it (or was not
        // destroyed at all), or a piece came down alive or outlived the ship by more than a
        // moment: every separation, header and end stays.
        [Theory]
        [InlineData(508.0, TerminalState.Destroyed, 507.0, TerminalState.Destroyed, true)]
        [InlineData(505.0, TerminalState.SubOrbital, 507.0, TerminalState.Destroyed, true)]
        [InlineData(505.0, TerminalState.Destroyed, 507.0, TerminalState.Landed, false)]
        [InlineData(505.0, TerminalState.Destroyed, 520.0, TerminalState.Destroyed, false)]
        public void SeparationThatIsNoBreakup_KeepsItsRows(double shipEnd, TerminalState shipTerminal,
            double pieceEnd, TerminalState pieceTerminal, bool halfBrokeUp)
        {
            MissionProfile p = Build(BreakupShape(shipEnd, shipTerminal, pieceEnd, pieceTerminal));
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));
            MissionProfileLine ship = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "ship");
            Assert.Null(MissionProfileBuilder.FindBreakup(ship));
            Assert.Contains(p.Rows, r => r.EventKind == ProfileEventKind.Separation && r.LineId == "ship");
            Assert.Contains(p.Rows, r => r.Kind == MissionProfileRowKind.Line && r.LineId == "half");
            // The piece itself still reads as a break-up when that is how it ended.
            List<string> brokeUp = p.Rows.Where(r => r.EventKind == ProfileEventKind.Breakup).Select(r => r.LineId).ToList();
            Assert.True(brokeUp.SequenceEqual(halfBrokeUp ? new[] { "half" } : new string[0]), rows);
            Assert.Equal(!halfBrokeUp, p.Rows.Any(r => r.Kind == MissionProfileRowKind.Line && r.LineId == "core"));
        }

        // catches: "no piece survived" when one did and the player left it out of the mission: its
        // line is dropped whole, so nothing drawn says how it ended.
        [Fact]
        public void PieceLeftOutOfTheMission_IsNoBreakup()
        {
            RecordingTree tree = BreakupShape();
            Recording pod = Leg(new ProfilePiece("pod", "Pod").Sec(SegmentEnvironment.Atmospheric, 505, 900, alt0: 60000, alt1: 100),
                505, 900, 9, TerminalState.Landed);
            pod.ParentAnchorRecordingId = "ship";
            tree.AddOrReplaceRecording(pod);
            tree.BranchPoints.Add(BP("b4", BranchPointType.JointBreak, 505, new[] { "ship" }, new[] { "pod" }, "DECOUPLE"));
            var mission = new Mission("m", tree.Id, "Synthetic");
            mission.ExcludedIntervalKeys.Add("pod");
            MissionProfile p = Build(tree, mission: mission);
            Assert.DoesNotContain(p.Rows, r => r.LineId == "pod");
            Assert.DoesNotContain(p.Rows, r => r.LineId == "ship" && r.EventKind == ProfileEventKind.Breakup);
            Assert.Contains(p.Rows, r => r.Kind == MissionProfileRowKind.Line && r.LineId == "half");
        }

        // catches: a kerbal who left the ship in its last second folded with the pieces, or
        // keeping the break-up from being read as one.
        [Fact]
        public void KerbalWhoLeftAsTheShipBrokeUp_KeepsTheEvaRows()
        {
            RecordingTree tree = BreakupShape();
            Recording jeb = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.Atmospheric, 504.5, 600, alt0: 60000, alt1: 100), 504.5, 600, 9, TerminalState.Landed);
            jeb.EvaCrewName = "Jebediah Kerman";
            tree.AddOrReplaceRecording(jeb);
            tree.BranchPoints.Add(BP("eva", BranchPointType.EVA, 504.5, new[] { "ship" }, new[] { "jeb" }));
            MissionProfile p = Build(tree);
            Assert.Contains(p.Rows, r => r.EventKind == ProfileEventKind.Breakup && r.Element == "Breakup (3 pieces)");
            Assert.Contains(p.Rows, r => r.Kind == MissionProfileRowKind.Line && r.LineId == "jeb");
        }

        // catches (rule R3): a kerbal line in space drawn as header + a bare `EVA` phase row that
        // repeats it (same start, span and place, empty result); its events must hang under the
        // header one indent deeper.
        [Fact]
        public void SpaceEva_LoneEvaPhase_EventsHangUnderTheLineRow()
        {
            MissionProfile p = Build(EvaShape(SegmentEnvironment.ExoBallistic, 400));
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));
            MissionProfileRow header = p.Rows.Single(r => r.Kind == MissionProfileRowKind.Line && r.LineId == "jeb");
            MissionProfileLine jeb = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "jeb");
            Assert.True(MissionProfileBuilder.LoneGenericEvaPhase(jeb) != null, rows + " phases="
                + string.Join(",", jeb.Plan.Phases.Select(ph => ph.Kind + "/" + ph.SubPhases.Count + "/" + ph.LastOrbit.Tier)));
            Assert.DoesNotContain(p.Rows, r => r.Kind == MissionProfileRowKind.Phase && r.LineId == "jeb");
            MissionProfileRow board = p.Rows.Single(r => r.LineId == "jeb" && r.EventKind == ProfileEventKind.Board);
            Assert.Equal(header.Key, board.ParentKey);
            Assert.Equal(header.Depth + 1, board.Depth);
            Assert.True(header.HasCaret, rows);
            // The header stands in for the dropped phase row: no phase count, the phase's
            // inferred mark carried.
            Assert.DoesNotContain(" phase", header.Hover);
            Assert.True(header.IsInferred, header.Hover);
            // Rule R4: the EVA event is folded into the header, so one row reads the EVA.
            Assert.DoesNotContain(p.Rows, r => r.EventKind == ProfileEventKind.Eva);
            Assert.Single(p.Rows, r => r.Element.StartsWith("EVA: Jebediah Kerman", StringComparison.Ordinal));
            Assert.DoesNotContain(MissionProfileBuilder.SurfaceEvaSentence, header.Hover);
            Assert.Contains(logLines, l => l.Contains("Profile build:") && l.Contains("lonePhasesDropped=1")
                && l.Contains("evaFolded=1"));
        }

        // catches: a header standing in for a dropped phase row losing that phase hover's
        // counts or its predicted-time sentence.
        [Fact]
        public void PhaseExtras_CarryCountsAndPredictedSentence()
        {
            var phase = new ProfilePhase { Kind = ProfilePhaseKind.Eva, StartUT = 100, EndUT = 200, PredictedSeconds = 40 };
            phase.Events.Add(new ProfileEvent { Kind = ProfileEventKind.Burn, UT = 120, MergedBurns = 2 });
            phase.Events.Add(new ProfileEvent { Kind = ProfileEventKind.FlagPlanted, UT = 150 });
            var sb = new System.Text.StringBuilder("x.");
            MissionProfileBuilder.AppendPhaseExtras(sb, phase);
            Assert.Equal("x. 2 burns, 1 flag planted. " + MissionProfileBuilder.PredictedTailSentence(40), sb.ToString());

            var whole = new ProfilePhase { Kind = ProfilePhaseKind.Eva, StartUT = 100, EndUT = 200, PredictedSeconds = 100 };
            sb = new System.Text.StringBuilder("x.");
            MissionProfileBuilder.AppendPhaseExtras(sb, whole);
            Assert.Equal("x. " + MissionProfileBuilder.PredictedSentence, sb.ToString());

            sb = new System.Text.StringBuilder("x.");
            MissionProfileBuilder.AppendPhaseExtras(sb, new ProfilePhase { Kind = ProfilePhaseKind.Eva, StartUT = 0, EndUT = 10 });
            Assert.Equal("x.", sb.ToString());
        }

        // catches (rule R4, Steam rewatch 2026-12-20, todo PROFILE-EVA-ONE-ROW): a surface EVA
        // drawn as three rows at one instant (the EVA event on the ship's line, the kerbal's
        // header with the same text, and his one `On the surface (EVA)` phase).
        [Fact]
        public void SurfaceEva_OneRowPerEva()
        {
            MissionProfile p = Build(EvaShape(SegmentEnvironment.SurfaceMobile, 400));
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));
            MissionProfileRow eva = Assert.Single(p.Rows, r => r.Element.StartsWith("EVA: Jebediah Kerman", StringComparison.Ordinal));
            Assert.Equal(MissionProfileRowKind.Line, eva.Kind);
            Assert.Equal(MissionProfileBuilder.LineKeyPrefix + "jeb", eva.Key);
            Assert.Equal("jeb", eva.LineId);
            Assert.Equal(100, eva.UT);
            Assert.True(eva.HasCaret, rows);
            Assert.DoesNotContain(p.Rows, r => r.Kind == MissionProfileRowKind.Phase && r.LineId == "jeb");
            Assert.DoesNotContain(p.Rows, r => r.EventKind == ProfileEventKind.Eva);
            // The folded row sits where the event did: under the ship's phase, one indent below it.
            MissionProfileRow shipPhase = p.Rows.Single(r => r.Key == eva.ParentKey);
            Assert.Equal(MissionProfileRowKind.Phase, shipPhase.Kind);
            Assert.Equal(shipPhase.Depth + 1, eva.Depth);
            MissionProfileRow board = p.Rows.Single(r => r.LineId == "jeb" && r.EventKind == ProfileEventKind.Board);
            Assert.Equal(eva.Key, board.ParentKey);
            Assert.Equal(eva.Depth + 1, board.Depth);
            // The header says where the dropped phase row did.
            Assert.Contains(MissionProfileBuilder.SurfaceEvaSentence, eva.Hover);
            Assert.False(string.IsNullOrEmpty(eva.Location), rows);
            Assert.NotNull(MissionProfileBuilder.LoneGenericEvaPhase(
                MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "jeb")));
            Assert.Contains(logLines, l => l.Contains("Profile build:") && l.Contains("lonePhasesDropped=1")
                && l.Contains("evaFolded=1"));

            // The rewatch reads the folded row as the kerbal's moment: its jump watches him, and
            // watching him before his first event has passed marks it.
            Assert.True(RewatchJumpRows.IsMoment(eva));
            Assert.Equal("jeb", RewatchJumpRows.BuildRequest(p.Rows, eva, "test").LineId);
            Assert.Equal(eva.Key, RewatchJumpRows.FindCurrentRowKey(p.Rows, "jeb", 300));
        }

        // catches: R4 widening R3 past the phases that repeat the header: a kerbal line with more
        // than one phase (a jetpack hop between two surface stays) keeps every phase row, and a
        // lone Jetpack flight phase (its result says the height reached) is never dropped.
        [Fact]
        public void SurfaceEvaWithAHop_KeepsItsPhases_JetpackNeverDropped()
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
            Recording shipDuring = Leg(Orbiting("during", 100, 500), 100, 500, 1, TerminalState.Boarded);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.SurfaceStationary, 100, 200)
                .Sec(SegmentEnvironment.Approach, 200, 260, "Kerbin", 3000, 3100)
                .Sec(SegmentEnvironment.SurfaceMobile, 260, 500), 100, 500, 9, TerminalState.Boarded);
            kerbal.EvaCrewName = "Jebediah Kerman";
            Recording after = Leg(Orbiting("after", 500, 900), 500, 900, 1, TerminalState.Orbiting);
            foreach (Recording r in new[] { ship, shipDuring, after }) r.VesselName = "Ship";
            kerbal.VesselName = "Jebediah Kerman";
            RecordingTree t = Tree("ship", new[] { ship, shipDuring, kerbal, after }, new[]
            {
                BP("eva", BranchPointType.EVA, 100, new[] { "ship" }, new[] { "during", "jeb" }),
                BP("board", BranchPointType.Board, 500, new[] { "jeb", "during" }, new[] { "after" }),
            });
            MissionProfile p = Build(t);
            string rows = string.Join(" // ", p.Rows.Select(MissionProfileFixtureTests.Row));
            MissionProfileLine jeb = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "jeb");
            Assert.True(jeb.Plan.Phases.Count > 1, rows);
            Assert.Null(MissionProfileBuilder.LoneGenericEvaPhase(jeb));
            Assert.Equal(jeb.Plan.Phases.Count,
                p.Rows.Count(r => r.Kind == MissionProfileRowKind.Phase && r.LineId == "jeb" && r.Depth == p.Rows.Single(h => h.Key == MissionProfileBuilder.LineKeyPrefix + "jeb").Depth + 1));
            // The event is still folded into the header (R4a holds for any kerbal line).
            Assert.Single(p.Rows, r => r.Element.StartsWith("EVA: Jebediah Kerman", StringComparison.Ordinal));

            var hop = new MissionProfileLine { LineId = "k", IsPerson = true, Plan = new PhasePlan() };
            hop.Plan.Phases.Add(new ProfilePhase { Kind = ProfilePhaseKind.JetpackFlight, StartUT = 0, EndUT = 10 });
            Assert.Null(MissionProfileBuilder.LoneGenericEvaPhase(hop));
            hop.Plan.Phases[0].Kind = ProfilePhaseKind.EvaSurface;
            Assert.NotNull(MissionProfileBuilder.LoneGenericEvaPhase(hop));
            hop.IsPerson = false;
            Assert.Null(MissionProfileBuilder.LoneGenericEvaPhase(hop));
        }

        private static RecordingTree EvaShape(SegmentEnvironment env, double evaSeconds)
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
            Recording shipDuring = Leg(Orbiting("during", 100, 100 + evaSeconds), 100, 100 + evaSeconds, 1, TerminalState.Boarded);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(env, 100, 100 + evaSeconds), 100, 100 + evaSeconds, 9, TerminalState.Boarded);
            kerbal.EvaCrewName = "Jebediah Kerman";
            Recording after = Leg(Orbiting("after", 100 + evaSeconds, 900), 100 + evaSeconds, 900, 1, TerminalState.Orbiting);
            foreach (Recording r in new[] { ship, shipDuring, after }) r.VesselName = "Ship";
            kerbal.VesselName = "Jebediah Kerman";
            return Tree("ship", new[] { ship, shipDuring, kerbal, after }, new[]
            {
                BP("eva", BranchPointType.EVA, 100, new[] { "ship" }, new[] { "during", "jeb" }),
                BP("board", BranchPointType.Board, 100 + evaSeconds, new[] { "jeb", "during" }, new[] { "after" }),
            });
        }

        // The live shape of a board (lanes MRW-7 / MRW-12): the Board branch point sits at the
        // kerbal's last sample and both parents' recordings run on a little past it (the
        // boarding animation; MRW-12 kerbal 184.94 vs Board 183.06, MRW-7 pod 185.07 vs 184.55),
        // so the boarded vessel's after-board piece starts inside the kerbal's last interval.
        private static RecordingTree LiveBoardShape()
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
            Recording during = Leg(Orbiting("during", 100, 400.5), 100, 400.5, 1);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.SurfaceMobile, 100, 401.88), 100, 401.88, 9, TerminalState.Boarded);
            kerbal.EvaCrewName = "Jebediah Kerman";
            Recording after = Leg(Orbiting("after", 400, 900), 400, 900, 1, TerminalState.Landed);
            foreach (Recording r in new[] { ship, during, after }) r.VesselName = "Ship";
            kerbal.VesselName = "Jebediah Kerman";
            RecordingTree t = Tree("ship", new[] { ship, during, kerbal, after }, new[]
            {
                BP("eva", BranchPointType.EVA, 100, new[] { "ship" }, new[] { "during", "jeb" }),
                BP("board", BranchPointType.Board, 400, new[] { "jeb", "during" }, new[] { "after" }),
            });
            kerbal.ChildBranchPointId = "board";
            during.ChildBranchPointId = "board";
            return t;
        }

        // catches: a kerbal's line reading past his board into the boarded vessel's after-board
        // piece when his recording ends a little after the Board branch point (todo
        // PROFILE-PERSON-LINE-TAKES-BOARDED-VESSEL / REWATCH-KERBAL-LINE-READS-THROUGH-BOARD):
        // the line ended Landed at the capsule's end instead of at the board.
        [Fact]
        public void KerbalRecordingPastTheBoard_LineEndsAtTheBoard_NotWithTheBoardedVessel()
        {
            RecordingTree t = LiveBoardShape();
            MissionProfile p = Build(t);

            MissionProfileLine kerbalLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.IsPerson);
            Assert.Equal(new[] { "jeb" }, kerbalLine.Pieces.Select(r => r.RecordingId).ToArray());
            Assert.Equal(ProfileEventKind.Board, kerbalLine.Anchors.OrderBy(a => a.UT).Last().Kind);
            Assert.DoesNotContain(kerbalLine.Anchors, a => a.Kind == ProfileEventKind.End);
            Assert.Equal("Ship", kerbalLine.Anchors.Single(a => a.Kind == ProfileEventKind.Board).RefName);

            MissionProfileLine shipLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "ship");
            Assert.Equal(new[] { "ship", "during", "after" }, shipLine.Pieces.Select(r => r.RecordingId).ToArray());
            Assert.Equal("Jebediah Kerman", shipLine.Anchors.Single(a => a.Kind == ProfileEventKind.Board).RefName);

            // The Missions row is untouched: it already ended at the kerbal's own end.
            Assert.Equal(401.88, kerbalLine.Row.EndUT, 6);
            Assert.Equal("Boarded", kerbalLine.Row.EndEvent);

            double end = RewatchLineEndReads.WatchedLineEndUT(p, "jeb", out string lineId, out string why);
            Assert.True(double.IsNaN(end), "the kerbal's line must end at his board: end=" + end + " why=" + why);
            Assert.Equal("line-ends-boarded", why);

            Assert.Contains(logLines, l => l.Contains("[Profile]")
                && l.Contains("Profile line stops at a merge: line=jeb owner=jeb piece=after origin=Board")
                && l.Contains("pieceStart=400.00 rowEnd=401.88"));
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Profile build:")
                && l.Contains("mergedPiecesLeft=1"));
        }

        // catches: the merged-piece rule cutting a vessel line that continues through its own
        // dock (the run that reached the docked piece first keeps it), or the docked-in vessel's
        // line taking the merged piece because its recording ends a little past the dock.
        [Fact]
        public void DockWithBothRecordingsPastTheDock_ShipContinues_ProbeEndsAtTheDock()
        {
            Recording ship = Leg(Orbiting("ship", 0, 100), 0, 100, 1);
            Recording shipB = Leg(Orbiting("shipB", 100, 500.6), 100, 500.6, 1);
            Recording probe = Leg(Orbiting("probe", 100, 500.4), 100, 500.4, 2, TerminalState.Docked);
            Recording combined = Leg(Orbiting("combined", 500, 900), 500, 900, 1, TerminalState.Orbiting);
            foreach (Recording r in new[] { ship, shipB, combined }) r.VesselName = "Ship";
            probe.VesselName = "Probe";
            RecordingTree t = Tree("ship", new[] { ship, shipB, probe, combined }, new[]
            {
                BP("dec", BranchPointType.JointBreak, 100, new[] { "ship" }, new[] { "shipB", "probe" }, "DECOUPLE"),
                BP("dock", BranchPointType.Dock, 500, new[] { "shipB", "probe" }, new[] { "combined" }),
            });
            shipB.ChildBranchPointId = "dock";
            probe.ChildBranchPointId = "dock";

            MissionProfile p = Build(t);
            MissionProfileLine shipLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "ship");
            MissionProfileLine probeLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "probe");
            Assert.Equal(new[] { "ship", "shipB", "combined" }, shipLine.Pieces.Select(r => r.RecordingId).ToArray());
            Assert.Equal(new[] { "probe" }, probeLine.Pieces.Select(r => r.RecordingId).ToArray());
            Assert.Contains(shipLine.Anchors, a => a.Kind == ProfileEventKind.Docking);
            Assert.Contains(shipLine.Anchors, a => a.Kind == ProfileEventKind.End && a.Terminal == TerminalState.Orbiting);
            Assert.Contains(probeLine.Anchors, a => a.Kind == ProfileEventKind.Docking);
            Assert.DoesNotContain(probeLine.Anchors, a => a.Kind == ProfileEventKind.End);
        }

        // catches: the Profile and the Missions tab disagreeing on who holds a boarded vessel's
        // after-board piece. The composition gives a Dock / Board merged piece to the run that
        // reaches it first; when the kerbal's run is walked before the boarded vessel's (he left
        // a lander that separated before the probe he boards), his row holds the probe's
        // after-board flight, and so does his Profile line, whatever the recordings' overrun.
        [Fact]
        public void KerbalRunReachesTheBoardedPieceFirst_LineFollowsTheMissionsRow()
        {
            Recording ship = Leg(Orbiting("ship", 0, 10), 0, 10, 1);
            Recording ship2 = Leg(Orbiting("ship2", 10, 20), 10, 20, 1);
            Recording ship3 = Leg(Orbiting("ship3", 20, 900), 20, 900, 1, TerminalState.Orbiting);
            Recording lander = Leg(Orbiting("lander", 10, 50), 10, 50, 3);
            Recording landerB = Leg(Orbiting("landerB", 50, 900), 50, 900, 3, TerminalState.Landed);
            Recording probe = Leg(Orbiting("probe", 20, 300.3), 20, 300.3, 4);
            Recording kerbal = Leg(new ProfilePiece("jeb", "Jebediah Kerman").Eva("Jebediah Kerman")
                .Sec(SegmentEnvironment.SurfaceMobile, 50, 300.5), 50, 300.5, 9, TerminalState.Boarded);
            kerbal.EvaCrewName = "Jebediah Kerman";
            Recording probeAfter = Leg(Orbiting("probeAfter", 300, 900), 300, 900, 4, TerminalState.Landed);
            foreach (Recording r in new[] { ship, ship2, ship3 }) r.VesselName = "Ship";
            lander.VesselName = landerB.VesselName = "Lander";
            probe.VesselName = probeAfter.VesselName = "Probe";
            kerbal.VesselName = "Jebediah Kerman";
            RecordingTree t = Tree("ship", new[] { ship, ship2, ship3, lander, landerB, probe, kerbal, probeAfter }, new[]
            {
                BP("d1", BranchPointType.JointBreak, 10, new[] { "ship" }, new[] { "ship2", "lander" }, "DECOUPLE"),
                BP("d2", BranchPointType.JointBreak, 20, new[] { "ship2" }, new[] { "ship3", "probe" }, "DECOUPLE"),
                BP("eva", BranchPointType.EVA, 50, new[] { "lander" }, new[] { "landerB", "jeb" }),
                BP("board", BranchPointType.Board, 300, new[] { "jeb", "probe" }, new[] { "probeAfter" }),
            });
            kerbal.ChildBranchPointId = "board";
            probe.ChildBranchPointId = "board";

            MissionProfile p = Build(t);
            MissionProfileLine kerbalLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.IsPerson);
            MissionProfileLine probeLine = MissionProfileLineBuilder.All(p.Lines).Single(l => l.LineId == "probe");
            Assert.Equal(900, kerbalLine.Row.EndUT, 6);
            Assert.Equal(new[] { "jeb", "probeAfter" }, kerbalLine.Pieces.Select(r => r.RecordingId).ToArray());
            Assert.Equal(300.3, probeLine.Row.EndUT, 6);
            Assert.Equal(new[] { "probe" }, probeLine.Pieces.Select(r => r.RecordingId).ToArray());
        }

        // catches: the empty state missing (a tree with no recorded flight shows the Log's
        // one muted row) and a null tree throwing.
        [Fact]
        public void EmptyTree_ShowsTheLogsEmptyRow()
        {
            MissionProfile p = Build(new RecordingTree { Id = "empty", TreeName = "Empty" });
            Assert.True(p.IsEmpty);
            Assert.Equal(ProfileLabels.EmptyText, p.Rows.Single().Element);
            MissionProfile none = MissionProfileBuilder.BuildProfile(new MissionProfileRequest());
            Assert.True(none.IsEmpty);
            Assert.Equal("Parsek - Profile", none.Title);
        }

        // catches: the build summary, the per-line trace or the rate-limited In space line
        // missing from the log (section 9), or a culture-dependent number in them.
        [Fact]
        public void Logging_SummaryPerLineAndUnclassified()
        {
            Recording r = Leg(new ProfilePiece("lost").Sec(SegmentEnvironment.ExoBallistic, 0, 500, alt0: 200000, alt1: 300000),
                0, 500, 1);
            r.VesselName = "Lost";
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Build(Tree("lost", new[] { r }, new BranchPoint[0]));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Profile build: mission=m tree=t-lost lines=1")
                && l.Contains("unclassified=1"));
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Profile line: id=lost name='Lost' pieces=1 ut=[0.0,500.0]")
                && l.Contains("Unclassified(space-start)"));
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("In space phase: line=lost")
                && l.Contains("reason=orbit unknown"));
        }

        // catches: the hover of an In space row saying why no rule named it twice.
        [Fact]
        public void InSpaceHover_GivesItsReasonOnce()
        {
            Recording r = Leg(new ProfilePiece("lost").Sec(SegmentEnvironment.ExoBallistic, 0, 500, alt0: 200000, alt1: 300000),
                0, 500, 1);
            MissionProfileRow row = Assert.Single(Build(Tree("lost", new[] { r }, new BranchPoint[0])).Rows, x => x.IsUnclassified);
            Assert.EndsWith("In space: 8m 20s, " + MissionPhaseAnalyzer.ReasonOrbitUnknown + ".", row.Hover);
        }

        // catches (S11-G3): the vessel row and the phase row showing what the readable burns spent
        // as the whole (a flight half flown before the readings existed): both read `-`, a coast
        // beside them stays empty, and the log names the phase that has the hole.
        [Fact]
        public void VesselAndPhaseSpent_WithOneBurnNotRead_AreADash_AndLogged()
        {
            Recording r = Leg(new ProfilePiece("half-read")
                    .Cp(0, 1000, "Kerbin", 680000, 0.005)
                    .Sec(SegmentEnvironment.ExoPropulsive, 1000, 1030).Engine(999, 1029)
                    .Cp(1030, 3000, "Kerbin", 700000, 0.02)
                    .Dv(2998.98, DeltaVTrigger.BurnStart, 2400)
                    .Sec(SegmentEnvironment.ExoPropulsive, 3000, 3010).Engine(2999, 3009)
                    .Dv(3010.25, DeltaVTrigger.BurnEnd, 2200)
                    .Cp(3010, 5000, "Kerbin", 720000, 0.02)
                    .Dv(5000, DeltaVTrigger.End, 2200),
                0, 5000, 1, TerminalState.Orbiting);
            r.VesselName = "Half Read";
            MissionProfile p = Build(Tree("half-read", new[] { r }, new BranchPoint[0]));
            MissionProfileRow header = p.Rows.Single(x => x.Kind == MissionProfileRowKind.Line);
            MissionProfileRow phase = p.Rows.Single(x => x.Kind == MissionProfileRowKind.Phase);
            Assert.Equal("-", header.Spent);
            Assert.False(header.HasSpent);
            Assert.Equal("2,200", header.Left);
            Assert.Equal("-", phase.Spent);
            Assert.False(phase.HasSpent);
            Assert.Contains(p.Rows, x => x.EventKind == ProfileEventKind.Burn && x.Spent == "200");
            Assert.Contains(logLines, l => l.Contains("[Profile]") && l.Contains("Profile line: id=half-read")
                && l.EndsWith(" spent=unknown(Orbit) groundHops=0", StringComparison.Ordinal));
        }

        // catches: rows that depend on where the recording was cut (section 11.2 row
        // independence): mun-landing-recorded's one version-1 recording re-cut inside a coast
        // with checkpoint evidence spanning the cut, inside a burn, at the atmosphere exit and
        // inside the capture burn reads the same plan.
        [Fact]
        public void RowIndependence_ReCutRecording_SamePlan()
        {
            string Signature(PhasePlan plan)
            {
                var ic = CultureInfo.InvariantCulture;
                return string.Join("\n", plan.Phases.Select(ph => ph.Kind + " " + ph.StartUT.ToString("F1", ic) + "-"
                    + ph.EndUT.ToString("F1", ic) + " :: " + string.Join("; ", ph.Events.Select(e => e.Kind + "/" + e.BurnKind
                    + "@" + e.UT.ToString("F1", ic) + "-" + (double.IsNaN(e.EndUT) ? "" : e.EndUT.ToString("F1", ic))))));
            }
            PhasePlan Run(List<Recording> pieces)
            {
                var input = new VesselLineInput
                {
                    LineId = "line", LaunchBodyName = "Kerbin", BodyFacts = RecordingOptimizer.StockBodyFacts,
                };
                input.Pieces.AddRange(pieces);
                return MissionPhaseAnalyzer.Analyze(input);
            }
            Recording Root() => StructureListBdockFixtureTests.LoadFixtureTrees("mun-landing-recorded", 1)[0]
                .Recordings["61f3775361fe4130a66a69b1425b7209"];

            string whole = Signature(Run(new List<Recording> { Root() }));
            Recording head = Root();
            var pieces = new List<Recording> { head };
            // Cuts on physics section boundaries that carry a sample (SplitAtUT interpolates any
            // other cut through Unity's Quaternion.Slerp): the atmosphere exit, inside the
            // parking-orbit coast whose checkpoint evidence lies on both sides of the cut,
            // inside the merged correction burn, between the capture and the descent.
            var regions = new[] { new[] { 212.0, 212.5 }, new[] { 300.5, 1871.0 }, new[] { 4897.0, 4915.0 } };
            foreach (double[] region in regions)
            {
                Recording last = pieces[pieces.Count - 1];
                double cut = last.TrackSections.Select(t => t.startUT)
                    .Where(ut => ut > region[0] && ut < region[1] && last.Points.Any(pt => pt.ut == ut))
                    .DefaultIfEmpty(double.NaN).First();
                Assert.False(double.IsNaN(cut), "no sampled section start in " + region[0] + ".." + region[1]);
                Recording tail = RecordingOptimizer.SplitAtUT(last, cut);
                Assert.NotNull(tail);
                tail.RecordingId = "cut-" + cut.ToString("F0", CultureInfo.InvariantCulture);
                tail.TerminalStateValue = last.TerminalStateValue;
                last.TerminalStateValue = null;
                pieces.Add(tail);
            }
            Assert.Equal(4, pieces.Count);
            Assert.Equal(whole, Signature(Run(pieces)));
        }
    }
}
