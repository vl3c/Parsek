using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.Display;
using Parsek.Rendering;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo DROPPED-LOG-LINE-GARBAGE: the per-frame call sites whose <c>string.Format</c> became an
    /// interpolated string print the same text, under a culture with a decimal comma. The expected
    /// text of each cell is built with the format string the site had before.
    ///
    /// The <c>Site_</c> cells run the production method. The <c>Template</c> cells cover the sites
    /// that need a live scene: they compare the two spellings with the same arguments, so they
    /// prove the template, not the arguments the site passes.
    /// </summary>
    [Collection("Sequential")]
    public class DroppedLogLineSiteTextTests : IDisposable
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        private readonly List<string> logLines = new List<string>();
        private readonly CultureInfo savedCulture = Thread.CurrentThread.CurrentCulture;
        private double now = 5000.0;

        public DroppedLogLineSiteTextTests()
        {
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            TerrainCacheBuckets.ResetForTesting();
            ReFlySettleStabilityTracker.Reset();
            ParsekLog.ResetTestOverrides();
            int testThread = Environment.CurrentManagedThreadId;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (Environment.CurrentManagedThreadId == testThread)
                    logLines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => now;
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
        }

        public void Dispose()
        {
            Thread.CurrentThread.CurrentCulture = savedCulture;
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            TerrainCacheBuckets.ResetForTesting();
            ReFlySettleStabilityTracker.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private void AssertPrinted(string tag, string text)
        {
            string tail = "[" + tag + "] " + text;
            Assert.True(logLines.Any(l => l.EndsWith(tail, StringComparison.Ordinal)),
                "expected: " + tail + "\nprinted:\n" + string.Join("\n", logLines));
        }

        // ------------------------------------------------------------------
        // Sites a headless host can run
        // ------------------------------------------------------------------

        [Fact]
        public void Site_SpawnDecisionLeafLines()
        {
            var parent = new Recording { RecordingId = "rec-p", TreeId = "tree-1", VesselPersistentId = 4000000001u };
            var tree = new RecordingTree { Id = "tree-1" };
            tree.Recordings["rec-p"] = parent;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-1",
                ParentRecordingIds = new List<string> { "rec-p" },
                ChildRecordingIds = new List<string>(),
            });

            Assert.True(GhostPlaybackLogic.IsNonLeafInTree(parent, tree));
            AssertPrinted("Spawner", string.Format(Ic,
                "IsNonLeafInTree: recording {0} is parent of branch point {1} " +
                "in tree {2} (ChildBranchPointId was null — safety net triggered)",
                "rec-p", "bp-1", "tree-1"));

            parent.ChildBranchPointId = "bp-1";
            Assert.True(GhostPlaybackLogic.IsEffectiveLeafForVessel(parent, tree));
            AssertPrinted("Spawner", string.Format(Ic,
                "IsEffectiveLeafForVessel: recording {0} vessel={1} is effective leaf " +
                "(breakup-continuous, no same-PID continuation child)",
                "rec-p", 4000000001u));
        }

        [Fact]
        public void Site_ForwardRenderWindowLines()
        {
            const string tag = "ForwardRenderWindow";
            Func<string, double> mu = body => 3.5316e12;
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { bodyName = "Kerbin", startUT = 100.25, endUT = 200.75, eccentricity = 1.2, semiMajorAxis = -900000.0 },
                new OrbitSegment { bodyName = "Sun", startUT = 200.75, endUT = 5000.5, eccentricity = 0.1, semiMajorAxis = 1.0e10 },
            };

            ForwardRenderWindow.ComputeForwardWindow(new List<OrbitSegment>(), 12.34, mu);
            AssertPrinted(tag, string.Format(Ic, "No effective segments at UT={0:F1} — no render run", 12.34));

            ForwardRenderWindow.ComputeForwardWindow(segs, 12.34, mu, 5000.5, 100.25);
            AssertPrinted(tag, string.Format(Ic,
                "Head UT={0:F1} is before the recorded data start {1:F1} - no render run " +
                "(recording not started, no ghost yet)", 12.34, 100.25));

            var w = ForwardRenderWindow.ComputeForwardWindow(segs, 150.55, mu);
            string printed = logLines.Single(l => l.Contains("Render run curIdx="));
            Assert.Contains(string.Format(Ic,
                "Render run curIdx={0} body={1} runStart={2:F1} curStart={3:F1} stopUT={4:F1} reason={5} walkedFwd=",
                w.CurrentIndex, "Kerbin", w.RunStartUT, w.CurrentElementStartUT, w.StopUT, w.Reason), printed);
            Assert.EndsWith(string.Format(Ic, " segs={0} curUT={1:F1}", 2, 150.55), printed);
            Assert.DoesNotContain(",", printed.Substring(printed.IndexOf("Render run", StringComparison.Ordinal)));

            ForwardRenderWindow.ComputeForwardWindow(segs, 9000.5, mu, double.NegativeInfinity);
            AssertPrinted(tag, string.Format(Ic,
                "No element brackets/follows UT={0:F1} (segs={1} dataEnd={2:F1}) — no render run",
                9000.5, 2, double.NegativeInfinity));
        }

        [Fact]
        public void Site_CoastBridgeLines()
        {
            CoastBridgePlayback.NoteFlightGhostOnBridge("rec-1", 1234.56, 70123.7);
            CoastBridgePlayback.NoteMapUse(null, "marker");

            AssertPrinted("CoastBridge", UnrecordedCoastBridge.FormatFlightGhostLine("rec-1", 1234.56, 70123.7));
            AssertPrinted("CoastBridge", UnrecordedCoastBridge.FormatMapUseLine(null, "marker"));
        }

        [Fact]
        public void Site_PendingInterpolationLines()
        {
            var rec = new Recording
            {
                RecordingId = "rec-i",
                VesselName = "Mun {ship}",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100, bodyName = "Mun", altitude = 200.5, velocity = new Vector3(0, 10, 0) },
                    new TrajectoryPoint { ut = 300, bodyName = "Mun", altitude = 200.5, velocity = new Vector3(0, 15, 0) },
                }
            };

            Assert.True(GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(rec, 150.25, out _));
            Assert.False(GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(null, 150.25, out _));

            AssertPrinted("Engine", string.Format(Ic,
                "Pending playback interpolation: vessel='{0}' UT={1:F1} resolved from {2} body='{3}' altitude={4:F1}",
                "Mun {ship}", 150.25, "point interpolation", "Mun", 200.5));
            AssertPrinted("Engine", string.Format(Ic,
                "Pending playback interpolation: vessel='{0}' UT={1:F1} unresolved ({2})",
                "Unknown", 150.25, "null trajectory"));
        }

        [Fact]
        public void Site_PredictedTailLine()
        {
            var traj = new MockTrajectory { RecordingId = "rec-tail" };
            traj.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" });
            traj.OrbitSegments.Add(new OrbitSegment { startUT = 100.0, endUT = 200.5, bodyName = "Kerbin", semiMajorAxis = 700000.0 });
            traj.OrbitSegments.Add(new OrbitSegment { startUT = 200.5, endUT = 500.25, bodyName = "Kerbin", semiMajorAxis = 700000.0, isPredicted = true });

            PlaybackOrbitDiagnostics.NotePlaybackPredictedTail(7, traj, traj.OrbitSegments[1], 350.125);

            AssertPrinted("Playback", string.Format(Ic,
                "Predicted-tail orbit playback rec={0} index={1} body={2} segmentIndex={3} " +
                "ut={4:F2} payloadEndUT={5:F2} segmentUT={6:F2}-{7:F2}",
                "rec-tail", 7, "Kerbin", 1, 350.125, 200.5, 200.5, 500.25));
        }

        [Fact]
        public void Site_FloatingOriginShiftLine_IsTheSameOnBothBranches()
        {
            var refPos = new Vector3d(1.5, 2.5, 3.5);
            var nonFrame = new Vector3d(4.5, 5.5, 6.5);
            const string head = "FloatingOrigin.setOffset ";

            ReFlySettleStabilityTracker.RecordFloatingOriginShift(refPos, nonFrame, 4242, 12.345f);
            ReFlySettleStabilityTracker.RecordSettleCleared("rec-focus", 4241);
            ReFlySettleStabilityTracker.RecordFloatingOriginShift(refPos, nonFrame, 4242, 12.345f);

            List<string> texts = logLines.Where(l => l.Contains(head))
                .Select(l => l.Substring(l.IndexOf(head, StringComparison.Ordinal))).ToList();
            Assert.Equal(2, texts.Count);
            Assert.Equal(texts[0], texts[1]);
            Assert.Contains("magnitude=" + Math.Sqrt((refPos + nonFrame).sqrMagnitude).ToString("F2", Ic), texts[0]);
            Assert.EndsWith(" wallclock=12.345 frame=4242", texts[0]);
        }

        [Fact]
        public void Site_OrbitWindowLines()
        {
            const uint tailPid = 3987654321u;
            Recording rec = GhostMapEndpointTailTests.BuildEndpointRecording(
                GhostMapEndpointTailTests.Segment(startUT: 120.0, endUT: 150.0));
            RecordingStore.AddCommittedInternal(rec);
            GhostMapPresence.TrackEndpointTailGhostBoundsForTesting(
                tailPid, recordingIndex: 0, recordingId: rec.RecordingId, bodyName: "Kerbin",
                startUT: 100.125, endUT: 600.5);

            Assert.True(GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(tailPid, 135.75, out _, out _));

            AssertPrinted("GhostMap", string.Format(Ic,
                "Map-visible orbit window pid={0} source={1} ut={2:F2} windowUT={3:F2}-{4:F2}",
                tailPid, "stored-bounds-endpoint-tail", 135.75, 100.125, 600.5));
        }

        [Theory]
        [InlineData(0.0, 0L)]
        [InlineData(12345.6784, 12345678L)]
        [InlineData(-1.5, -1500L)]
        [InlineData(9.2e9, 9200000000000L)]
        [InlineData(double.PositiveInfinity, long.MaxValue)]
        [InlineData(double.NegativeInfinity, long.MinValue)]
        [InlineData(double.NaN, long.MinValue + 1)]
        public void MillisecondsForStateKey_CountsThousandths(double ut, long expected)
            => Assert.Equal(expected, GhostMapPresence.MillisecondsForStateKey(ut));

        // catches: the on-change key of the orbit window lines changing on a UT step the F3 text
        // did not show, or staying on one it did.
        [Fact]
        public void MillisecondsForStateKey_ChangesExactlyWhenTheF3TextDid()
        {
            var random = new System.Random(20261216);
            int compared = 0;
            for (int i = 0; i < 20000; i++)
            {
                double a = random.NextDouble() * 1.0e9;
                double b = a + (random.NextDouble() - 0.5) * 0.004;

                // "F3" rounds to 15 digits before it rounds to three decimals, so a time within
                // a microsecond of a half millisecond may fall on the other side. Skip that band.
                if (IsNearHalfMillisecond(a) || IsNearHalfMillisecond(b))
                    continue;
                compared++;
                Assert.Equal(
                    a.ToString("F3", Ic) == b.ToString("F3", Ic),
                    GhostMapPresence.MillisecondsForStateKey(a) == GhostMapPresence.MillisecondsForStateKey(b));
            }
            Assert.True(compared > 19000, "compared " + compared);
        }

        private static bool IsNearHalfMillisecond(double ut)
        {
            double ms = ut * 1000.0;
            return System.Math.Abs(ms - System.Math.Floor(ms) - 0.5) < 1.0e-3;
        }

        // ------------------------------------------------------------------
        // Sites that need a live scene: the template only
        // ------------------------------------------------------------------

        private void AssertTemplate(string expected)
        {
            AssertPrinted("UnitTest", expected);
            logLines.Clear();
            now += 1000.0;
        }

        [Fact]
        public void Template_FlightSites()
        {
            double alt = 1234.567, terrain = -0.125, clamped = 12.005, clearance = 0.5;
            float floor = 1.25f, err = 3.456f, maxDelta = 0.0625f;
            double recorded = 2.0625;
            int count = 3;
            string name = null;

            foreach (bool has in new[] { true, false })
            {
                ParsekLog.VerboseRateLimited("UnitTest", "clamp", Ic,
                    $"Ghost terrain clamp: alt={alt:F2} terrain={terrain:F2} -> {clamped:F2} " +
                    $"(clearance={clearance:F2}m floor={floor:F1}m recordedClearance=" +
                    $"{(has ? recorded.ToString("F3", Ic) : "none")})");
                AssertTemplate(string.Format(Ic,
                    "Ghost terrain clamp: alt={0:F2} terrain={1:F2} -> {2:F2} (clearance={3:F2}m floor={4:F1}m recordedClearance={5})",
                    alt, terrain, clamped, clearance, floor, has ? recorded.ToString("F3", Ic) : "none"));
            }

            var phase = ParsekFlight.GhostPositionReapplyPhase.LateUpdate;
            ParsekLog.VerboseRateLimited("UnitTest", "grounded", Ic,
                $"Ghost terrain clamp set {count} grounded ghost(s) at the live terrain plus their recorded ground clearance (maxDelta={maxDelta:F3}m phase={phase})");
            AssertTemplate(string.Format(Ic,
                "Ghost terrain clamp set {0} grounded ghost(s) at the live terrain plus their recorded ground clearance (maxDelta={1:F3}m phase={2})",
                count, maxDelta, phase));

            ParsekLog.VerboseRateLimited("UnitTest", "attitude", Ic,
                $"drone attitude written rec=#{count} referenceTransformErrDeg={err:F2}");
            AssertTemplate(string.Format(Ic,
                "drone attitude written rec=#{0} referenceTransformErrDeg={1}", count, err.ToString("F2", Ic)));

            int requested = -5;
            ParsekLog.VerboseRateLimited("UnitTest", "altimeter", Ic,
                $"altimeter buttons held locked during the far watch requested={requested}");
            AssertTemplate("altimeter buttons held locked during the far watch requested=" + requested.ToString(Ic));

            ParsekLog.VerboseRateLimited("UnitTest", "frame-summary", Ic,
                $"frame summary cacheHits={count} cacheMisses={count} " +
                $"cached={count} body={name ?? "(null)"} " +
                $"maxMissMs={alt:F2} avgMissMs={clearance:F2}");
            AssertTemplate(string.Format(Ic,
                "frame summary cacheHits={0} cacheMisses={1} cached={2} body={3} maxMissMs={4:F2} avgMissMs={5:F2}",
                count, count, count, name ?? "(null)", alt, clearance));

            ParsekLog.VerboseRateLimited("UnitTest", $"orbital-checkpoint-orbit-only-{"r"}-{count}-{count}", Ic,
                $"OrbitalCheckpoint orbit-only playback: rec={"r"} currentUT={alt:F1} " +
                $"section[{count}] sectionUT={alt:F1}-{alt:F1} " +
                $"checkpointIdx={count} segmentUT={alt:F1}-{alt:F1} " +
                $"world={GhostRenderTrace.FormatVector3d(new Vector3d(1.5, 2.5, 3.5))} alt={alt:F1}");
            AssertTemplate(string.Format(Ic,
                "OrbitalCheckpoint orbit-only playback: rec={0} currentUT={1:F1} section[{2}] sectionUT={3:F1}-{4:F1} checkpointIdx={5} segmentUT={6:F1}-{7:F1} world={8} alt={9:F1}",
                "r", alt, count, alt, alt, count, alt, alt,
                GhostRenderTrace.FormatVector3d(new Vector3d(1.5, 2.5, 3.5)), alt));
        }

        [Fact]
        public void Template_MapSites()
        {
            double ut = 98765.4321, last = 98800.05;
            uint pid = 3000000000u;
            int leg = 2;
            long cycle = -1;
            bool drawn = true;
            float warp = 99.6f;
            string body = null;
            const string info = "activeLeg=none";

            ParsekLog.VerboseRateLimited("UnitTest", $"polyline.head.{"r"}", Ic,
                $"Polyline head: rec={"r"} legs={leg} headUT={ut:F1} " +
                $"activeLeg={leg} drawn={drawn} {info} " +
                $"firstLeg=[{ut:F1},{last:F1}] " +
                $"lastLeg=[{ut:F1},{last:F1}] " +
                $"body0={body ?? "(null)"} bodyN={body ?? "(null)"}");
            AssertTemplate(string.Format(Ic,
                "Polyline head: rec={0} legs={1} headUT={2:F1} activeLeg={3} drawn={4} {5} " +
                "firstLeg=[{6:F1},{7:F1}] lastLeg=[{8:F1},{9:F1}] body0={10} bodyN={11}",
                "r", leg, ut, leg, drawn, info, ut, last, ut, last, body ?? "(null)", body ?? "(null)"));

            ParsekLog.VerboseOnChange("UnitTest", $"polyline-active.{"r"}", $"{leg}|{body}|{drawn}", Ic,
                $"Polyline active-leg CHANGED: rec={"r"} headUT={ut:F1} " +
                $"activeLeg={leg} body={body} drawn={drawn} " +
                $"legs={leg} {info}");
            AssertTemplate(string.Format(Ic,
                "Polyline active-leg CHANGED: rec={0} headUT={1:F1} activeLeg={2} body={3} drawn={4} legs={5} {6}",
                "r", ut, leg, body, drawn, leg, info));

            ParsekLog.VerboseOnChange("UnitTest", $"polyline-singleleg.{"r"}", "drawn", Ic,
                $"Polyline single-leg draw CHANGED: rec={"r"} drawn={drawn} headUT={ut:F1} " +
                $"leg=[{ut:F1},{last:F1}] span={last - ut:F0}s " +
                $"body={body ?? "(null)"} pts={leg}");
            AssertTemplate(string.Format(Ic,
                "Polyline single-leg draw CHANGED: rec={0} drawn={1} headUT={2:F1} " +
                "leg=[{3:F1},{4:F1}] span={5:F0}s body={6} pts={7}",
                "r", drawn, ut, ut, last, last - ut, body ?? "(null)", leg));

            ParsekLog.VerboseRateLimited("UnitTest", $"polyline-boundary-secondary.{"r"}", Ic,
                $"Polyline boundary-overlap second head: rec={"r"} secondaryHeadUT={ut:F1} " +
                $"secondaryCycle={cycle} drewLeg={leg} primaryLeg={leg} " +
                $"secondaryPid={pid}");
            AssertTemplate(string.Format(Ic,
                "Polyline boundary-overlap second head: rec={0} secondaryHeadUT={1:F1} secondaryCycle={2} " +
                "drewLeg={3} primaryLeg={4} secondaryPid={5}", "r", ut, cycle, leg, leg, pid));

            var scene = GameScenes.TRACKSTATION;
            ParsekLog.VerboseOnChange("UnitTest", "polyline.drawset", $"{leg}", Ic,
                $"Polyline draw-set CHANGED: scene={scene} drawn={leg} warp={warp:F0}x " +
                $"recs=[{"a,b"}]");
            AssertTemplate(string.Format(Ic,
                "Polyline draw-set CHANGED: scene={0} drawn={1} warp={2:F0}x recs=[{3}]", scene, leg, warp, "a,b"));

            ParsekLog.VerboseOnChange("UnitTest", $"visible-window-segment|{pid}", $"segment|{leg}", Ic,
                $"Map-visible orbit window pid={pid} recIndex={leg} ut={ut:F2} body={body} " +
                $"segmentUT={ut:F2}-{last:F2} windowUT={ut:F2}-{last:F2} " +
                $"windowIndices={leg}-{leg} gapCarry={drawn}");
            AssertTemplate(string.Format(Ic,
                "Map-visible orbit window pid={0} recIndex={1} ut={2:F2} body={3} " +
                "segmentUT={4:F2}-{5:F2} windowUT={6:F2}-{7:F2} windowIndices={8}-{9} gapCarry={10}",
                pid, leg, ut, body, ut, last, ut, last, leg, leg, drawn));

            ParsekLog.VerboseOnChange("UnitTest", $"body-frame-bounds|{pid}", $"body-frame|{leg}", Ic,
                $"Body-frame orbit bounds pid={pid} source=cached ut={ut:F2} bodyFrameUT={ut:F2}-{last:F2}");
            AssertTemplate(string.Format(Ic,
                "Body-frame orbit bounds pid={0} source=cached ut={1:F2} bodyFrameUT={2:F2}-{3:F2}",
                pid, ut, ut, last));
        }
    }
}
