using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Where a foreign lane's ghost stands on the map: the one provider slot on
    /// <see cref="GhostMapVessels"/> and the icon placement pass's use of it. An own ghost never
    /// asks the provider and pays no allocation; a foreign ghost nobody answers for keeps the
    /// refusal it always had.
    /// </summary>
    [Collection("Sequential")]
    public class ForeignGhostPoseTests : IDisposable
    {
        private const uint OwnPid = 910_001u;
        private const uint ForeignPid = 910_002u;
        private const double KerbinRadius = 600_000.0;
        private const double UT = 5_000.0;

        private readonly List<string> logLines = new List<string>();
        private readonly CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", KerbinRadius, 3.5316e12);

        public ForeignGhostPoseTests()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostMapVessels.Pids.Add(OwnPid);
            GhostMapVessels.RegisterForeignForTesting(ForeignPid, "rival-2", "rec-9");
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class FakeLane : IForeignGhostPose
        {
            internal ForeignGhostPose Answer;
            internal bool Answers = true;
            internal int Asked;
            internal GhostMapVesselOwner LastOwner;
            internal double LastUT;

            public bool TryGetPose(GhostMapVesselOwner owner, double ut, out ForeignGhostPose pose)
            {
                Asked++;
                LastOwner = owner;
                LastUT = ut;
                pose = Answer;
                return Answers;
            }

            internal string OffMap;

            public bool IsFilteredOut(GhostMapVesselOwner owner) => owner.LaneId == OffMap;
        }

        private FakeLane Lane(GhostIconPoseKind kind, double altitude = 0.0)
        {
            var lane = new FakeLane
            {
                Answer = new ForeignGhostPose
                {
                    Kind = kind,
                    Body = kerbin,
                    BodyRelative = new Vector3d(0.0, 0.0, KerbinRadius + altitude),
                    SampleUT = 123.0,
                },
            };
            GhostMapVessels.RegisterForeignPoseProvider(lane);
            return lane;
        }

        // ---- the provider's answer, through the record the pass builds ----

        /// <summary>
        /// The flight of a rival, phase by phase: the classifier's branch for a ghost with no
        /// recorded bounds (line, icon, terminal), the line rule, the lane's answer, the mode.
        /// </summary>
        [Theory]
        [InlineData("before start", false, false, "BeforeStart", 0.0, "Hidden", false)]
        [InlineData("on the pad", false, false, "Recorded", 75.0, "Placed", true)]
        [InlineData("in the air", false, false, "Recorded", 12_000.0, "Placed", true)]
        [InlineData("coast above the air, low point under the ground", true, true, "Recorded", 90_000.0, "Placed", true)]
        [InlineData("in orbit", true, false, "Tail", 100_000.0, "Conic", true)]
        [InlineData("landed", false, false, "Recorded", 0.0, "Placed", true)]
        [InlineData("ended off the conic", false, false, "PastEnd", 0.0, "Fallback", false)]
        public void TheLanesAnswer_DecidesTheIcon(
            string phase, bool lineActive, bool heldUnderground, string kindName, double altitude,
            string expectedMode, bool expectedShown)
        {
            var kind = (GhostIconPoseKind)Enum.Parse(typeof(GhostIconPoseKind), kindName);
            Lane(kind, altitude);

            Assert.True(GhostIconPlacementPass.TryResolveForeignPose(ForeignPid, UT, out var pose), phase);
            GhostStockLineRule rule = !lineActive ? GhostStockLineRule.NotAsked
                : heldUnderground ? GhostStockLineRule.HeldUnderground
                : GhostStockLineRule.AboveSurface;
            GhostIconPlacement record = GhostIconPlacementPass.BuildRecord(
                ForeignPid, 7, UT, lineActive ? "terminal-visible" : "terminal-below-atmosphere",
                lineActive, lineActive, lineActive, pose, writerAccepted: true, lineRule: rule);

            Assert.Equal(expectedMode, record.Mode.ToString());
            Assert.Equal(expectedShown, record.Shown);
            Assert.Equal(kind, record.PoseKind);
            if (record.Mode != GhostIconMode.Placed)
                return;
            Assert.Same(kerbin, record.Body);
            Assert.Equal(altitude, record.Altitude, 6);
            Assert.Equal(123.0, record.SampleUT);
        }

        /// <summary>It runs after stock has switched a filtered ship's line off, and sets the line itself.</summary>
        [Fact]
        public void TheOrbitLineOfAGhost_AsksStocksMapFilter()
        {
            string code = SourceScanText.ReadCode(Race.Race1LaneLogTests.Repo("Source", "Parsek", "Patches", "GhostOrbitLinePatch.cs"));
            int asked = code.IndexOf("lineActive && !MapViewFiltering.CheckAgainstFilter(__instance.vessel)", StringComparison.Ordinal);
            Assert.True(asked > 0);
            Assert.True(code.IndexOf("line.active = lineActive;", asked, StringComparison.Ordinal) > asked);
        }

        [Fact]
        public void OnlyAForeignGhostOfAFilteredLane_IsFilteredOut()
        {
            const uint Own = 4242u;
            GhostMapVessels.RegisterForeignForTesting(ForeignPid, "rival-2", "rec-9");
            Assert.False(GhostMapVessels.IsForeignFilteredOut(ForeignPid)); // no lane answers
            FakeLane lane = Lane(GhostIconPoseKind.Recorded);
            Assert.False(GhostMapVessels.IsForeignFilteredOut(ForeignPid));
            lane.OffMap = "rival-2";
            Assert.True(GhostMapVessels.IsForeignFilteredOut(ForeignPid));
            Assert.False(GhostMapVessels.IsForeignFilteredOut(Own));
        }

        [Fact]
        public void TheProvider_IsAskedByOwnerAndUT()
        {
            FakeLane lane = Lane(GhostIconPoseKind.Recorded);

            Assert.True(GhostIconPlacementPass.TryResolveForeignPose(ForeignPid, UT, out _));

            Assert.Equal(1, lane.Asked);
            Assert.Equal("rival-2", lane.LastOwner.LaneId);
            Assert.Equal("rec-9", lane.LastOwner.RecordingId);
            Assert.Equal(UT, lane.LastUT);
        }

        [Fact]
        public void AnAnswerTheWriterCannotUse_IsARefusal()
        {
            FakeLane lane = Lane(GhostIconPoseKind.Recorded);
            lane.Answer.Body = null;
            AssertRefused("no body");

            lane.Answer.Body = kerbin;
            lane.Answer.BodyRelative = new Vector3d(double.NaN, 0.0, KerbinRadius);
            AssertRefused("NaN position");
            lane.Answer.BodyRelative = new Vector3d(double.PositiveInfinity, 0.0, 0.0);
            AssertRefused("infinite position");

            lane.Answer.BodyRelative = new Vector3d(0.0, 0.0, KerbinRadius);
            lane.Answer.Kind = GhostIconPoseKind.None;
            AssertRefused("no kind");
            lane.Answer.Kind = GhostIconPoseKind.Recorded;
            Assert.True(GhostIconPlacementPass.TryResolveForeignPose(ForeignPid, UT, out var good));
            Assert.Equal(GhostIconPoseKind.Recorded, good.Kind);
        }

        private static void AssertRefused(string why)
        {
            Assert.True(GhostIconPlacementPass.TryResolveForeignPose(ForeignPid, UT, out var pose), why);
            Assert.True(pose.Kind == GhostIconPoseKind.Refused, why + ": " + pose.Kind);
            Assert.True(ReferenceEquals(pose.Body, null), why);
        }

        // ---- the own path ----

        [UnityEntryFact]
        public void ResolvePose_OwnGhostNeverAsks_AndAnUnansweredForeignGhostKeepsTheRefusal()
        {
            // No Awake: ResolvePose reads the pass's own fields only past the committed lookup,
            // which neither pid passes.
            var pass = (GhostIconPlacementPass)FormatterServices.GetUninitializedObject(
                typeof(GhostIconPlacementPass));
            GhostIconPlacementPass.PoseResolution Resolve(uint pid) =>
                pass.ResolvePose(null, pid, 1, UT, GhostPlaybackLogic.LoopUnitSet.Empty, flight: true);

            // Nobody registered: both refuse.
            Assert.Equal(GhostIconPoseKind.Refused, Resolve(OwnPid).Kind);
            Assert.Equal(GhostIconPoseKind.Refused, Resolve(ForeignPid).Kind);

            // A lane registered: the own ghost's answer is the same and the lane was not asked.
            FakeLane lane = Lane(GhostIconPoseKind.Recorded, 75.0);
            Assert.Equal(GhostIconPoseKind.Refused, Resolve(OwnPid).Kind);
            Assert.Equal(0, lane.Asked);
            Assert.Equal(GhostIconPoseKind.Recorded, Resolve(ForeignPid).Kind);
            Assert.Equal(1, lane.Asked);

            // The lane has no answer for it: refused as before.
            lane.Answers = false;
            Assert.Equal(GhostIconPoseKind.Refused, Resolve(ForeignPid).Kind);
        }

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        [Fact]
        public void OwnAndForeignGhosts_AllocateNothingPerFrame()
        {
            // .NET Framework has no such counter; the mono run (CI) carries this cell.
            if (AllocatedBytesMethod == null)
                return;
            var allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);
            FakeLane lane = Lane(GhostIconPoseKind.Recorded, 75.0);

            int answered = 0;
            long spent = 0;
            for (int round = 0; round < 2; round++) // the first round pays the JIT
            {
                long before = allocated();
                for (int i = 0; i < 1000; i++)
                {
                    if (GhostIconPlacementPass.TryResolveForeignPose(OwnPid, UT + i, out _)) answered += 1000000;
                    if (GhostIconPlacementPass.TryResolveForeignPose(ForeignPid, UT + i, out _)) answered++;
                }
                spent = allocated() - before;
            }

            Assert.Equal(2000, answered);
            Assert.Equal(2000, lane.Asked);
            Assert.Equal(0L, spent);
        }

        // ---- the slot ----

        [Fact]
        public void Register_ReturnsTheReplacedOne_AndOnlyTheHolderUnregisters()
        {
            var first = new FakeLane();
            var second = new FakeLane();

            Assert.Null(GhostMapVessels.RegisterForeignPoseProvider(first));
            Assert.Same(first, GhostMapVessels.RegisterForeignPoseProvider(second));

            GhostMapVessels.UnregisterForeignPoseProvider(first);
            Assert.True(GhostMapVessels.TryGetForeignPose(ForeignPid, UT, out _));
            Assert.Equal(0, first.Asked);
            Assert.Equal(1, second.Asked);

            GhostMapVessels.UnregisterForeignPoseProvider(second);
            Assert.False(GhostMapVessels.TryGetForeignPose(ForeignPid, UT, out _));
            Assert.Equal(1, second.Asked);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Foreign ghost pose provider registered") && l.Contains("replaced=FakeLane"));
            Assert.Contains(logLines, l => l.Contains("Foreign ghost pose provider unregistered")
                && l.Contains("held=False"));
        }

        [Fact]
        public void SceneTeardown_FreesTheSlot_WithNoOwnGhosts_AndAMidSceneRemovalKeepsIt()
        {
            Lane(GhostIconPoseKind.Recorded);

            GhostMapPresence.RemoveAllGhostVessels("rewind");
            Assert.True(GhostMapVessels.TryGetForeignPose(ForeignPid, UT, out _));

            GhostMapPresence.RemoveAllGhostVessels("scene-cleanup", sceneTeardown: true);
            Assert.False(GhostMapVessels.TryGetForeignPose(ForeignPid, UT, out _));
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Foreign ghost pose provider cleared") && l.Contains("reason=scene-cleanup"));
        }

        [Fact]
        public void ResetForTesting_FreesTheSlot()
        {
            Lane(GhostIconPoseKind.Recorded);

            GhostMapVessels.ResetForTesting();
            GhostMapVessels.RegisterForeignForTesting(ForeignPid, "rival-2", "rec-9");

            Assert.False(GhostMapVessels.TryGetForeignPose(ForeignPid, UT, out _));
        }
    }
}
