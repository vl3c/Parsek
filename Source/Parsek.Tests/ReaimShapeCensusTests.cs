using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class ReaimShapeCensusTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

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

        [Fact]
        public void Dump()
        {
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
                    output.WriteLine($"{fx}|{rec.TreeId?.Substring(0, 8)}|{rec.VesselName}|debris={rec.IsDebris}|chain={rec.ChainIndex}|" +
                        (p.Supported ? $"OK {p.LaunchBody}->{p.TargetBody} park={p.DepartedFromHeliocentricPark}" : "NO " + p.Reason));
                    string prev = null;
                    foreach (OrbitSegment s in rec.OrbitSegments.Where(x => !x.isPredicted).OrderBy(x => x.startUT))
                    {
                        if (s.bodyName != "Sun")
                        {
                            if (prev != s.bodyName) output.WriteLine($"      {s.bodyName} from {s.startUT.ToString("F0", IC)}");
                            prev = s.bodyName;
                            continue;
                        }
                        prev = "Sun";
                        double T = ReaimLoiterCompressor.OrbitalPeriod(s.semiMajorAxis, bodies.GravParameter("Sun"));
                        output.WriteLine($"      Sun {s.startUT.ToString("F0", IC)}..{s.endUT.ToString("F0", IC)} revs={((s.endUT - s.startUT) / T).ToString("F3", IC)} a={(s.semiMajorAxis / 1e9).ToString("F4", IC)}e9 e={s.eccentricity.ToString("F4", IC)} i={s.inclination.ToString("F3", IC)} lan={s.longitudeOfAscendingNode.ToString("F1", IC)} w={s.argumentOfPeriapsis.ToString("F1", IC)}");
                    }
                }
            }
        }
    }
}
