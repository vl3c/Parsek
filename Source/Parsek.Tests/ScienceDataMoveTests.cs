using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The science data moves a recording carries (Recording.ScienceDataMoves): the
    /// SCIENCE_DATA node codec, the list operations and every carry the brief names (deep
    /// clone, optimizer split / merge, quickload trim, boring-tail clamp).
    /// </summary>
    [Collection("Sequential")]
    public class ScienceDataMoveTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppress;

        public ScienceDataMoveTests()
        {
            priorSuppress = ParsekLog.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = priorSuppress;
        }

        private static ScienceDataMove Move(double ut, string subject = "crewReport@KerbinSrfLandedLaunchPad",
            ScienceDataMoveSide side = ScienceDataMoveSide.Arrived,
            ScienceDataMoveCause cause = ScienceDataMoveCause.Moved, string part = "mk1pod.v2")
            => new ScienceDataMove
            {
                UT = ut, Side = side, Cause = cause, SubjectId = subject, PartName = part,
                PartPersistentId = 100000, ModuleIndex = 2,
            };

        private static TrajectoryPoint PointAt(double ut)
            => new TrajectoryPoint
            {
                ut = ut, altitude = 50000.0, bodyName = "Kerbin",
                rotation = Quaternion.identity, velocity = Vector3.zero,
            };

        private static Recording MakeRecording(string id, double startUT, double midUT, double endUT)
        {
            var rec = new Recording { RecordingId = id };
            rec.Points.Add(PointAt(startUT));
            rec.Points.Add(PointAt(midUT));
            rec.Points.Add(PointAt(endUT));
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = endUT,
                sampleRateHz = 1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
                frames = new List<TrajectoryPoint> { PointAt(startUT), PointAt(midUT), PointAt(endUT) },
            });
            return rec;
        }

        private static string Describe(ConfigNode node)
        {
            var parts = new List<string>();
            for (int i = 0; i < node.values.Count; i++)
                parts.Add(node.values[i].name + "=" + node.values[i].value);
            for (int i = 0; i < node.nodes.Count; i++)
                parts.Add("{" + node.nodes[i].name + ":" + Describe(node.nodes[i]) + "}");
            return string.Join("|", parts);
        }

        #region Codec

        [Fact]
        public void Codec_RoundTripsEveryFieldThroughTheRecordingNode()
        {
            var rec = new Recording
            {
                RecordingId = "sd-roundtrip",
                ScienceDataMoves = new List<ScienceDataMove>
                {
                    new ScienceDataMove
                    {
                        UT = 17000.123456789, Side = ScienceDataMoveSide.Left, Cause = ScienceDataMoveCause.Moved,
                        PartPersistentId = 4123456789u, PartName = "sensorThermometer", ModuleIndex = 3,
                        SubjectId = "temperatureScan@KerbinFlyingLowShores",
                        CounterpartPartName = "kerbalEVA", CounterpartKerbal = "Jebediah Kerman",
                        CounterpartVesselName = "Other Ship", CounterpartRecordingId = "rec-eva",
                        CounterpartPartPersistentId = 3123456789u,
                    },
                    new ScienceDataMove
                    {
                        UT = 17010.5, Side = ScienceDataMoveSide.Arrived, Cause = ScienceDataMoveCause.RunIntoHolder,
                        PartPersistentId = 1, PartName = "mk1pod.v2", ModuleIndex = 0, HolderKerbal = null,
                        SubjectId = "temperatureScan@KerbinInSpaceHigh", CounterpartPartName = "sensorThermometer",
                    },
                },
            };
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            Assert.NotNull(node.GetNode(ScienceDataMoveCodec.NodeName));

            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);

            Assert.Equal(2, loaded.ScienceDataMoves.Count);
            ScienceDataMove a = loaded.ScienceDataMoves[0];
            Assert.Equal(17000.123456789, a.UT);
            Assert.Equal(ScienceDataMoveSide.Left, a.Side);
            Assert.Equal(ScienceDataMoveCause.Moved, a.Cause);
            Assert.Equal(4123456789u, a.PartPersistentId);
            Assert.Equal("sensorThermometer", a.PartName);
            Assert.Equal(3, a.ModuleIndex);
            Assert.Null(a.HolderKerbal);
            Assert.Equal("temperatureScan@KerbinFlyingLowShores", a.SubjectId);
            Assert.Equal("kerbalEVA", a.CounterpartPartName);
            Assert.Equal("Jebediah Kerman", a.CounterpartKerbal);
            Assert.Equal("Other Ship", a.CounterpartVesselName);
            Assert.Equal("rec-eva", a.CounterpartRecordingId);
            Assert.Equal(3123456789u, a.CounterpartPartPersistentId);
            ScienceDataMove b = loaded.ScienceDataMoves[1];
            Assert.Equal(0u, b.CounterpartPartPersistentId);
            Assert.Equal(ScienceDataMoveCause.RunIntoHolder, b.Cause);
            Assert.Equal("sensorThermometer", b.CounterpartPartName);
            Assert.Null(b.CounterpartKerbal);
            Assert.Null(b.CounterpartVesselName);
            Assert.Null(b.CounterpartRecordingId);
        }

        [Fact]
        public void Codec_WritesOptionalKeysOnlyWhenSet_AndNamesNotNumbers()
        {
            var n = new ConfigNode(ScienceDataMoveCodec.MoveNodeName);
            ScienceDataMoveCodec.WriteMove(n, Move(10));
            Assert.Equal("ut=10|side=Arrived|cause=Moved|pid=100000|part=mk1pod.v2|midx=2|" +
                         "subject=crewReport@KerbinSrfLandedLaunchPad", Describe(n));
        }

        [Fact]
        public void Codec_IsInvariantUnderACommaCulture()
        {
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var n = new ConfigNode(ScienceDataMoveCodec.MoveNodeName);
                ScienceDataMoveCodec.WriteMove(n, Move(1234.5));
                Assert.Equal("1234.5", n.GetValue("ut"));
                Assert.True(ScienceDataMoveCodec.TryReadMove(n, out ScienceDataMove back));
                Assert.Equal(1234.5, back.UT);

                string log = ScienceHoldingsTracker.FormatMoveLog("rec-1", Move(1234.5));
                Assert.Contains("ut=1234.50", log);
                Assert.Contains("cause=Moved", log);
                Assert.Contains("subject='crewReport@KerbinSrfLandedLaunchPad'", log);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Theory]
        [InlineData("ut", "abc")]
        [InlineData("ut", "NaN")]
        [InlineData("ut", "Infinity")]
        [InlineData("side", "Sideways")]
        [InlineData("side", "1")]
        [InlineData("cause", "Teleported")]
        [InlineData("cause", "3")]
        [InlineData("cause", "-1")]
        [InlineData("subject", "")]
        public void TryReadMove_RejectsAMalformedMove(string key, string value)
        {
            var n = new ConfigNode(ScienceDataMoveCodec.MoveNodeName);
            ScienceDataMoveCodec.WriteMove(n, Move(10));
            n.SetValue(key, value);
            Assert.False(ScienceDataMoveCodec.TryReadMove(n, out ScienceDataMove m));
            Assert.Null(m);
        }

        [Fact]
        public void TryReadMove_MissingPidAndModule_ReadAsZeroAndMinusOne()
        {
            var n = new ConfigNode(ScienceDataMoveCodec.MoveNodeName);
            n.AddValue("ut", "5");
            n.AddValue("side", "Left");
            n.AddValue("cause", "Discarded");
            n.AddValue("subject", "mysteryGoo@KerbinInSpaceLow");
            Assert.True(ScienceDataMoveCodec.TryReadMove(n, out ScienceDataMove m));
            Assert.Equal(0u, m.PartPersistentId);
            Assert.Equal(-1, m.ModuleIndex);
            Assert.Null(m.PartName);
        }

        [Fact]
        public void Deserialize_HoldsUnreadableMovesVerbatimWithOneWarn()
        {
            var recNode = new ConfigNode("RECORDING");
            ConfigNode node = recNode.AddNode(ScienceDataMoveCodec.NodeName);
            ScienceDataMoveCodec.WriteMove(node.AddNode(ScienceDataMoveCodec.MoveNodeName), Move(10));
            node.AddNode(ScienceDataMoveCodec.MoveNodeName).AddValue("ut", "garbage");
            ConfigNode noSubject = node.AddNode(ScienceDataMoveCodec.MoveNodeName);
            ScienceDataMoveCodec.WriteMove(noSubject, Move(20));
            noSubject.RemoveValue("subject");
            ScienceDataMoveCodec.WriteMove(node.AddNode(ScienceDataMoveCodec.MoveNodeName), Move(30));

            List<ScienceDataMove> loaded = ScienceDataMoveCodec.Deserialize(recNode, "rec-bad");

            Assert.Equal(4, loaded.Count);
            Assert.Equal(new[] { false, true, true, false }, loaded.Select(m => m.IsRaw));
            Assert.Equal(double.NegativeInfinity, loaded[1].UT);
            Assert.Equal(20, loaded[2].UT);
            string warn = Assert.Single(logLines, l => l.Contains("[ScienceData]") && l.Contains("[WARN]"));
            Assert.Contains("rec-bad", warn);
            Assert.Contains("holding 2 unreadable MOVE node(s) of 4 in SCIENCE_DATA verbatim", warn);
        }

        private static ConfigNode FutureMoveNode(string ut)
        {
            // A move a later build wrote: a cause this build does not know and a key it never read.
            var n = new ConfigNode(ScienceDataMoveCodec.MoveNodeName);
            n.AddValue("ut", ut);
            n.AddValue("side", "Left");
            n.AddValue("cause", "SomeFutureCause");
            n.AddValue("pid", "100000");
            n.AddValue("subject", "crewReport@MunInSpaceLow");
            n.AddValue("futureKey", "kept as written");
            ConfigNode child = n.AddNode("FUTURE_CHILD");
            child.AddValue("x", "1");
            return n;
        }

        [Fact]
        public void AMoveWithAFutureCause_SurvivesLoadAndSaveByteEqual()
        {
            var original = new ConfigNode("RECORDING");
            ConfigNode node = original.AddNode(ScienceDataMoveCodec.NodeName);
            ScienceDataMoveCodec.WriteMove(node.AddNode(ScienceDataMoveCodec.MoveNodeName), Move(10));
            node.AddNode(FutureMoveNode("15.25"));
            ScienceDataMoveCodec.WriteMove(node.AddNode(ScienceDataMoveCodec.MoveNodeName), Move(30));

            List<ScienceDataMove> loaded = ScienceDataMoveCodec.Deserialize(original, "rec-future");
            Assert.True(loaded[1].IsRaw);
            Assert.Equal(15.25, loaded[1].UT);
            var written = new ConfigNode("RECORDING");
            ScienceDataMoveCodec.Serialize(written, loaded);

            Assert.Equal(original.ToString(), written.ToString());
        }

        [Fact]
        public void AMoveWithAFutureCause_SurvivesTheWholeRecordingCodec()
        {
            var first = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(first, new Recording
            {
                RecordingId = "rec-future",
                ScienceDataMoves = new List<ScienceDataMove> { Move(10) },
            });
            first.GetNode(ScienceDataMoveCodec.NodeName).AddNode(FutureMoveNode("12"));
            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(first, loaded);
            var second = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(second, loaded);

            Assert.Equal(first.GetNode(ScienceDataMoveCodec.NodeName).ToString(),
                second.GetNode(ScienceDataMoveCodec.NodeName).ToString());
        }

        [Fact]
        public void HeldRawMoves_AreCopiedDeeply_SplitByTheirUt_AndNeverMovedByATrim()
        {
            ScienceDataMove early = ScienceDataMoveCodec.HoldRaw(FutureMoveNode("not a number"));
            ScienceDataMove late = ScienceDataMoveCodec.HoldRaw(FutureMoveNode("50"));
            var list = new List<ScienceDataMove> { early, Move(20), late };

            List<ScienceDataMove> copy = ScienceDataMoveList.Copy(list);
            Assert.NotSame(late.Raw, copy[2].Raw);
            copy[2].Raw.SetValue("futureKey", "changed");
            Assert.Equal("kept as written", late.Raw.GetValue("futureKey"));

            // A clamp leaves a held node's ut alone (it is written back verbatim).
            Assert.False(ScienceDataMoveList.ClampPastUT(new List<ScienceDataMove> { late }, 40));
            Assert.Equal(50, late.UT);

            // A split puts a held node on the half its ut falls in, an unreadable ut on the first.
            List<ScienceDataMove> first = ScienceDataMoveList.Copy(list);
            List<ScienceDataMove> second = ScienceDataMoveList.SplitAtUT(ref first, 40);
            Assert.Equal(new[] { true, false }, first.Select(m => m.IsRaw));
            Assert.True(Assert.Single(second).IsRaw);
            Assert.Equal("50", second[0].Raw.GetValue("ut"));

            // A merge keeps them; a quickload trim keeps the one with no ut.
            List<ScienceDataMove> merged = ScienceDataMoveList.Concat(first, second);
            Assert.Equal(2, merged.Count(m => m.IsRaw));
            Assert.True(ScienceDataMoveList.TrimPastUT(merged, 30));
            Assert.Equal(new[] { true, false }, merged.Select(m => m.IsRaw));
        }

        [Fact]
        public void Deserialize_AbsentNode_IsNull_AndAnOldRecordingLoadsWithNone()
        {
            Assert.Null(ScienceDataMoveCodec.Deserialize(new ConfigNode("RECORDING"), "rec"));
            Assert.Null(ScienceDataMoveCodec.Deserialize(null, "rec"));
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, new Recording { RecordingId = "plain" });
            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);
            Assert.Null(loaded.ScienceDataMoves);
        }

        [Fact]
        public void EmptyOrNullList_WritesNoNode_AndTheNodeStaysByteIdentical()
        {
            var withNull = new Recording { RecordingId = "same-id", VesselName = "Kerbal X" };
            var withEmpty = new Recording
            {
                RecordingId = "same-id", VesselName = "Kerbal X",
                ScienceDataMoves = new List<ScienceDataMove>(),
            };
            var nullNode = new ConfigNode("RECORDING");
            var emptyNode = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(nullNode, withNull);
            RecordingTreeRecordCodec.SaveRecordingInto(emptyNode, withEmpty);

            Assert.Null(nullNode.GetNode(ScienceDataMoveCodec.NodeName));
            Assert.Null(emptyNode.GetNode(ScienceDataMoveCodec.NodeName));
            Assert.Equal(Describe(nullNode), Describe(emptyNode));
        }

        [Fact]
        public void RecordingBuilder_WritesMovesThroughTheProductionCodec()
        {
            ConfigNode node = new RecordingBuilder("Kerbal X")
                .AddScienceDataMove(30, ScienceDataMoveSide.Left, ScienceDataMoveCause.Transmitted,
                    "crewReport@KerbinInSpaceLow", "mk1pod.v2")
                .AddScienceDataMove(10, ScienceDataMoveSide.Arrived, ScienceDataMoveCause.Moved,
                    "mysteryGoo@KerbinSrfLandedLaunchPad", "mk1pod.v2", counterpartPartName: "GooExperiment")
                .BuildV3Metadata();
            List<ScienceDataMove> loaded = ScienceDataMoveCodec.Deserialize(node, "builder");
            Assert.Equal(new double[] { 10, 30 }, loaded.Select(m => m.UT));
            Assert.Equal("GooExperiment", loaded[0].CounterpartPartName);

            ConfigNode bare = new RecordingBuilder("Kerbal X").Build();
            Assert.Null(bare.GetNode(ScienceDataMoveCodec.NodeName));
        }

        #endregion

        #region List operations

        [Fact]
        public void TryInsertByUT_KeepsUtOrderAndInsertionOrderOnTies()
        {
            List<ScienceDataMove> list = null;
            ScienceDataMove a = Move(20), b = Move(10), c = Move(20, "mysteryGoo@KerbinSrfLandedLaunchPad");
            Assert.True(ScienceDataMoveList.TryInsertByUT(ref list, a));
            Assert.True(ScienceDataMoveList.TryInsertByUT(ref list, b));
            Assert.True(ScienceDataMoveList.TryInsertByUT(ref list, c));
            Assert.Equal(new[] { b, a, c }, list);
            Assert.False(ScienceDataMoveList.TryInsertByUT(ref list, null));
        }

        [Fact]
        public void TryInsertByUT_AtTheCap_RefusesAndLeavesTheList()
        {
            var list = new List<ScienceDataMove> { Move(1), Move(2) };
            Assert.False(ScienceDataMoveList.TryInsertByUT(ref list, Move(3), cap: 2));
            Assert.Equal(2, list.Count);
        }

        [Fact]
        public void Copy_IsDeep_AndEmptyIsNull()
        {
            Assert.Null(ScienceDataMoveList.Copy(null));
            Assert.Null(ScienceDataMoveList.Copy(new List<ScienceDataMove>()));
            var source = new List<ScienceDataMove> { Move(5) };
            List<ScienceDataMove> copy = ScienceDataMoveList.Copy(source);
            Assert.NotSame(source[0], copy[0]);
            copy[0].SubjectId = "changed";
            Assert.Equal("crewReport@KerbinSrfLandedLaunchPad", source[0].SubjectId);
        }

        [Fact]
        public void SplitAtUT_MovesRecordsAtOrAfterTheCut_EmptySidesNull()
        {
            ScienceDataMove before = Move(10), atCut = Move(34), after = Move(50);
            var list = new List<ScienceDataMove> { before, atCut, after };
            List<ScienceDataMove> tail = ScienceDataMoveList.SplitAtUT(ref list, 34);
            Assert.Equal(new[] { before }, list);
            Assert.Equal(new[] { atCut, after }, tail);

            var early = new List<ScienceDataMove> { Move(1) };
            Assert.Null(ScienceDataMoveList.SplitAtUT(ref early, 34));
            Assert.Single(early);
            var late = new List<ScienceDataMove> { Move(40) };
            Assert.Single(ScienceDataMoveList.SplitAtUT(ref late, 34));
            Assert.Null(late);
        }

        [Fact]
        public void Concat_MergesInUtOrder_TargetFirstOnTies()
        {
            ScienceDataMove t1 = Move(10), t2 = Move(30), a1 = Move(20), a2 = Move(30);
            List<ScienceDataMove> merged = ScienceDataMoveList.Concat(
                new List<ScienceDataMove> { t1, t2 }, new List<ScienceDataMove> { a1, a2 });
            Assert.Equal(new[] { t1, a1, t2, a2 }, merged);
            Assert.Null(ScienceDataMoveList.Concat(null, new List<ScienceDataMove>()));
        }

        [Fact]
        public void TrimPastUT_DropsLaterMoves()
        {
            ScienceDataMove early = Move(10), atCut = Move(20);
            var list = new List<ScienceDataMove> { early, atCut, Move(25) };
            Assert.True(ScienceDataMoveList.TrimPastUT(list, 20));
            Assert.Equal(new[] { early, atCut }, list);
            Assert.False(ScienceDataMoveList.TrimPastUT(list, 20));
        }

        [Fact]
        public void ClampPastUT_MovesLaterMovesOntoTheNewEndAsCopies()
        {
            ScienceDataMove early = Move(10), late = Move(40);
            var list = new List<ScienceDataMove> { early, late };
            Assert.True(ScienceDataMoveList.ClampPastUT(list, 30));
            Assert.Same(early, list[0]);
            Assert.NotSame(late, list[1]);
            Assert.Equal(30, list[1].UT);
            Assert.Equal(40, late.UT);
            Assert.Equal(late.SubjectId, list[1].SubjectId);
            Assert.False(ScienceDataMoveList.ClampPastUT(list, 30));
            Assert.False(ScienceDataMoveList.ClampPastUT(list, double.NaN));
        }

        #endregion

        #region Lifecycle carries

        [Fact]
        public void OptimizerSplitAtUT_GivesEachHalfItsMoves()
        {
            Recording rec = MakeRecording("sd-split", 8.0, 34.0, 53.0);
            ScienceDataMove before = Move(10), atCut = Move(34), after = Move(50);
            rec.ScienceDataMoves = new List<ScienceDataMove> { before, atCut, after };

            Recording tip = RecordingOptimizer.SplitAtUT(rec, 34.0);

            Assert.NotNull(tip);
            Assert.Equal(new[] { before }, rec.ScienceDataMoves);
            Assert.Equal(new[] { atCut, after }, tip.ScienceDataMoves);
        }

        [Fact]
        public void OptimizerMerge_ConcatenatesInUtOrder()
        {
            Recording target = MakeRecording("sd-merge-a", 10.0, 15.0, 20.0);
            Recording absorbed = MakeRecording("sd-merge-b", 20.0, 25.0, 30.0);
            ScienceDataMove t1 = Move(12), a1 = Move(25);
            target.ScienceDataMoves = new List<ScienceDataMove> { t1 };
            absorbed.ScienceDataMoves = new List<ScienceDataMove> { a1 };

            RecordingOptimizer.MergeInto(target, absorbed);

            Assert.Equal(new[] { t1, a1 }, target.ScienceDataMoves);
        }

        [Fact]
        public void QuickloadTrim_DropsMovesPastTheCutoff()
        {
            Recording rec = MakeRecording("sd-trim", 10.0, 20.0, 30.0);
            ScienceDataMove early = Move(12);
            rec.ScienceDataMoves = new List<ScienceDataMove> { early, Move(25) };

            Assert.True(ParsekScenario.TrimRecordingPastUT(rec, 20.0));

            Assert.Equal(new[] { early }, rec.ScienceDataMoves);
        }

        [Fact]
        public void DeepClone_CopiesEveryMoveIndependently()
        {
            var rec = new Recording
            {
                RecordingId = "sd-clone",
                ScienceDataMoves = new List<ScienceDataMove> { Move(10) },
            };
            Recording clone = Recording.DeepClone(rec);
            Assert.NotSame(rec.ScienceDataMoves, clone.ScienceDataMoves);
            Assert.NotSame(rec.ScienceDataMoves[0], clone.ScienceDataMoves[0]);
            clone.ScienceDataMoves[0].SubjectId = "x";
            clone.ScienceDataMoves.Clear();
            Assert.Single(rec.ScienceDataMoves);
            Assert.Equal("crewReport@KerbinSrfLandedLaunchPad", rec.ScienceDataMoves[0].SubjectId);
        }

        #endregion

        #region Spawn snapshot

        [Fact]
        public void SpawnUidRegeneration_RemapsEachScienceDataContainer_AndKeepsEveryOtherValue()
        {
            // ScienceData.container names the holder part's flightID (the uid in a snapshot); an
            // aborted send returns the data to the part whose flightID matches, so a spawn that
            // regenerates uids must carry the new one or the data is dropped.
            var v = new ConfigNode("VESSEL");
            ConfigNode pod = v.AddNode("PART");
            pod.AddValue("name", "mk1pod.v2");
            pod.AddValue("uid", "100");
            pod.AddValue("persistentId", "1");
            ConfigNode container = pod.AddNode("MODULE");
            container.AddValue("name", "ModuleScienceContainer");
            ConfigNode data = container.AddNode("ScienceData");
            data.AddValue("data", "8");
            data.AddValue("scienceValueRatio", "1");
            data.AddValue("subjectID", "crewReport@KerbinSrfLandedLaunchPad");
            data.AddValue("xmit", "1");
            data.AddValue("xmitBonus", "0");
            data.AddValue("title", "Crew Report from LaunchPad");
            data.AddValue("triggered", "False");
            data.AddValue("container", "100");
            data.AddValue("extraResultString", "");
            ConfigNode stranger = container.AddNode("ScienceData");
            stranger.AddValue("subjectID", "mysteryGoo@KerbinSrfLandedLaunchPad");
            stranger.AddValue("container", "555");
            ConfigNode noContainer = container.AddNode("ScienceData");
            noContainer.AddValue("subjectID", "temperatureScan@KerbinSrfLandedLaunchPad");

            uint nextUid = 900, nextPid = 50;
            var uidMap = new Dictionary<uint, uint>();
            VesselSnapshotOps.RegeneratePartIdentities(v, () => nextPid++, () => nextUid++, 7u, 8u, uidMap);
            Assert.Equal(900u, uidMap[100]);

            Assert.Equal(1, VesselSnapshotOps.RemapScienceDataContainerUids(v, uidMap));
            Assert.Equal("900", data.GetValue("container"));
            Assert.Equal("900", pod.GetValue("uid"));
            Assert.Equal("555", stranger.GetValue("container"));
            Assert.False(noContainer.HasValue("container"));
            // Every other ScienceData value is the snapshot's, verbatim.
            Assert.Equal("8", data.GetValue("data"));
            Assert.Equal("crewReport@KerbinSrfLandedLaunchPad", data.GetValue("subjectID"));
            Assert.Equal("Crew Report from LaunchPad", data.GetValue("title"));
            Assert.Equal("False", data.GetValue("triggered"));
            Assert.Equal("", data.GetValue("extraResultString"));
            Assert.Equal(9, data.values.Count);
            Assert.Equal(3, container.GetNodes("ScienceData").Length);

            Assert.Equal(0, VesselSnapshotOps.RemapScienceDataContainerUids(v, new Dictionary<uint, uint>()));
            Assert.Equal(0, VesselSnapshotOps.RemapScienceDataContainerUids(null, uidMap));
        }

        #endregion
    }
}
