using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The first icon drive of a looped recording's map vessel that is placed again (todo
    /// GHOST-ICON-WRONG-CLOCK-WHEN-PLACED-AGAIN; lanes LP-10, V24W, LH-3). Stock's own <c>Orbit</c>
    /// does the propagation; the live call, with KSP's vessel, is the in-game
    /// <c>LoopGhostCreationFrameIconTest</c>.
    /// </summary>
    [Collection("Sequential")]
    public class LoopGhostFirstDriveTests : IDisposable
    {
        private const uint Pid = 70_111u;
        private const double Live = 5_000_000.0, Shift = 240_000.0, Loop = Live - Shift;

        public LoopGhostFirstDriveTests() => Reset();

        public void Dispose() => Reset();

        private static void Reset()
        {
            GhostMapPresence.ResetForTesting();
            ShadowRenderDriver.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static OrbitSegment Leg(double lan, double epoch) => new OrbitSegment
        {
            startUT = epoch, endUT = epoch + 600.0, epoch = epoch, bodyName = "Kerbin",
            semiMajorAxis = 800000.0, eccentricity = 0.05, longitudeOfAscendingNode = lan,
        };

        // Where the ship was in the recording, under the sky as it stands now.
        private static Vector3d RecordedPlace(OrbitSegment s, CelestialBody body)
        {
            Planetarium.ZupAtT(Live, body, ref Planetarium.Zup);
            return new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(Loop);
        }

        private static Vector3d Drive(Orbit orbit)
        {
            orbit.UpdateFromUT(GhostMapPresence.ResolveUnseededPropagateUT(Pid, orbit.epoch, Loop, Live));
            return orbit.pos;
        }

        // A kept map vessel: the refresh applied the new launch's leg, then drove once with the seed of the
        // last frame, which put the last launch's leg back on the live clock.
        private static Orbit KeptVesselOrbit(OrbitSegment last, CelestialBody body)
        {
            var orbit = new Orbit { referenceBody = body };
            StockConicTreatment.SeedAndDriveLive(orbit, last, body, Shift, Live);
            return orbit;
        }

        // catches: the last launch's leg, which already carries the shift, driven at loop time (LP-10, V24W);
        // the new leg at loop time, off by Kerbin's turn over the shift; the last launch's angle (LH-3).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void PlacedAgain_TheIconIsWhereTheRecordingHadTheShip(bool rotatingFrame)
        {
            using (var bodies = new StockReaimBodies())
            {
                CelestialBody kerbin = bodies["Kerbin"];
                kerbin.inverseRotation = rotatingFrame;
                kerbin.rotPeriodRecip = 1.0 / kerbin.rotationPeriod;
                OrbitSegment last = Leg(30.0, Loop - 100.0), now = Leg(75.0, Loop - 100.0);
                Vector3d expected = RecordedPlace(now, kerbin);

                Orbit unfixed = KeptVesselOrbit(last, kerbin);
                unfixed.UpdateFromUT(Loop);
                Assert.True((unfixed.pos - expected).magnitude > 100000.0);

                Orbit orbit = KeptVesselOrbit(last, kerbin);
                Assert.True(GhostMapPresence.SeedOrbitOnLiveClock(Pid, orbit, now, kerbin, Shift, Live, "test"));
                Assert.InRange((Drive(orbit) - expected).magnitude, 0.0, 1.0);
            }
        }

        // The Director's drive leaves its shifted orbit behind when its seed expires; the next drive reads it on
        // the same clock.
        [Fact]
        public void AnOrbitTheDirectorLeft_StaysOnTheLiveClock_UntilTheRecordedEpochIsBack()
        {
            Assert.False(GhostMapPresence.IsOrbitOnLiveClock(Pid, 100.0 + Shift));
            GhostMapPresence.MarkOrbitOnLiveClock(Pid, 100.0 + Shift, Shift);
            Assert.Equal(Live, GhostMapPresence.ResolveUnseededPropagateUT(Pid, 100.0 + Shift, Loop, Live));
            // A refresh stores the recorded epoch: loop time again, with no clear.
            Assert.Equal(Loop, GhostMapPresence.ResolveUnseededPropagateUT(Pid, 100.0, Loop, Live));
            Assert.False(GhostMapPresence.IsOrbitOnLiveClock(Pid + 1, 100.0 + Shift));
            GhostMapPresence.ResetForTesting();
            Assert.False(GhostMapPresence.IsOrbitOnLiveClock(Pid, 100.0 + Shift));
        }

        // A ghost with no loop shift keeps the drive it had.
        [Fact]
        public void WithoutAShift_NothingIsSeededOrMarked()
        {
            using (var bodies = new StockReaimBodies())
            {
                var orbit = new Orbit { referenceBody = bodies["Kerbin"], epoch = 7.0, semiMajorAxis = 1.0 };
                Assert.False(GhostMapPresence.SeedOrbitOnLiveClock(
                    Pid, orbit, Leg(0.0, 100.0), bodies["Kerbin"], 0.0, Live, "test"));
                Assert.Equal(7.0, orbit.epoch);
                Assert.Equal(1.0, orbit.semiMajorAxis);
            }
            GhostMapPresence.MarkOrbitOnLiveClock(Pid, 100.0, Shift);
            GhostMapPresence.MarkOrbitOnLiveClock(Pid, 100.0, 0.0);
            Assert.False(GhostMapPresence.IsOrbitOnLiveClock(Pid, 100.0));
        }

        // ---- wiring that only the source shows ----

        private static string Source(params string[] path) => Regex.Replace(SourceTextCache.ReadAllText(
            Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek" }
                .Concat(path).ToArray())), @"\s+", " ");

        private static int Count(string text, string token) => Regex.Matches(text, Regex.Escape(token)).Count;

        // catches: a placement that hands the drive no leg or no shift, in either scene.
        [Fact]
        public void EveryPlacement_HandsTheDriveItsLegAndItsShift()
        {
            string life = Source("Ghost", "GhostMapPresence.ProtoVesselLifecycle.cs");
            Assert.Equal(1, Count(life, "ForceImmediateIconDrive( segmentGhost, segment, loopEpochShiftSeconds,"));
            Assert.Equal(1, Count(life, "ForceImmediateIconDrive( endpointTailGhost, segment, loopEpochShiftSeconds,"));
            Assert.Equal(1, Count(Source("Ghost", "GhostMapPresence.FlightMapLifecycle.cs"),
                "ForceImmediateIconDrive( ghost, toCreate[i].segment, pendingLoopEpochShift,"));
            Assert.Equal(2, Count(Source("Ghost", "GhostMapPresence.TrackingStationLifecycle.cs"),
                "ForceImmediateIconDrive(v, segment, tsLoopEpochShift,"));
        }

        // catches: the icon and its line on two clocks; a Director orbit left unmarked.
        [Fact]
        public void TheIconAndTheLine_ReadTheSameClock()
        {
            string patch = Source("Patches", "GhostOrbitLinePatch.cs");
            Assert.Contains("double propagateUT = GhostMapPresence.ResolveUnseededPropagateUT( pid, orbit.epoch, driveUT, liveDriveUT);", patch);
            Assert.Contains("orbit, drawnSeg, seedBody, shift, liveDriveUT); GhostMapPresence.MarkOrbitOnLiveClock(pid, orbit.epoch, shift);", patch);
            Assert.Contains("bool arcLiveClock = Parsek.MapRender.ShadowRenderDriver.IsDirectorDriveActive(pid, frame) || GhostMapPresence.IsOrbitOnLiveClock(pid, orbit.epoch);", patch);
        }

        // catches: a removed ghost whose mark outlives its shift.
        [Fact]
        public void TheMark_GoesWithTheShift()
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost");
            int seen = 0;
            foreach (string file in Directory.GetFiles(dir, "GhostMapPresence*.cs"))
            {
                string text = SourceTextCache.ReadAllText(file);
                foreach (string call in new[] { ".Remove(", ".Clear(" })
                {
                    int shifts = Count(text, "ghostOrbitEpochShift" + call);
                    int marks = Count(text, "ghostOrbitLiveClockEpoch" + call);
                    if (text.Contains("static void MarkOrbitOnLiveClock(") && call == ".Remove(")
                        marks--; // its own clear for a ghost with no shift
                    Assert.True(shifts == marks, Path.GetFileName(file) + call + " " + shifts + " vs " + marks);
                    seen += shifts;
                }
            }
            Assert.True(seen >= 9);
        }
    }
}
