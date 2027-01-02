using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Parsek.Display;
using Parsek.Rendering;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Project review GPE1-4, GPE2-3 and MAP2-5: the lines a loop unit's members and the map's bridge
    /// lines ask for on every frame build nothing while the rate limit drops them.
    ///
    /// Allocation is read with the runtime's per-thread counter, which mono (CI) has and the
    /// Windows .NET Framework test host does not; there the allocation cells return without
    /// asserting, as in <see cref="DroppedLogLineTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class LoopFrameLogGarbageTests : IDisposable
    {
        private const int Calls = 500;

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly Func<long> AllocatedBytes = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        private readonly List<string> logLines = new List<string>();

        public LoopFrameLogGarbageTests()
        {
            ParsekLog.ResetTestOverrides();
            int testThread = Environment.CurrentManagedThreadId;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (Environment.CurrentManagedThreadId == testThread)
                    logLines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 5000.0;
            GhostRenderTrace.Reset();
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            GhostRenderTrace.Reset();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private void AssertDroppedCallsAllocateNothing(Action call)
        {
            call();
            Assert.NotEmpty(logLines);
            call();
            int printed = logLines.Count;
            if (AllocatedBytes == null)
                return;
            long before = AllocatedBytes();
            for (int i = 0; i < Calls; i++)
                call();
            long perCall = (AllocatedBytes() - before) / Calls;
            Assert.Equal(printed, logLines.Count);
            Assert.True(perCall < 8, "bytes per dropped call: " + perCall.ToString(CultureInfo.InvariantCulture));
        }

        // catches: the hidden-member line of GPE1-4 building its key or text for a dropped line.
        [UnityEntryFact]
        public void AHiddenLoopMember_BuildsNoTextWhileTheLineIsDropped()
        {
            var engine = new GhostPlaybackEngine(null);
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0, 1 }, 1000, 1100, 200, 1000);
            var traj = new MockTrajectory { RecordingId = "h1", VesselName = "h1" };
            var flags = new TrajectoryPlaybackFlags { recordingId = "h1" };
            var ctx = new FrameContext { currentUT = 1320, warpRate = 1f };
            AssertDroppedCallsAllocateNothing(() => engine.HideUnitMemberOutsideWindow(
                1, traj, flags, ctx, unit, "unit-0",
                GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow, 1060, 1050, 1100,
                hiddenForDescentHandoff: false, hiddenAfterLanding: false, boundarySecondaryLive: false, 0, 0,
                suppressGhosts: false, suppressVisualFx: true, state: null, ghostActive: false));
        }

        // catches: the four re-aim launch lines formatting the anchor into their keys, or their text.
        [Fact]
        public void AReaimLaunchFrame_BuildsNoTextWhileItsLinesAreDropped()
        {
            AssertDroppedCallsAllocateNothing(() => GhostPlaybackLogic.LogSpanLoopLaunchAdvance(
                4321.5, 300.0, 0.0, 700.0, 4, 1000.0, 900.0, 40.0, 0.0, double.NaN, false,
                10, 10, 10, true, 20, 20, 20, true, true, 125.0, 5));
        }

        // catches: GPE2-3's prefab walk moving back in front of the line that decides whether to print.
        // Source gate: the walk reads live Transforms, which a headless host cannot make.
        [Fact]
        public void TheGhostBuildDiagnostics_AreReadInsideTheirLogLines()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", "GhostVisualBuilder.PartInfoBuilders.cs")));
            foreach (string call in new[]
            {
                "DescribeHierarchy(prefab.transform)", "DescribeJettisonMesh(ghostJettison)",
                "DescribeJettisonMaterials(ghostJettison)",
            })
            {
                Assert.Contains("{" + call + "}", src);
                Assert.Equal(src.IndexOf(call, StringComparison.Ordinal), src.LastIndexOf(call, StringComparison.Ordinal));
            }
            // The only other walk is the walk's own recursion.
            Assert.Equal(3, src.Split(new[] { "AppendTransformHierarchy(" }, StringSplitOptions.None).Length - 1);
        }

        // catches: MAP2-5's bridge key turning back into text, or two conics sharing an entry.
        [Fact]
        public void BridgeConicKey_TellsTheConicsApart_AndBuildsNothing()
        {
            var seg = new OrbitSegment
            {
                startUT = 100.04, endUT = 200.02, semiMajorAxis = 700000.2, eccentricity = 0.1234561,
                longitudeOfAscendingNode = 12.341, bodyName = "Kerbin",
            };
            var key = new GhostTrajectoryPolylineRenderer.BridgeConicKey("rec", seg, tail: false);

            OrbitSegment same = seg;
            same.startUT = 100.03;
            same.semiMajorAxis = 700000.3;
            var sameKey = new GhostTrajectoryPolylineRenderer.BridgeConicKey("rec", same, tail: false);
            Assert.True(key.Equals(sameKey));
            Assert.Equal(key.GetHashCode(), sameKey.GetHashCode());

            Assert.False(key.Equals(new GhostTrajectoryPolylineRenderer.BridgeConicKey("rec", seg, tail: true)));
            Assert.False(key.Equals(new GhostTrajectoryPolylineRenderer.BridgeConicKey("other", seg, tail: false)));
            Action<OrbitSegment> differs = s => Assert.False(
                key.Equals(new GhostTrajectoryPolylineRenderer.BridgeConicKey("rec", s, tail: false)));
            OrbitSegment o = seg; o.startUT += 1; differs(o);
            o = seg; o.endUT += 1; differs(o);
            o = seg; o.semiMajorAxis += 2; differs(o);
            o = seg; o.eccentricity += 0.001; differs(o);
            // The turned copy of a looped tail differs in its node alone.
            o = seg; o.longitudeOfAscendingNode += 0.5; differs(o);
            o = seg; o.argumentOfPeriapsis += 0.5; differs(o);
            o = seg; o.inclination += 0.5; differs(o);
            o = seg; o.meanAnomalyAtEpoch += 0.001; differs(o);
            o = seg; o.epoch += 1; differs(o);
            o = seg; o.bodyName = "Mun"; differs(o);

            if (AllocatedBytes == null)
                return;
            var cache = new Dictionary<GhostTrajectoryPolylineRenderer.BridgeConicKey, int> { [key] = 1 };
            cache.TryGetValue(sameKey, out _);
            long before = AllocatedBytes();
            for (int i = 0; i < Calls; i++)
                cache.TryGetValue(new GhostTrajectoryPolylineRenderer.BridgeConicKey("rec", seg, false), out _);
            Assert.True((AllocatedBytes() - before) / Calls < 8);
        }

        // catches: the second launch of a loop reading the first one's samples. An orbit in the plane of
        // the equator has no node, so its whole turn goes into the argument of periapsis.
        [Fact]
        public void BridgeConicKey_TellsTwoLaunchesOfALoopApart_OnAnOrbitOverTheEquator()
        {
            var flown = new OrbitSegment
            {
                startUT = 5291031.1, endUT = 5474812.1, semiMajorAxis = 23210101.9, eccentricity = 0.965362,
                argumentOfPeriapsis = 200.0, meanAnomalyAtEpoch = 3.2, epoch = 5291031.1, bodyName = "Kerbin",
            };
            var pole = new Vector3d(0.0, 0.0, 1.0);
            OrbitSegment first = TrajectoryMath.AxisTurn.About(pole, 64.3).Turn(flown);
            OrbitSegment second = TrajectoryMath.AxisTurn.About(pole, 113.7).Turn(flown);
            Assert.Equal(first.longitudeOfAscendingNode, second.longitudeOfAscendingNode);
            Assert.Equal(49.4, second.argumentOfPeriapsis - first.argumentOfPeriapsis, 6);

            Func<OrbitSegment, GhostTrajectoryPolylineRenderer.BridgeConicKey> key =
                s => new GhostTrajectoryPolylineRenderer.BridgeConicKey("rec", s, tail: true, halvings: 5);
            Assert.False(key(first).Equals(key(second)));

            // One launch keeps its samples: its elements are the same frame after frame but for the last
            // bits of a turned node.
            OrbitSegment nextFrame = first;
            nextFrame.longitudeOfAscendingNode += 1e-10;
            Assert.True(key(first).Equals(key(nextFrame)));
            Assert.Equal(key(first).GetHashCode(), key(nextFrame).GetHashCode());
        }
    }
}
