using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Every committed fixture recording with a Sun leg through ReaimClassifier, and the flights it refuses.
    /// The two moon launches are aimed by MissionLoopUnitBuilder's moon path; the other three are the shape of
    /// docs/dev/plans/plan-reaim-two-arc-trips.md.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimShapeCensusTests : IDisposable
    {
        private readonly ITestOutputHelper output;

        public ReaimShapeCensusTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // The answer of the classifier alone. The loop builder aims the return from Jool from the end of its
        // burn, and the slow trip to Duna from the end of its whole turn (ReaimKeptFirstLegTests); forced faithful playback and older loops still go by this answer.
        private static readonly string[] Declined =
        {
            // 1.6 turns round the Sun, no burn on the way.
            "duna-slow-trip-recorded: transfer run spans >1 revolution (heliocentric loiter absorbed); staying faithful",
            "duna3-landing-stock: transfer departs from a heliocentric parking orbit or mid-course correction (deferred); staying faithful",
            "kerbin-return-recorded: transfer departs from a heliocentric parking orbit or mid-course correction (deferred); staying faithful",
            "minmus-duna-recorded: target 'Sun' is not a direct child of the common ancestor 'Kerbin' (deep/multi-hop, deferred)",
            "minmus-ground-duna-recorded: target 'Sun' is not a direct child of the common ancestor 'Kerbin' (deep/multi-hop, deferred)",
            "moho2-landing-stock: transfer departs from a heliocentric parking orbit or mid-course correction (deferred); staying faithful",
            "mun-duna-recorded: target 'Sun' is not a direct child of the common ancestor 'Kerbin' (deep/multi-hop, deferred)",
            // It starts round the Sun, so it leaves no planet; its loop goes by Dres's year instead (whole-periods).
            "sun-orbit-dres-recorded: no heliocentric (common-ancestor) leg recorded - never warped through the coast, or background; staying faithful",
        };

        [Fact]
        public void OnlyTheListedFixtureFlights_AreRefused()
        {
            var declined = new SortedSet<string>(StringComparer.Ordinal);
            int seen = 0;
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                foreach (Recording rec in RecordingStore.CommittedRecordings)
                {
                    if (rec.OrbitSegments == null || !rec.OrbitSegments.Any(s => s.bodyName == "Sun" && !s.isPredicted))
                        continue;
                    ReaimMissionPlan p = ReaimClassifier.Classify(rec.OrbitSegments, bodies);
                    seen++;
                    if (!p.Supported) declined.Add(fx + ": " + p.Reason);
                    output.WriteLine($"{fx}|{rec.VesselName}|" + (p.Supported ? $"{p.LaunchBody}->{p.TargetBody} park={p.DepartedFromHeliocentricPark}" : p.Reason));
                }
            }
            Assert.True(seen >= 20, "only " + seen + " flights with a Sun leg");
            Assert.Equal(Declined, declined);
        }
    }
}
