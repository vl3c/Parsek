using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live placement check for the ghosts the Space Center replays (<see cref="ParsekKSC"/>, its
    /// own positioner, not the flight engine): the recorded place is derived again from the
    /// recording's body-fixed samples at the current UT and compared with the rendered ghost
    /// root, with <see cref="FlightGhostPositionInGameTests.CompareRendered"/>'s tolerances.
    ///
    /// <para>First-run ghosts only: a looped recording or mission plays on another clock and is
    /// counted, not compared. So are a hidden ghost, a UT outside the samples and a surface with
    /// no body-fixed samples. Nothing compared skips, so a lane that pins <c>passed=1</c> reds
    /// when no ghost was there. Run it at 1x: the clock and the ghost must be of one frame.</para>
    /// </summary>
    public class KscGhostPositionInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Tag = "KscGhostPosition";

        private int ghosts, compared, ok, bad, looped, outsideWindow, hidden, unsupported, unresolved;
        private double worstMeters;
        private readonly HashSet<int> logged = new HashSet<int>();
        private readonly List<string> failures = new List<string>();
        private readonly SortedSet<string> bodies = new SortedSet<string>(System.StringComparer.Ordinal);

        [InGameTest(Category = "KscGhostPosition", Scene = GameScenes.SPACECENTER,
            Description = "Every first-run ghost the Space Center replays sits on its recorded body-fixed trajectory at the current UT: horizontal distance within 3 m plus float grid plus one frame of motion, altitude inside the recorded / terrain-plus-clearance window (todo NEXT-TESTS-TO-BUILD-2026-11-11)")]
        public IEnumerator SpaceCenterGhostsSitOnTheirRecordedTrajectory()
        {
            ParsekKSC ksc = Object.FindObjectOfType<ParsekKSC>();
            if (ksc == null)
            {
                InGameAssert.Skip("needs the Space Center ghost host (ParsekKSC)");
                yield break;
            }

            int frames = 0;
            float started = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - started < FlightGhostPositionInGameTests.MaxWaitSeconds
                   && compared < FlightGhostPositionInGameTests.TargetComparisons)
            {
                yield return new WaitForEndOfFrame();
                if (ksc == null) break;
                frames++;
                SampleFrame(ksc);
                if (ghosts == 0 && frames >= FlightGhostPositionInGameTests.NoGhostGiveUpFrames) break;
            }

            string summary = FlightGhostPosition.FormatKscSummary(frames, ghosts, compared, ok, bad,
                looped, outsideWindow, hidden, unsupported, unresolved, worstMeters,
                string.Join(",", new List<string>(bodies).ToArray()));
            ParsekLog.Info(Tag, summary);

            switch (FlightGhostPosition.DecideOutcome(compared, bad))
            {
                case FlightGhostPosition.CellOutcome.Fail:
                    InGameAssert.Fail(bad.ToString(IC) + " Space Center ghost sample(s) off their recorded place: "
                        + string.Join(" | ", failures.ToArray()));
                    yield break;
                case FlightGhostPosition.CellOutcome.Skip:
                    InGameAssert.Skip("no first-run Space Center ghost was compared: " + summary);
                    yield break;
            }
        }

        private void SampleFrame(ParsekKSC ksc)
        {
            // [ERS-exempt] (folder allowlisted): KSC ghost slots are raw committed-list indices.
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            IReadOnlyDictionary<int, GhostPlaybackState> live = ksc.PrimaryGhostStatesForTesting;
            if (live.Count > ghosts) ghosts = live.Count;
            double ut = Planetarium.GetUniversalTime();

            foreach (KeyValuePair<int, GhostPlaybackState> kv in live)
            {
                int idx = kv.Key;
                GhostPlaybackState state = kv.Value;
                if (idx < 0 || idx >= committed.Count || committed[idx] == null)
                {
                    unsupported++;
                    continue;
                }
                Recording rec = committed[idx];
                if (state == null || state.ghost == null || !state.ghost.activeInHierarchy)
                {
                    hidden++;
                    continue;
                }
                if (ksc.IsLoopUnitMemberForTesting(idx) || GhostPlaybackEngine.ShouldLoopPlayback(rec))
                {
                    looped++;
                    continue;
                }
                if (!FlightGhostPosition.InsideRecording(ut, rec.StartUT, rec.EndUT))
                {
                    outsideWindow++;
                    continue;
                }
                if (!FlightGhostPosition.TryClassify(rec.TrackSections, rec.Points,
                        !string.IsNullOrEmpty(rec.ParentAnchorRecordingId), false, ut,
                        out FlightGhostPosition.SurfaceKind kind, out IList<TrajectoryPoint> samples,
                        out string source)
                    || !RouteGhostPlacement.TryInterpolate(samples, ut,
                        out RouteGhostPlacement.BodyFixedSample sample, out _))
                {
                    unsupported++;
                    continue;
                }

                switch (FlightGhostPositionInGameTests.CompareRendered(state.ghost.transform.position,
                    sample, 0.0, Time.deltaTime, out RouteGhostPlacement.Verdict v))
                {
                    case FlightGhostPositionInGameTests.SampleResult.NoBody: unsupported++; continue;
                    case FlightGhostPositionInGameTests.SampleResult.Unresolved: unresolved++; continue;
                }

                compared++;
                bodies.Add(sample.Body);
                if (v.HorizontalMeters > worstMeters) worstMeters = v.HorizontalMeters;
                string line = "KSC " + FlightGhostPosition.FormatSampleLine(kind, idx, rec.RecordingId,
                    rec.VesselName, sample.Body, source, "live", ut, ut, v);
                if (v.Ok)
                {
                    ok++;
                    if (logged.Add(idx)) ParsekLog.Info(Tag, line);
                    continue;
                }
                bad++;
                if (failures.Count >= 5) continue;
                failures.Add(line);
                ParsekLog.Warn(Tag, line);
            }
        }
    }
}
