using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half of the automation-only PlaceBeside seam verb.</summary>
    public class TestCommandPlaceBesideTests
    {
        [Theory]
        [InlineData("4242", null, "25", 4242u, null, 25.0)]
        [InlineData(null, "Rayvan Kerman", "2", 0u, "Rayvan Kerman", 2.0)]
        [InlineData(null, " Rayvan Kerman ", "200", 0u, "Rayvan Kerman", 200.0)]
        public void ParseArgs_AcceptsOneSelectorAndADistanceInRange(string pid, string crew, string distance,
            uint expectedPid, string expectedCrew, double expectedDistance)
        {
            Assert.Null(TestCommandPlaceBeside.ParseArgs(pid, crew, distance,
                out uint targetPid, out string parsedCrew, out double parsedDistance));
            Assert.Equal(expectedPid, targetPid);
            Assert.Equal(expectedCrew, parsedCrew);
            Assert.Equal(expectedDistance, parsedDistance);
        }

        [Theory]
        [InlineData(null, null, "25", "placebeside-target-arg-missing")]
        [InlineData("", "", "25", "placebeside-target-arg-missing")]
        [InlineData("4242", "Rayvan Kerman", "25", "placebeside-target-arg-conflict")]
        [InlineData("0", null, "25", "placebeside-target-pid-arg-invalid")]
        [InlineData("-1", null, "25", "placebeside-target-pid-arg-invalid")]
        [InlineData("4294967296", null, "25", "placebeside-target-pid-arg-invalid")]
        [InlineData("pod", null, "25", "placebeside-target-pid-arg-invalid")]
        [InlineData("4242", null, null, "placebeside-distance-arg-missing")]
        [InlineData("4242", null, "1.9", "placebeside-distance-arg-invalid")]
        [InlineData("4242", null, "200.1", "placebeside-distance-arg-invalid")]
        [InlineData("4242", null, "NaN", "placebeside-distance-arg-invalid")]
        [InlineData("4242", null, "near", "placebeside-distance-arg-invalid")]
        public void ParseArgs_Refuses(string pid, string crew, string distance, string reason)
        {
            Assert.Equal(reason, TestCommandPlaceBeside.ParseArgs(pid, crew, distance,
                out uint targetPid, out string _, out double parsedDistance));
            Assert.Equal(0u, targetPid);
            Assert.Equal(0.0, parsedDistance);
        }

        [Fact]
        public void ParseArgs_IsInvariantCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Null(TestCommandPlaceBeside.ParseArgs("1", null, "12.5", out _, out _, out double d));
                Assert.Equal(12.5, d);
                string line = TestCommandPlaceBeside.FormatAppliedLine("Flea", 1u, "Pod", 2u, "ORBITING", 12.5, 1234.4, 186000.0);
                Assert.Equal("placebeside applied: vessel=Flea pid=1 target=Pod targetPid=2 targetSit=ORBITING " +
                    "distance=12.5 before=1234 ut=186000.0", line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        private static TestCommandPlaceBeside.Candidate C(uint pid, bool inFlight, params string[] crew)
            => new TestCommandPlaceBeside.Candidate { Pid = pid, Crew = crew, InFlight = inFlight };

        [Fact]
        public void PickTarget_ByPidOrByTheOneVesselCarryingTheKerbal()
        {
            var list = new List<TestCommandPlaceBeside.Candidate>
            {
                C(1u, false, "Jebediah Kerman"), C(2u, true, "Rayvan Kerman"), C(3u, true),
            };
            Assert.Null(TestCommandPlaceBeside.PickTarget(list, 3u, null, 1u, out int i));
            Assert.Equal(2, i);
            Assert.Null(TestCommandPlaceBeside.PickTarget(list, 0u, "Rayvan Kerman", 1u, out i));
            Assert.Equal(1, i);
        }

        [Fact]
        public void PickTarget_Refuses()
        {
            var list = new List<TestCommandPlaceBeside.Candidate>
            {
                C(1u, false, "Jebediah Kerman"), C(2u, true, "Rayvan Kerman"), C(3u, true, "Rayvan Kerman"),
            };
            Assert.Equal("placebeside-target-not-found", TestCommandPlaceBeside.PickTarget(list, 9u, null, 1u, out _));
            Assert.Equal("placebeside-target-not-found", TestCommandPlaceBeside.PickTarget(list, 0u, "Bob Kerman", 1u, out _));
            Assert.Equal("placebeside-target-not-found", TestCommandPlaceBeside.PickTarget(null, 9u, null, 1u, out _));
            Assert.Equal("placebeside-target-ambiguous", TestCommandPlaceBeside.PickTarget(list, 0u, "Rayvan Kerman", 1u, out _));
            Assert.Equal("placebeside-target-is-active", TestCommandPlaceBeside.PickTarget(list, 2u, null, 2u, out _));
            Assert.Equal("placebeside-target-not-in-flight", TestCommandPlaceBeside.PickTarget(list, 0u, "Jebediah Kerman", 2u, out _));
        }

        [Fact]
        public void OkPayload_CarriesTheSettleUT()
        {
            var payload = TestCommandPlaceBeside.BuildOkPayload(1u, 2u, "Rayvan's Pod", 8.0, 186000.0);
            Assert.Equal(new[] { "pid", "targetPid", "target", "distance", "ut", "settleUT" },
                payload.Select(kv => kv.Key).ToArray());
            Assert.Equal("186005.0", payload.Last().Value);
        }

        [Fact]
        public void Reasons_AreTheElevenRefusals()
        {
            Assert.Equal(11, TestCommandPlaceBeside.Reasons.Length);
            Assert.Equal(TestCommandPlaceBeside.Reasons.Length, TestCommandPlaceBeside.Reasons.Distinct().Count());
            Assert.All(TestCommandPlaceBeside.Reasons, r => Assert.StartsWith("placebeside-", r));
            Assert.Equal(new[]
            {
                TestCommandPlaceBeside.TargetArgMissingReason, TestCommandPlaceBeside.TargetArgConflictReason,
                TestCommandPlaceBeside.TargetPidArgInvalidReason, TestCommandPlaceBeside.DistanceArgMissingReason,
                TestCommandPlaceBeside.DistanceArgInvalidReason, TestCommandPlaceBeside.NoActiveVesselReason,
                TestCommandPlaceBeside.TargetNotFoundReason, TestCommandPlaceBeside.TargetAmbiguousReason,
                TestCommandPlaceBeside.TargetIsActiveReason, TestCommandPlaceBeside.TargetNotInFlightReason,
                TestCommandPlaceBeside.StillPackedOnTheGroundReason,
            }, TestCommandPlaceBeside.Reasons);
        }
    }
}
