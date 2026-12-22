using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo STEAM-JOOL2-LOW-SUSPECTS item (a): a committed probe row whose recording ends on the
    /// Sun orbit it escapes Jool to (its predicted tail) was finalized again at every later
    /// commit while the live probe still flew its Jool hyperbola. The finalize captured the
    /// live Jool tuple, then the recording's own last segment replaced it with the Sun orbit,
    /// and the replacement was logged as a WARN "healed stale cached terminal orbit" with the
    /// same numbers at every commit. The stored terminal orbit was right each time; replacing a
    /// capture this same call just wrote is the designed outcome and now logs at Info.
    /// </summary>
    [Collection("Sequential")]
    public class TerminalOrbitLiveCaptureReplaceTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TerminalOrbitLiveCaptureReplaceTests()
        {
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void LiveCaptureReplacedByOwnLaterSegment_LogsInfoNotStaleWarn()
        {
            Recording rec = SunEndingRecording("rec-bop-probe");
            rec.TerminalOrbitBody = "Sun";
            rec.TerminalOrbitSemiMajorAxis = 92462446298.1;
            var access = new ParsekFlight.FinalizationLiveVesselAccess(
                captureTerminalOrbit: (r, v) =>
                {
                    r.TerminalOrbitBody = "Jool";
                    r.TerminalOrbitSemiMajorAxis = -84153644.8;
                    r.TerminalOrbitEccentricity = 1.5798;
                    r.TerminalOrbitEpoch = 2500.0;
                });

            ParsekFlight.RefreshLeafTerminalOrbit(rec, null, finalizeVesselFound: true,
                sceneExitLifetimeExtended: false, sceneExitSuppliedTerminalOrbit: false,
                cacheFinalizationApplied: false, cacheSuppliedTerminalOrbit: false,
                vesselAccess: access);

            Assert.Equal("Sun", rec.TerminalOrbitBody);
            Assert.Equal(92462446298.1, rec.TerminalOrbitSemiMajorAxis);
            Assert.Contains(logLines, l => l.Contains("[INFO][Flight]")
                && l.Contains("replaced the live-vessel capture for 'rec-bop-probe'")
                && l.Contains("liveBody=Jool")
                && l.Contains("newBody=Sun"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]")
                && l.Contains("healed stale cached terminal orbit"));
        }

        [Fact]
        public void StaleCachedTupleWithNoLiveCapture_StillWarns()
        {
            Recording rec = SunEndingRecording("rec-stale");
            rec.TerminalOrbitBody = "Jool";
            rec.TerminalOrbitSemiMajorAxis = -84153644.8;
            int captures = 0;
            var access = new ParsekFlight.FinalizationLiveVesselAccess(
                captureTerminalOrbit: (r, v) => captures++);

            ParsekFlight.RefreshLeafTerminalOrbit(rec, null, finalizeVesselFound: false,
                sceneExitLifetimeExtended: false, sceneExitSuppliedTerminalOrbit: false,
                cacheFinalizationApplied: false, cacheSuppliedTerminalOrbit: false,
                vesselAccess: access);

            Assert.Equal(0, captures);
            Assert.Equal("Sun", rec.TerminalOrbitBody);
            Assert.Contains(logLines, l => l.Contains("[WARN][Flight]")
                && l.Contains("healed stale cached terminal orbit for 'rec-stale'"));
        }

        [Fact]
        public void CaptureThatWritesNothing_StaleTupleStillWarns()
        {
            // A landed or surface vessel: the capture runs but leaves the tuple alone, so the
            // stale tuple the heal replaces is not this call's capture and keeps its WARN.
            Recording rec = SunEndingRecording("rec-landed-capture");
            rec.TerminalOrbitBody = "Jool";
            rec.TerminalOrbitSemiMajorAxis = -84153644.8;
            int captures = 0;
            var access = new ParsekFlight.FinalizationLiveVesselAccess(
                captureTerminalOrbit: (r, v) => captures++);

            ParsekFlight.RefreshLeafTerminalOrbit(rec, null, finalizeVesselFound: true,
                sceneExitLifetimeExtended: false, sceneExitSuppliedTerminalOrbit: false,
                cacheFinalizationApplied: false, cacheSuppliedTerminalOrbit: false,
                vesselAccess: access);

            Assert.Equal(1, captures);
            Assert.Equal("Sun", rec.TerminalOrbitBody);
            Assert.Contains(logLines, l => l.Contains("[WARN][Flight]")
                && l.Contains("healed stale cached terminal orbit for 'rec-landed-capture'"));
            Assert.DoesNotContain(logLines, l => l.Contains("replaced the live-vessel capture"));
        }

        [Fact]
        public void TerminalOrbitTupleChanged_ComparesEveryElement()
        {
            var a = new ParsekFlight.TerminalOrbitMetadataSnapshot
            {
                body = "Jool", inclination = 1, eccentricity = 0.5, semiMajorAxis = 1e7,
                lan = 2, argumentOfPeriapsis = 3, meanAnomalyAtEpoch = 4, epoch = 5,
            };
            Assert.False(ParsekFlight.TerminalOrbitTupleChanged(a, a));
            var b = a; b.body = "Sun";
            Assert.True(ParsekFlight.TerminalOrbitTupleChanged(a, b));
            b = a; b.epoch = 6;
            Assert.True(ParsekFlight.TerminalOrbitTupleChanged(a, b));
            b = a; b.semiMajorAxis = 2e7;
            Assert.True(ParsekFlight.TerminalOrbitTupleChanged(a, b));
        }

        private static Recording SunEndingRecording(string id)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselPersistentId = 0,
                ChildBranchPointId = null,
                TerminalStateValue = TerminalState.Orbiting,
            };
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1000.0,
                endUT = 2000.0,
                bodyName = "Jool",
                semiMajorAxis = -84153644.8,
                eccentricity = 1.5798,
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 2000.0,
                endUT = 9000.0,
                bodyName = "Sun",
                semiMajorAxis = 92462446298.1,
                eccentricity = 0.4324,
                isPredicted = true,
            });
            return rec;
        }
    }
}
