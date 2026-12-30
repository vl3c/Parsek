using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// FW-5 (mun-orbit-recorded): the watched Kerbal X loops with a 280142.5 s replay offset,
    /// and the Mun is an orbit-only body of that loop, so the engine draws its body-fixed
    /// (Absolute) stretches turned back about the Mun's axis by the offset (loop turn-back).
    /// The far watch's follow target resolved the same trajectory with a null ghost state, so
    /// across the 0.52 s Absolute section between two orbit sections (UT 16450.07-16450.59)
    /// the target alone skipped the turn-back and jumped 236.8 km and back.
    /// </summary>
    public class FarWatchLoopTurnBackFollowTests
    {
        private static string Read(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, Path.Combine(parts))));
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "method not found: " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced body: " + signature);
        }

        // The jump the lane logged is exactly the turn-back the follow target skipped.
        [Fact]
        public void TheFw5Jump_IsTheMunTurnBackChord()
        {
            const double munSiderealSeconds = 138984.376;
            const double shiftSeconds = 280142.5;              // "Loop turn-back ... shiftSeconds=280142.5 deg=5.6"
            const double radiusMeters = 200000.0 + 2210666.2;  // Mun radius + logged altitude
            double deg = GhostPlaybackLogic.LoopTurnBackDegrees(shiftSeconds, munSiderealSeconds);
            Assert.InRange(deg, 5.6, 5.7);
            double chord = 2.0 * radiusMeters * Math.Cos(0.49 * Math.PI / 180.0)
                * Math.Sin(deg * Math.PI / 360.0);
            Assert.InRange(chord, 236700.0, 236900.0); // logged targetJumpM=236797.3 / 236772.9
        }

        // catches: the follow target resolving the trajectory without the watched copy's ghost
        // state, so a looping ghost's body-fixed stretch on an orbit-only body is not turned back.
        [Fact]
        public void FollowTarget_ResolvesTheTrajectoryWithTheWatchedGhostState()
        {
            string resolve = Body(Read("Source", "Parsek", "Controllers", "FarWatchController.Gaps.cs"),
                "private bool TryResolveFollowTarget(");
            Assert.DoesNotContain("TryResolvePlaybackWorldPosition(index, rec, null,", resolve);
            Assert.Contains(
                "host.Positioner.TryResolvePlaybackWorldPosition(index, host.PlaybackTrajectoryForFarWatch(index, rec), host.WatchedGhostStateForFarWatch(index), playbackUT, out world)",
                resolve);

            // A ship drawn beside the live station it flies up to is followed there, not where it was recorded.
            int spot = resolve.IndexOf("host.Positioner.TryResolveStationSpot(host.WatchedGhostStateForFarWatch(index), out world)", StringComparison.Ordinal);
            Assert.True(spot >= 0 && spot < resolve.IndexOf("host.Positioner.TryResolvePlaybackWorldPosition(", StringComparison.Ordinal));

            // Stamps of a wait the ship has left since the last frame are brought up to the tick before either read.
            int leaves = resolve.IndexOf("host.LeaveWaitForFarWatch(index, rec, playbackUT);", StringComparison.Ordinal);
            Assert.True(leaves >= 0 && leaves < spot);

            // The state is the one whose clock the follow's playbackUT came from.
            string flight = Read("Source", "Parsek", "Controllers", "ParsekFlight.cs");
            string pick = Body(flight, "internal GhostPlaybackState WatchedGhostStateForFarWatch(");
            int overlap = pick.IndexOf("FindWatchedOverlapCopyForFarWatch(index)", StringComparison.Ordinal);
            int primary = pick.IndexOf("engine.ghostStates.TryGetValue(index, out state)", StringComparison.Ordinal);
            Assert.True(overlap >= 0 && primary > overlap, "the watched overlap copy first, then the slot's primary");
        }
    }
}
