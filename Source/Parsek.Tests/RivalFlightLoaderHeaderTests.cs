using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalFlightLoader.TryReadHeaders"/> (multiplayer R3W-03) over tree files the exporter
    /// makes from trees this test builds: what a header says, and that a flight this install cannot
    /// play, however it came to be so, costs that flight and no other.
    /// </summary>
    [Collection("Sequential")]
    public class RivalFlightLoaderHeaderTests : IDisposable
    {
        private const string Hash = "00ff00ff00ff00ff";
        private readonly List<string> logLines = new List<string>();
        private readonly ITestOutputHelper output;

        public RivalFlightLoaderHeaderTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            MissionStore.ResetForTesting();
            GroupHierarchyStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        // ------------------------------------------------------------------ a rival's mission

        private static Recording Rec(string id, double start = 10, double end = 20)
        {
            return new Recording
            {
                RecordingId = id, TreeId = "t1", VesselName = "Ship " + id, ExplicitStartUT = start, ExplicitEndUT = end,
                PrecHash = Hash, RecordingFormatVersion = 2, SplitRuleVersion = 4, VesselPersistentId = 7,
                TerminalStateValue = TerminalState.Destroyed,
            };
        }

        /// <summary>The tree file as the exporter writes it, for a test to spoil.</summary>
        private static ConfigNode FileOf(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "t1", TreeName = "Mission", RootRecordingId = recs[0].RecordingId };
            foreach (Recording rec in recs)
                tree.AddOrReplaceRecording(rec);
            return RaceTreeProjection.Build(tree, recs.ToList(),
                new RacePublicNames(new[] { tree }, (tag, args) => tag), rec => true);
        }

        private static ConfigNode NodeOf(ConfigNode file, string id)
        {
            return file.GetNode("RECORDING_TREE").GetNodes("RECORDING").Single(n => n.GetValue("recordingId") == id);
        }

        private static byte[] Bytes(ConfigNode file)
        {
            byte[] bytes;
            string reason;
            Assert.True(RaceCfgText.TryFormat(file, StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason), reason);
            return bytes;
        }

        private static Standing StandingOf(params string[] ids)
        {
            var standing = new Standing { PlayerId = "ana" };
            foreach (string id in ids)
                standing.Recordings.Add(Row(id));
            return standing;
        }

        private static StandingRecording Row(string id, string tree = "t1")
        {
            return new StandingRecording
            {
                Id = id, TreeId = tree, StartUT = 10, EndUT = 20, Prec = Hash, Ghost = Hash,
                FormatVersion = RecordingSchema.CurrentRecordingFormatVersion,
                SchemaGeneration = RecordingSchema.CurrentRecordingSchemaGeneration,
            };
        }

        private static bool Read(byte[] file, Standing standing, out List<RivalFlightHeader> headers, out string reason)
        {
            return RivalFlightLoader.TryReadHeaders(file, standing, new StandingTree { Id = "t1", Hash = Hash },
                RivalFlightFlattenTests.Body, out headers, out reason);
        }

        /// <summary>Every flight as <c>id:ok</c> or <c>id:reason</c>.</summary>
        private static string Outcome(ConfigNode file, Standing standing)
        {
            List<RivalFlightHeader> headers;
            string reason;
            Assert.True(Read(Bytes(file), standing, out headers, out reason), reason);
            return Outcome(headers);
        }

        private static string Outcome(List<RivalFlightHeader> headers)
        {
            foreach (RivalFlightHeader header in headers)
            {
                Assert.Equal(header.Playable, header.UnplayableReason == null);
                Assert.Equal("ana", new RivalFlight(header).Header.PlayerId);
            }
            return string.Join(" ", headers.Select(h => h.RecordingId + ":" + (h.UnplayableReason ?? "ok")));
        }

        // ------------------------------------------------------------------ what a header says

        [Fact]
        public void Fields_AreTheRecordings()
        {
            Recording stage = Rec("stage", 12.5, 41.25);
            stage.IsDebris = true;
            stage.ParentAnchorRecordingId = "ship";
            stage.QuietDestroyedEnd = true;
            stage.EndpointPhase = RecordingEndpointPhase.SurfacePosition;
            stage.EndpointBodyName = "Mun";
            stage.TerrainHeightAtEnd = 812.5;
            var where = new SurfacePosition
            {
                body = "Mun", latitude = 1.5, longitude = -2.5, altitude = 813.0,
                rotation = new Quaternion(0f, 0.5f, 0f, 0.5f), rotationRecorded = true, situation = SurfaceSituation.Splashed,
            };
            stage.TerminalPosition = where;
            where.latitude = 9;
            stage.SurfacePos = where;
            Recording ship = Rec("ship");
            ship.TerminalStateValue = TerminalState.Orbiting;
            ship.TerminalOrbitBody = "Kerbin";
            ship.TerminalOrbitInclination = 1;
            ship.TerminalOrbitEccentricity = 0.25;
            ship.TerminalOrbitSemiMajorAxis = 700000;
            ship.TerminalOrbitLAN = 4;
            ship.TerminalOrbitArgumentOfPeriapsis = 5;
            ship.TerminalOrbitMeanAnomalyAtEpoch = 6;
            ship.TerminalOrbitEpoch = 19;
            Standing standing = StandingOf("ship", "stage");
            standing.Recordings.Add(Row("elsewhere", "t2"));

            List<RivalFlightHeader> headers;
            string reason;
            Assert.True(Read(Bytes(FileOf(ship, stage)), standing, out headers, out reason), reason);
            Assert.Equal("ship:ok stage:ok", Outcome(headers));
            AssertSame(ship, headers[0], false);
            AssertSame(stage, headers[1], false);
            Assert.Equal("Ship ship", headers[0].VesselName);
            Assert.False(headers[0].ParentAnchored);
            Assert.True(headers[1].ParentAnchored);
            Assert.Null(headers[1].LeftoverUntilUT);
            Assert.Contains(logLines, l => l.Contains("[RivalStore] Tree headers: player=ana tree=t1 flights=2 unplayable=0"));
            Assert.Empty(RecordingStore.CommittedRecordings);
            Assert.Empty(RecordingStore.CommittedTrees);
        }

        /// <summary>Another ship took the craft along before the crash that was foretold: the owner sees none, so no rival does.</summary>
        [Theory]
        [InlineData(true, 15.0, true)]
        [InlineData(false, 15.0, false)]          // a crash that was flown stays one
        [InlineData(true, double.NaN, false)]
        public void ACrashThatWasCalledOff_EndsAtTheDateItWasCaught(bool foretold, double caught, bool isCalledOff)
        {
            Recording stage = Rec("stage");
            stage.TerminalPredicted = foretold;
            stage.MergedAwayUT = caught;
            ConfigNode file = FileOf(stage);
            Assert.Equal(isCalledOff ? "15" : null, NodeOf(file, "stage").GetValue("mergedAwayUT"));
            Assert.True(Read(Bytes(file), StandingOf("stage"), out List<RivalFlightHeader> headers, out string reason), reason);
            RivalFlightHeader header = Assert.Single(headers);
            Assert.Equal(isCalledOff ? caught : (double?)null, header.CaughtUT);

            var flight = new RivalFlight(header);
            Assert.Equal(isCalledOff ? (TerminalState?)null : TerminalState.Destroyed, flight.TerminalStateValue);
            Assert.True(flight.IsShownAt(14.9));
            Assert.Equal(!isCalledOff, flight.IsShownAt(15.1));
            // A loop flies the mission again, and nobody catches it there.
            RivalFlight again = flight.MovedCopy(new RivalMove { Seconds = 100, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity }, RivalFlightFlattenTests.Body);
            Assert.Equal(TerminalState.Destroyed, again.TerminalStateValue);
            Assert.True(again.IsShownAt(115.1));
        }

        private static void AssertSame(Recording own, RivalFlightHeader h, bool linkedOldTip, RecordingTree sharedFrom = null)
        {
            Assert.Equal(own.RecordingId, h.RecordingId);
            Assert.Equal(own.TreeId, h.TreeId);
            Assert.Equal(own.StartUT, h.StartUT);
            Assert.Equal(own.EndUT, h.EndUT);
            Assert.Equal(own.IsDebris, h.IsDebris);
            Assert.Equal((own.ChainId ?? "", own.ChainBranch), (h.ChainId ?? "", h.ChainBranch));
            Assert.Equal(own.ChainIndex, h.ChainIndex);
            Assert.Equal((own.ParentBranchPointId ?? "", own.ChildBranchPointId ?? ""), (h.ParentBranchPointId ?? "", h.ChildBranchPointId ?? ""));
            Assert.Equal(!string.IsNullOrEmpty(own.ParentAnchorRecordingId), h.ParentAnchored);
            Assert.Equal(own.TerminalStateValue, h.TerminalStateValue);
            Assert.Equal(own.QuietDestroyedEnd, h.QuietDestroyedEnd);
            Assert.Equal(linkedOldTip, h.EndIsLinkedOldTip);
            Assert.Equal(own.TerrainHeightAtEnd, h.TerrainHeightAtEnd);
            Assert.Equal(own.EndpointPhase, h.EndpointPhase);
            Assert.Equal(own.EndpointBodyName ?? "", h.EndpointBodyName ?? "");
            AssertSame(own.TerminalPosition, h.TerminalPosition);
            AssertSame(own.SurfacePos, h.SurfacePos);
            // Shared only for a flight that may leave a ship in space: without an ending, the last piece alone.
            bool inSpace = own.TerminalStateValue.HasValue
                ? own.TerminalStateValue == TerminalState.Orbiting || own.TerminalStateValue == TerminalState.SubOrbital
                : sharedFrom == null || !StandWindowQuery.GoesOnInItsMission(own, sharedFrom);
            Assert.Equal(inSpace ? own.TerminalOrbitBody ?? "" : "", h.TerminalOrbitBody ?? "");
            if (string.IsNullOrEmpty(h.TerminalOrbitBody))
                return;
            Assert.Equal(new[] { own.TerminalOrbitSemiMajorAxis, own.TerminalOrbitEccentricity, own.TerminalOrbitInclination,
                    own.TerminalOrbitLAN, own.TerminalOrbitArgumentOfPeriapsis, own.TerminalOrbitMeanAnomalyAtEpoch, own.TerminalOrbitEpoch },
                new[] { h.TerminalOrbitSemiMajorAxis, h.TerminalOrbitEccentricity, h.TerminalOrbitInclination,
                    h.TerminalOrbitLAN, h.TerminalOrbitArgumentOfPeriapsis, h.TerminalOrbitMeanAnomalyAtEpoch, h.TerminalOrbitEpoch });
        }

        private static void AssertSame(SurfacePosition? own, SurfacePosition? read)
        {
            Assert.Equal(own.HasValue, read.HasValue);
            if (!own.HasValue)
                return;
            SurfacePosition a = own.Value, b = read.Value;
            Assert.Equal(a.body, b.body);
            Assert.Equal(new[] { a.latitude, a.longitude, a.altitude, a.rotation.x, a.rotation.y, a.rotation.z, a.rotation.w },
                new[] { b.latitude, b.longitude, b.altitude, b.rotation.x, b.rotation.y, b.rotation.z, b.rotation.w });
            Assert.Equal(a.HasRecordedRotation, b.HasRecordedRotation);
            Assert.Equal(a.situation, b.situation);
        }

        [Fact]
        public void TheOwnersNameWins_OverTheRecordedOne()
        {
            Standing standing = StandingOf("a", "b", "c");
            standing.VesselNames["a"] = "Duna One";
            standing.VesselNames["b"] = "";
            standing.VesselNames["c"] = new string('x', 5000);
            List<RivalFlightHeader> headers;
            string reason;
            Assert.True(Read(Bytes(FileOf(Rec("a"), Rec("b"), Rec("c"))), standing, out headers, out reason));
            Assert.Equal(new[] { "Duna One", "Ship b", new string('x', RaceText.MaxVesselNameLength) },
                headers.Select(h => h.VesselName));
        }

        [Fact]
        public void AFlightFlownOnFrom_SaysSo_ByEitherLink()
        {
            // The next piece of its chain.
            Recording first = Rec("first"), next = Rec("next", 20, 30);
            first.ChainId = next.ChainId = "c";
            first.ChainIndex = 0;
            next.ChainIndex = 1;
            // The same ship from where it ended, and a ship taken over in the Tracking Station.
            Recording parked = Rec("parked"), resumed = Rec("resumed", 50, 60), left = Rec("left"), taken = Rec("taken", 70, 80);
            parked.ChildBranchPointId = resumed.ParentBranchPointId = "bp1";
            left.ChildBranchPointId = taken.ParentBranchPointId = "bp2";
            taken.VesselPersistentId = 8;
            taken.SwitchSegmentSessionId = "s";
            // A stage that came off is no going on.
            Recording ship = Rec("ship"), stage = Rec("stage", 15, 18);
            ship.ChildBranchPointId = stage.ParentBranchPointId = "bp3";
            stage.VesselPersistentId = 9;
            Recording[] all = { first, next, parked, resumed, left, taken, ship, stage };

            Assert.Equal("first parked left", LinkedOldTips(FileOf(all), all));
            // The flight that goes on is of a newer Parsek or does not read: it still went on.
            ConfigNode file = FileOf(all);
            NodeOf(file, "next").SetValue("recordingFormatVersion", "99");
            NodeOf(file, "resumed").SetValue("recordingSchemaGeneration", "99");
            NodeOf(file, "taken").SetValue("explicitEndUT", "NaN");
            Assert.Equal("first parked left", LinkedOldTips(file, all));
            // Rows of the split rules before 4 are never one.
            foreach (Recording rec in all)
                rec.SplitRuleVersion = 3;
            Assert.Equal("", LinkedOldTips(FileOf(all), all));
        }

        private static string LinkedOldTips(ConfigNode file, Recording[] all)
        {
            List<RivalFlightHeader> headers;
            string reason;
            Assert.True(Read(Bytes(file), StandingOf(all.Select(r => r.RecordingId).ToArray()), out headers, out reason), reason);
            return string.Join(" ", headers.Where(h => h.EndIsLinkedOldTip).Select(h => h.RecordingId));
        }

        // ------------------------------------------------------------------ one flight refused

        [Fact]
        public void ANewerFormat_CostsItsOwnFlight_TheRootToo()
        {
            ConfigNode file = FileOf(Rec("root"), Rec("b"), Rec("c"), Rec("d"));
            NodeOf(file, "root").SetValue("recordingFormatVersion", "99");
            Standing standing = StandingOf("root", "b", "c", "d");
            standing.Recordings[1].SchemaGeneration = 99;
            standing.Recordings[2].FormatVersion = 0;
            Assert.Equal("root:newer-format b:newer-format c:older-format d:ok", Outcome(file, standing));
            Assert.Contains(logLines, l => l.Contains("unplayable=3") && l.Contains("refused=root:newer-format b:newer-format c:older-format"));
        }

        [Theory]
        [InlineData("explicitStartUT", "NaN", "bad-number")]
        [InlineData("explicitEndUT", "Infinity", "bad-number")]
        [InlineData("explicitEndUT", "1e999", "bad-number")]
        [InlineData("explicitEndUT", "1e30", "bad-number")]
        [InlineData("explicitEndUT", "soon", "bad-number")]
        [InlineData("explicitEndUT", null, "bad-number")]
        [InlineData("explicitEndUT", "9", "bad-time")]
        [InlineData("terrainHeightAtEnd", "-Infinity", "bad-number")]
        [InlineData("endpointBodyName", "Sarnus", "missing-body")]
        [InlineData("tOrbBody", "Sarnus", "missing-body")]
        [InlineData("tOrbLan", "NaN", "bad-number")]
        [InlineData("tOrbSma", null, "bad-number")]
        [InlineData("tOrbSma", "0", "bad-orbit")]
        [InlineData("tOrbSma", "-700000", "bad-orbit")]
        [InlineData("tOrbEcc", "-3", "bad-orbit")]
        [InlineData("tOrbEcc", "1", "bad-orbit")]
        [InlineData("tOrbMna", "1e12", "bad-orbit")]
        [InlineData("tOrbLan", "1e17", "bad-orbit")]
        [InlineData("tOrbArgPe", "-1e17", "bad-orbit")]
        [InlineData("TERMINAL_POSITION/lat", "NaN", "bad-number")]
        [InlineData("TERMINAL_POSITION/rotW", "Infinity", "bad-number")]
        [InlineData("TERMINAL_POSITION/body", "Sarnus", "missing-body")]
        [InlineData("SURFACE_POSITION/alt", null, "bad-number")]
        [InlineData("SURFACE_POSITION/body", null, "missing-body")]
        public void AValueThatCannotBeUsed_CostsItsOwnFlight(string key, string value, string reason)
        {
            Recording bad = Rec("bad");
            bad.EndpointBodyName = bad.TerminalOrbitBody = "Kerbin";
            bad.TerminalOrbitSemiMajorAxis = 700000;
            bad.TerrainHeightAtEnd = 3;
            bad.TerminalPosition = bad.SurfacePos = new SurfacePosition { body = "Kerbin", rotation = new Quaternion(0f, 0f, 0f, 1f) };
            ConfigNode file = FileOf(bad, Rec("good"));
            Assert.Equal("bad:ok good:ok", Outcome(file, StandingOf("bad", "good")));

            string[] path = key.Split('/');
            ConfigNode node = NodeOf(file, "bad");
            if (path.Length == 2)
                node = node.GetNode(path[0]);
            Assert.True(node.HasValue(path.Last()));
            node.RemoveValues(path.Last());
            if (value != null)
                node.AddValue(path.Last(), value);
            Assert.Equal("bad:" + reason + " good:ok", Outcome(file, StandingOf("bad", "good")));
        }

        [Fact]
        public void AFlightMissingOrTwice_AndOnesTheStandingDoesNotList()
        {
            ConfigNode file = FileOf(Rec("a"), Rec("b"), Rec("c"));
            ConfigNode tree = file.GetNode("RECORDING_TREE");
            NodeOf(file, "c").CopyTo(tree.AddNode("RECORDING"));
            foreach (string id in new[] { "NUL", "..", "con", "a.", "" })
                tree.AddNode("RECORDING").AddValue("recordingId", id);
            Assert.Equal("a:ok b:ok gone:not-in-tree c:duplicate", Outcome(file, StandingOf("a", "b", "gone", "c")));
            Assert.Contains(logLines, l => l.Contains("withoutRow=5"));
        }

        [Theory]
        [InlineData("NUL")]
        [InlineData("com1")]
        [InlineData("..")]
        [InlineData("../../own")]
        [InlineData("C:x")]
        [InlineData("a.")]
        [InlineData("a ")]
        public void AnIdThatMayNotNameAFile_IsRefused_WhateverTheStandingLet(string id)
        {
            Assert.Equal(id + ":unsafe-id good:ok", Outcome(FileOf(Rec("good"), Rec(id)), StandingOf(id, "good")));
        }

        // What stock's solvers take is StockOrbitLimitsTests; here, that an open orbit is asked from the end on.
        [Fact]
        public void AnOpenOrbit_IsJudgedFromTheEndOfTheFlight()
        {
            Recording flyby = Rec("flyby", 0, 1e6);
            flyby.TerminalOrbitBody = "Kerbin";
            flyby.TerminalOrbitEccentricity = 1.5;
            flyby.TerminalOrbitSemiMajorAxis = -1.0;
            flyby.TerminalOrbitEpoch = 1e6;
            Assert.Equal("flyby:ok", Outcome(FileOf(flyby), StandingOf("flyby")));
            flyby.TerminalOrbitEpoch = 2e6;
            Assert.Equal("flyby:bad-orbit", Outcome(FileOf(flyby), StandingOf("flyby")));
        }

        [Fact]
        public void AFlightWithAKeyManyTimes_IsRefusedInTime()
        {
            ConfigNode file = FileOf(Rec("a"), Rec("b"), Rec("c"));
            NodeOf(file, "a").values.listCapacitySteps = 200000;
            for (int i = 0; i < 100000; i++)
                NodeOf(file, "a").AddValue("vesselName", "x");
            for (int i = 0; i < 100000; i++)
                NodeOf(file, "a").AddValue("treeId", "t1");
            NodeOf(file, "b").AddNode("SURFACE_POSITION");
            NodeOf(file, "b").AddNode("SURFACE_POSITION");
            byte[] bytes = Bytes(file);
            Stopwatch clock = Stopwatch.StartNew();
            List<RivalFlightHeader> headers;
            string reason;
            Assert.True(Read(bytes, StandingOf("a", "b", "c"), out headers, out reason), reason);
            Assert.Equal("a:unreadable b:unreadable c:ok", Outcome(headers));
            Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
        }

        [Fact]
        public void ALongText_AndANodeInAKeysPlace_CostTheirOwnFlight_AndAreNotLogged()
        {
            ConfigNode file = FileOf(Rec("body"), Rec("chain"), Rec("node"), Rec("inner"), Rec("good"));
            string text = new string('q', RivalFlightLoader.MaxValueLength + 1);
            NodeOf(file, "body").SetValue("endpointBodyName", text, true);
            NodeOf(file, "chain").SetValue("chainId", text, true);
            NodeOf(file, "node").RemoveValues("chainId");
            NodeOf(file, "node").AddNode("chainId");
            NodeOf(file, "inner").AddNode("SURFACE_POSITION").AddNode("lat");
            NodeOf(file, "good").SetValue("chainId", text.Substring(1), true);
            Assert.Equal("body:unreadable chain:unreadable node:unreadable inner:unreadable good:ok",
                Outcome(file, StandingOf("body", "chain", "node", "inner", "good")));
            Assert.DoesNotContain(logLines, l => l.Contains(text));
        }

        [Fact]
        public void WhatIsNotShared_IsNotRead()
        {
            ConfigNode file = FileOf(Rec("a"));
            ConfigNode tree = file.GetNode("RECORDING_TREE");
            tree.AddValue("activeRecordingId", "a");
            tree.SetValue("rootRecordingId", "gone");
            // Each of these makes the save's reader drop the recording or note something down.
            NodeOf(file, "a").AddValue("mergeState", "NoSuchState");
            NodeOf(file, "a").AddValue("spawnedPid", "7");
            NodeOf(file, "a").SetValue("vesselName", "#autoLOC_1");
            Assert.Equal("a:ok", Outcome(file, StandingOf("a")));
            Assert.DoesNotContain(logLines, l => l.Contains("autoLOC"));
        }

        [Fact]
        public void BranchPointsInARing_AreNoTrouble()
        {
            Recording a = Rec("a"), b = Rec("b");
            a.TerminalStateValue = b.TerminalStateValue = null;
            a.ParentBranchPointId = a.ChildBranchPointId = b.ParentBranchPointId = b.ChildBranchPointId = "ring";
            a.ParentAnchorRecordingId = "b";
            b.ParentAnchorRecordingId = "a";
            ConfigNode file = FileOf(a, b);
            ConfigNode point = file.GetNode("RECORDING_TREE").AddNode("BRANCH_POINT");
            foreach (string key in new[] { "id=ring", "ut=NaN", "type=99", "parentId=a", "parentId=b", "childId=a", "childId=b" })
                point.AddValue(key.Split('=')[0], key.Split('=')[1]);
            Assert.Equal("a:ok b:ok", Outcome(file, StandingOf("a", "b")));
        }

        // ------------------------------------------------------------------ the file as a whole

        [Fact]
        public void AFileOfNoUse_IsRefusedWhole_AndEveryFlightSaysWhy()
        {
            ConfigNode good = FileOf(Rec("a"), Rec("b"));
            byte[] bytes = Bytes(good);
            Refused(null, "unreadable");
            Refused(new byte[0], "unreadable");
            Refused(bytes.Take(bytes.Length / 2).ToArray(), "unreadable");
            Refused(new byte[StandingCodec.MaxBytes + 1], "too-large");
            Refused(Encoding.UTF8.GetBytes("STANDING\n{\n}\n"), "unreadable");
            Refused(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("N\n{\n", 5000).ToArray())), "unreadable");

            ConfigNode tree = good.GetNode("RECORDING_TREE");
            tree.SetValue("treeFormatVersion", "99");
            Refused(Bytes(good), "newer-format");
            tree.SetValue("treeFormatVersion", "0");
            tree.SetValue("recordingSchemaGeneration", "99");
            Refused(Bytes(good), "newer-format");
            tree.RemoveValues("recordingSchemaGeneration");
            Refused(Bytes(good), "older-format");
            tree.AddValue("recordingSchemaGeneration", RecordingSchema.CurrentRecordingSchemaGeneration);
            tree.SetValue("id", "t2");
            Refused(Bytes(good), "wrong-tree");
        }

        private static void Refused(byte[] file, string expected)
        {
            List<RivalFlightHeader> headers;
            string reason;
            Assert.False(Read(file, StandingOf("a", "b"), out headers, out reason));
            Assert.Equal(expected, reason);
            Assert.Equal("a:" + expected + " b:" + expected, Outcome(headers));
            Assert.Equal(20, headers[0].EndUT);
        }

        // ------------------------------------------------------------------ whole careers

        [Fact]
        public void EveryCommittedCareer_ReadsBackAsTheOwnRecordings()
        {
            int flights = 0, linked = 0, anchored = 0, backwards = 0;
            double slowestMs = 0;
            var off = new List<string>();
            foreach (string save in FixtureCorpus.FixturesWithTrees())
            {
                RecordingStore.ResetForTesting();
                EffectiveState.ResetCachesForTesting();
                // A save made in flight holds the mission being flown a second time, which a load puts in the
                // place of the first.
                foreach (RecordingTree tree in FixtureCorpus.HarnessScenarioNode(save).GetNodes("RECORDING_TREE")
                    .Where(n => n.GetValue("isActive") != "True").Select(RecordingTree.Load))
                {
                    RecordingStore.AddCommittedTreeInternal(tree);
                    foreach (Recording rec in tree.Recordings.Values)
                    {
                        // Flights older than the content hashes; a race save has none.
                        rec.PrecHash = rec.PrecHash ?? Hash;
                        RecordingStore.AddCommittedInternal(rec);
                    }
                }
                PublicState state = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, () => null, () => false).Snapshot(null).Shared;
                var standing = new Standing { PlayerId = "ana" };
                foreach (PublicRecording rec in state.Recordings)
                {
                    StandingRecording row = Row(rec.Id, rec.TreeId);
                    row.FormatVersion = rec.Format;
                    row.SchemaGeneration = rec.Generation;
                    standing.Recordings.Add(row);
                }
                int committed = RecordingStore.CommittedRecordings.Count;
                foreach (PublicTree tree in state.Trees)
                {
                    List<RivalFlightHeader> headers;
                    string reason;
                    Stopwatch clock = Stopwatch.StartNew();
                    Assert.True(RivalFlightLoader.TryReadHeaders(tree.Bytes, standing, new StandingTree { Id = tree.Id },
                        RivalFlightFlattenTests.Body, out headers, out reason), save + " " + reason);
                    slowestMs = Math.Max(slowestMs, clock.Elapsed.TotalMilliseconds);
                    foreach (RivalFlightHeader header in headers)
                    {
                        flights++;
                        Recording own = RecordingStore.CommittedRecordings.First(r => r.RecordingId == header.RecordingId);
                        // One save stores a recording's end before its start. The export writes the span its
                        // points cover, and no points are loaded here.
                        if (header.UnplayableReason == "bad-time" && own.ExplicitEndUT < own.ExplicitStartUT)
                        {
                            backwards++;
                            continue;
                        }
                        if (!header.Playable)
                        {
                            off.Add(save + " " + header.RecordingId + " " + header.UnplayableReason);
                            continue;
                        }
                        AssertSame(own, header, RecordingChainQueries.IsLinkedOldTip(own),
                            RecordingStore.CommittedTrees.First(t => t.Id == tree.Id));
                        linked += header.EndIsLinkedOldTip ? 1 : 0;
                        anchored += header.ParentAnchored ? 1 : 0;
                    }
                }
                Assert.Equal(committed, RecordingStore.CommittedRecordings.Count);
            }
            string counts = string.Format(CultureInfo.InvariantCulture, "flights={0} linked={1} anchored={2} slowestMs={3:F1} off={4}\n{5}",
                flights, linked, anchored, slowestMs, off.Count, string.Join("\n", off.Take(60).ToArray()));
            output.WriteLine(counts);
            Assert.True(off.Count == 0 && backwards <= 1 && flights > 300 && linked > 0 && anchored > 0, counts);
        }

        [Fact]
        public void TheLargestMission_AndAHostileOne_StayInsideTheirTime()
        {
            // Every flight without an ending, in one chain and at one branch point: the most work the
            // save's reader and the linked old tip can be given.
            Func<int, Recording[]> mission = count => Enumerable.Range(0, count).Select(i =>
            {
                Recording rec = Rec("r" + i.ToString("D5", CultureInfo.InvariantCulture), i, i + 1);
                rec.TerminalStateValue = i % 2 == 0 ? (TerminalState?)null : TerminalState.Destroyed;
                rec.VesselPersistentId = (uint)(i + 1);
                rec.ChainId = "c";
                rec.ChainIndex = i % 2;
                rec.ParentBranchPointId = rec.ChildBranchPointId = "bp";
                return rec;
            }).ToArray();
            foreach (int count in new[] { 100, 500, RivalFlightLoader.MaxTreeFlights })
            {
                Recording[] recs = mission(count);
                byte[] bytes = Bytes(FileOf(recs));
                Standing standing = StandingOf(recs.Select(r => r.RecordingId).ToArray());
                ParsekLog.TestSinkForTesting = line => { };
                List<RivalFlightHeader> headers;
                string reason;
                Read(bytes, standing, out headers, out reason);
                Stopwatch clock = Stopwatch.StartNew();
                Assert.True(Read(bytes, standing, out headers, out reason), reason);
                output.WriteLine(string.Format(CultureInfo.InvariantCulture, "flights={0} bytes={1} ms={2:F1}",
                    count, bytes.Length, clock.Elapsed.TotalMilliseconds));
                Assert.All(headers, h => Assert.True(h.Playable));
                Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
            }

            Recording[] tooMany = mission(RivalFlightLoader.MaxTreeFlights + 1);
            List<RivalFlightHeader> none;
            string refused;
            Assert.False(Read(Bytes(FileOf(tooMany)), StandingOf(tooMany.Select(r => r.RecordingId).ToArray()), out none, out refused));
            Assert.Equal("too-large", refused);
        }
    }
}
