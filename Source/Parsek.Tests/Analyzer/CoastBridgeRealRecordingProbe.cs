using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Parsek;
using Xunit;
using Xunit.Abstractions;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.Analyzer
{
    /// <summary>
    /// Manual triage tool: runs <see cref="UnrecordedCoastBridge"/> over the holes of one real
    /// recording (todo REWATCH-COAST-THROUGH-BODY) and reports, per hole, the outcome, the
    /// bridge's periapsis / apoapsis altitude, the far-side residual, the velocity frame the
    /// resolver chose and the lowest altitude of the straight chord the hole drew before.
    /// Reads the same variables as <see cref="RecordingSectionDump"/>: PARSEK_DUMP_SAVE (a save
    /// directory, required; skipped when unset), PARSEK_DUMP_RECORDING (the recording id) and
    /// PARSEK_DUMP_RESULTS (where <c>&lt;id&gt;.coastbridge.txt</c> is written; never the save).
    /// Body constants are the stock ones the anchor-epsilon tests read (data-proven to metres).
    /// </summary>
    [Collection("Sequential")]
    public class CoastBridgeRealRecordingProbe : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly bool prevSuppress;

        private struct BodyModel
        {
            public double Radius, Mu, RotationPeriod, InitialRotationDeg, InverseRotThreshold;
        }

        private static readonly Dictionary<string, BodyModel> Bodies = new Dictionary<string, BodyModel>(StringComparer.Ordinal)
        {
            { "Kerbin", new BodyModel { Radius = 600000.0, Mu = 3.5316e12, RotationPeriod = 21549.425, InitialRotationDeg = 90.0, InverseRotThreshold = 100000.0 } },
            { "Mun", new BodyModel { Radius = 200000.0, Mu = 6.5138398e10, RotationPeriod = 138984.38, InitialRotationDeg = 230.0, InverseRotThreshold = 60000.0 } },
        };

        public CoastBridgeRealRecordingProbe(ITestOutputHelper output)
        {
            this.output = output;
            prevSuppress = RecordingStore.SuppressLogging;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = prevSuppress;
            ParsekLog.ResetTestOverrides();
        }

        private static UnrecordedCoastBridge.BridgeBody? Resolve(string name)
        {
            if (name == null || !Bodies.TryGetValue(name, out BodyModel m))
                return null;
            return new UnrecordedCoastBridge.BridgeBody
            {
                Rotation = new TrajectoryMath.BoundaryFrame.BodyRotation
                {
                    BodyName = name,
                    Radius = m.Radius,
                    GravParameter = m.Mu,
                    RotationPeriod = m.RotationPeriod,
                    InitialRotationDeg = m.InitialRotationDeg,
                    Rotates = true,
                },
                InverseRotThresholdAltitude = m.InverseRotThreshold,
            };
        }

        private static string Inv(string format, params object[] args)
            => string.Format(CultureInfo.InvariantCulture, format, args);

        [RecordingSectionDump.DumpSaveFact]
        [Trait("Category", "Manual")]
        public void Manual_BridgeRealRecordingHoles()
        {
            string saveDir = Environment.GetEnvironmentVariable("PARSEK_DUMP_SAVE");
            string focusId = Environment.GetEnvironmentVariable("PARSEK_DUMP_RECORDING");
            Assert.False(string.IsNullOrEmpty(saveDir));

            AnalyzerModel model = SaveDirectoryLoader.Load(saveDir, name => TestBodyRegistry.CreateBody(name));
            var sb = new StringBuilder();
            int recordingsWithHoles = 0;
            foreach (Recording rec in model.Recordings)
            {
                if (rec == null)
                    continue;
                if (!string.IsNullOrEmpty(focusId) && !string.Equals(rec.RecordingId, focusId, StringComparison.Ordinal))
                    continue;
                List<UnrecordedCoastBridge.HoleResult> holes =
                    UnrecordedCoastBridge.Scan(rec.TrackSections, rec.OrbitSegments, Resolve);
                if (holes.Count == 0)
                    continue;
                recordingsWithHoles++;
                sb.AppendLine(Inv("REC {0} vessel='{1}' sections={2} orbits={3} holes={4}",
                    rec.RecordingId, rec.VesselName, rec.TrackSections.Count, rec.OrbitSegments?.Count ?? 0, holes.Count));
                foreach (UnrecordedCoastBridge.HoleResult hole in holes)
                    DescribeHole(rec, hole, sb);
            }
            sb.AppendLine(Inv("recordingsWithHoles={0}", recordingsWithHoles));

            string text = sb.ToString();
            output.WriteLine(text);
            string resultsDir = Environment.GetEnvironmentVariable("PARSEK_DUMP_RESULTS");
            if (!string.IsNullOrEmpty(resultsDir))
            {
                Directory.CreateDirectory(resultsDir);
                string name = string.IsNullOrEmpty(focusId) ? "all" : focusId;
                File.WriteAllText(Path.Combine(resultsDir, name + ".coastbridge.txt"), text);
            }
        }

        private static void DescribeHole(Recording rec, UnrecordedCoastBridge.HoleResult hole, StringBuilder sb)
        {
            sb.AppendLine("  " + (hole.Built
                ? UnrecordedCoastBridge.FormatBuiltLine(rec.RecordingId, hole)
                : UnrecordedCoastBridge.FormatDeclinedLine(rec.RecordingId, hole)));
            TrackSection before = rec.TrackSections[hole.SectionIndex];
            TrackSection after = rec.TrackSections[hole.SectionIndex + 1];
            if (before.frames == null || before.frames.Count < 2 || after.frames == null || after.frames.Count < 2)
                return;
            TrajectoryPoint prev = before.frames[before.frames.Count - 2];
            TrajectoryPoint tail = before.frames[before.frames.Count - 1];
            TrajectoryPoint next = after.frames[0];
            sb.AppendLine(Inv("    edges: before.end={0:R} lastFrame={1:R} pairDt={2:F3} after.start={3:R} firstFrame={4:R} env={5}/{6} frame={7}/{8}",
                before.endUT, tail.ut, tail.ut - prev.ut, after.startUT, next.ut,
                before.environment, after.environment, before.referenceFrame, after.referenceFrame));
            sb.AppendLine(Inv("    tail: lat={0:F5} lon={1:F5} alt={2:F1} |v|={3:F2}  next: lat={4:F5} lon={5:F5} alt={6:F1} |v|={7:F2}",
                tail.latitude, tail.longitude, tail.altitude, tail.velocity.magnitude,
                next.latitude, next.longitude, next.altitude, next.velocity.magnitude));

            UnrecordedCoastBridge.BridgeBody? maybe = Resolve(tail.bodyName);
            if (!maybe.HasValue)
                return;
            UnrecordedCoastBridge.BridgeBody body = maybe.Value;
            TrajectoryMath.BoundaryFrame.BodyRotation rot = body.Rotation;
            Func<double, double, double, Vector3d> surface =
                (lat, lon, alt) => UnrecordedCoastBridge.SurfaceYup(lat, lon, alt, rot.Radius);
            if (OrbitReseed.TryComputeHistoricalTailPairInputs(prev, tail, tail.ut, rot.RotationPeriod,
                    rot.InitialRotationDeg, true, body.InverseRotThresholdAltitude, surface,
                    out OrbitReseed.HistoricalTailPairSeedInputs inputs))
            {
                sb.AppendLine(Inv("    resolver: rotatingFrame={0} yawDeg={1:F3} residual={2:F4} other={3:F4} recordedSpeed={4:F3} altRuleRotating={5}",
                    inputs.Resolution.SampleWasRotatingFrame, inputs.Resolution.YawDegrees, inputs.Resolution.Residual,
                    inputs.Resolution.OtherResidual, inputs.Resolution.RecordedSpeed, inputs.AltitudeRuleRotating));
            }

            // The chord the flat points drew: lowest altitude of the straight line between
            // the hole's two edge samples, in one inertial frame.
            if (UnrecordedCoastBridge.TryLiftPosition(tail, rot, surface, out Vector3d a)
                && UnrecordedCoastBridge.TryLiftPosition(next, rot, surface, out Vector3d b))
            {
                double minChord = double.MaxValue;
                for (int k = 0; k <= 200; k++)
                {
                    Vector3d p = a + (b - a) * (k / 200.0);
                    minChord = Math.Min(minChord, p.magnitude - rot.Radius);
                }
                sb.AppendLine(Inv("    chord: lowestAltM={0:F0} (negative = through the body)", minChord));
            }

            if (!hole.Built)
                return;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(hole.Segment, rot.GravParameter, out TwoBodyOrbit o));
            double minAlt = double.MaxValue, maxAlt = double.MinValue;
            for (int k = 0; k <= 400; k++)
            {
                double ut = hole.StartUT + (hole.EndUT - hole.StartUT) * k / 400.0;
                double alt = o.GetPositionAtUT(ut).magnitude - rot.Radius;
                minAlt = Math.Min(minAlt, alt);
                maxAlt = Math.Max(maxAlt, alt);
            }
            sb.AppendLine(Inv("    bridge: sma={0:F1} ecc={1:F6} incDeg={2:F4} lanDeg={3:F4} argPeDeg={4:F4} periodS={5:F1} holeAltRange=[{6:F0},{7:F0}]",
                hole.Segment.semiMajorAxis, hole.Segment.eccentricity, hole.Segment.inclination,
                hole.Segment.longitudeOfAscendingNode, hole.Segment.argumentOfPeriapsis, o.Period, minAlt, maxAlt));

            // Residual against the next section's frames over its first stretch, each lifted at
            // its own instant (position only), to show the miss does not grow.
            int checks = Math.Min(after.frames.Count, 40);
            double worst = 0.0;
            for (int k = 0; k < checks; k += 4)
            {
                TrajectoryPoint p = after.frames[k];
                if (!UnrecordedCoastBridge.TryLiftPosition(p, rot, surface, out Vector3d pos))
                    continue;
                double miss = (o.GetPositionAtUT(p.ut) - pos).magnitude;
                worst = Math.Max(worst, miss);
                sb.AppendLine(Inv("    after[{0}] ut={1:F2} missM={2:F1}", k, p.ut, miss));
            }
            sb.AppendLine(Inv("    worstAfterMissM={0:F1}", worst));

            // The same propagation backwards over the section before (the bridge's own seed).
            int backChecks = Math.Min(before.frames.Count, 40);
            for (int k = before.frames.Count - backChecks; k < before.frames.Count; k += 8)
            {
                TrajectoryPoint p = before.frames[k];
                if (!UnrecordedCoastBridge.TryLiftPosition(p, rot, surface, out Vector3d pos))
                    continue;
                sb.AppendLine(Inv("    before[{0}] ut={1:F2} missM={2:F1}", k, p.ut, (o.GetPositionAtUT(p.ut) - pos).magnitude));
            }
        }
    }
}
