using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The source gate of the landing-turn rider (todo REAIM-LANDING-DROPPED-STAGE-TURN, review
    /// C5): every orbit placement of the flight positioner is accounted for, the framed
    /// checkpoint turns the attitude only (C1), the no-placement position query reads the same
    /// turn as the placement (C2), the engine stamps a rider before it renders it and stamps a
    /// state created inside that frame (C3), and the Space Center scene is untouched (C8). The
    /// texts are read code-only (comments blanked), so a comment cannot satisfy a needle.
    /// </summary>
    public class LandingRiderTurnSourceGateTests
    {
        private static string SourceDir()
            => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));

        private static string Compact(string s) => Regex.Replace(s, @"\s+", " ");

        private static string Positioner()
            => Compact(CodeOnly(ParsekFlightGhostPositionerSourceFiles.ReadAll(SourceDir())));

        private static string Read(params string[] parts)
            => Compact(CodeOnly(SourceTextCache.ReadAllText(Path.Combine(SourceDir(), Path.Combine(parts)))));

        private static string Body(string compact, string signature)
        {
            int at = compact.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "missing " + signature);
            int open = compact.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < compact.Length; i++)
            {
                if (compact[i] == '{') depth++;
                else if (compact[i] == '}' && --depth == 0)
                    return compact.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        private static int Count(string text, string needle)
        {
            int n = 0;
            for (int at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        /// <summary>
        /// Every conic evaluation of the positioner, by the method it sits in. A new one reds the
        /// count until it is listed here with how it meets a turned rider.
        /// </summary>
        [Fact]
        public void EveryOrbitPlacement_IsAccountedFor()
        {
            string p = Positioner();
            // (method signature, evaluations in it, how a turned rider is handled there)
            var sites = new (string signature, int count, string[] needles)[]
            {
                // The one placement every orbit-drawn piece goes through (recorded segments, the
                // frameless checkpoint, both tail kinds, the orbit-only and continuation coasts):
                // the rider turn is folded in where R4b passes none, never added to it.
                ("void PositionGhostFromOrbit(", 1, new[]
                {
                    "if (planetTurnSeconds == 0.0) { planetTurnSeconds = ActiveLandingRiderTurnSeconds(segment.bodyName);",
                    "Vector3d worldPos = planetTurn.Apply(body.position, rawOrbitWorldPos);",
                    "lastOrbitPlacementTurn = planetTurn;",
                }),
                // The frameless checkpoint reports the drawn (turned) place and surface velocity.
                ("bool TryPositionFramelessCheckpointSectionFromOrbit(", 1, new[]
                {
                    "GhostPlaybackLogic.TailPlanetTurn checkpointTurn = lastOrbitPlacementTurn;",
                    "Vector3d orbitWorldPos = checkpointTurn.Apply(orbitBody.position, rawOrbitWorldPos);",
                    "checkpointTurn.ApplyVector(GhostSurfaceVelocity.FromOrbitVelocity( orbitVelocity, orbitBody.getRFrmVel(rawOrbitWorldPos)))",
                }),
                // The framed checkpoint drawn from its conic (draw and world-position query
                // alike) takes the rider turn instead of the loop turn, never added to it.
                ("bool TryComputeCheckpointOrbitPoint(", 1, new[]
                {
                    "double riderTurnSeconds = queryRiderState != null ? ResolveQueryLandingRiderTurnSeconds(queryRiderState, orbitBody.bodyName, playbackUT) : ActiveLandingRiderTurnSeconds(orbitBody.bodyName);",
                    "if (riderTurned) conicTurn = riderTurnSeconds;",
                    "Vector3d orbitPos = planetTurn.Apply(orbitBody.position, rawOrbitPos);",
                }),
                // The continuation coast's end-attitude encode reads the raw conic: it runs from the
                // host's held / coast paths, outside the engine's rider scope, and its placement
                // goes through PositionGhostFromOrbit.
                ("internal bool TryPositionContinuationCoast(", 1, new[]
                {
                    "PositionGhostFromOrbit(ghost, segment, ut, cacheKey, recordingId, traj: null,",
                }),
                // The host's coast distance read (ParsekFlightPlaybackHost), outside the rider scope.
                ("internal bool TryResolveOrbitPlace(", 1, new string[0]),
                // The no-placement queries (review C2).
                ("bool TryResolveOrbitTailWorldPosition(", 1, new[]
                {
                    "ResolveQueryTailTurn(traj, slideSegment, riderState, slideBody, targetUT)",
                    "ResolveQueryTailTurn(traj, segment, riderState, body, targetUT)",
                    "worldPos = tailTurn.Apply(body.position, orbit.getPositionAtUT(targetUT + coastLeadSeconds));",
                    "useCache: !tailTurn.Active, planetTurn: tailTurn",
                }),
                ("bool TryResolveOrbitWorldPosition(", 1, new[]
                {
                    "GhostPlaybackLogic.TailPlanetTurn turn = ResolveQueryTailTurn(traj, seg, riderState, body, targetUT);",
                    "worldPos = turn.Apply(body.position, orbit.getPositionAtUT(targetUT + coastLeadSeconds));",
                }),
                // The continuity offset measures against the conic turned the way it is drawn.
                ("private bool TryResolvePredictedOrbitTailContinuityOffset(", 1, new[]
                {
                    "Vector3d orbitAtAnchor = planetTurn.Apply(",
                }),
            };
            int listed = 0;
            foreach (var site in sites)
            {
                string body = Body(p, site.signature);
                Assert.True(site.count == Count(body, ".getPositionAtUT("),
                    site.signature + ": " + Count(body, ".getPositionAtUT(") + " conic evaluations, listed " + site.count);
                listed += site.count;
                foreach (string needle in site.needles)
                    Assert.True(body.Contains(needle), site.signature + " lost: " + needle);
            }
            // The render trace reads the raw conic for its diagnostic rotation reference only.
            string trace = Compact(CodeOnly(SourceTextCache.ReadAllText(Path.Combine(
                SourceDir(), "Controllers", "ParsekFlightGhostPositioner.Trace.cs"))));
            int traced = Count(trace, ".getPositionAtUT(");
            Assert.Equal(1, traced);
            Assert.Equal(listed + traced, Count(p, ".getPositionAtUT("));
            Assert.Equal(0, Count(p, ".getTruePositionAtUT("));
            // The live station reads (StationApproach, its pose and the axes of its orbit, and the
            // start-station lead in RelativeAnchor.ApplyStartStationLead, two evaluations) are a
            // live vessel's own orbit, not a ghost's.
            Assert.Equal(4, Count(p, ".getRelativePositionAtUT("));
        }

        /// <summary>Review C1, after the framed checkpoint moved onto its conic (PR 3337): the
        /// rider turn replaces the loop turn there, the attitude takes the point's own turn, and a
        /// turned pose is held body-fixed for the re-apply.</summary>
        [Fact]
        public void FramedCheckpoint_TakesTheRiderTurnOnce()
        {
            string p = Positioner();
            string place = Body(p, "bool PlaceGhostAtCheckpointOrbitPoint(");
            Assert.Contains("GhostPlaybackLogic.TryResolveTailPlanetTurn(orbitBody, cp.Turn, out planetTurn);", place);
            Assert.Contains("Quaternion ghostRot = planetTurn.ApplyRotation(unturnedRot);", place);
            Assert.Contains("massArm = planetTurn.ApplyVector(massArm);", place);
            Assert.Contains("Vector3d drawnPos = cp.PlacedPos + massShift; ghost.transform.position = drawnPos;", place);
            Assert.Contains("if (planetTurn.Active) { RegisterBodyFixedPoseEntry(ghost, orbitBody, drawnPos,", place);
            // The point is already turned; a second turn here would turn the stage twice.
            Assert.DoesNotContain("ActiveLandingRiderTurnSeconds", place);
            Assert.DoesNotContain("lastOrbitPlacementTurn", place);
            string query = Body(p, "internal bool TryResolvePlaybackWorldPosition(");
            Assert.Contains("out _, out _, out CheckpointOrbitPoint checkpointOrbitPoint, queryRiderState: state)", query);
        }

        /// <summary>Review C7: the mid-recording segment path reports the turned surface velocity.</summary>
        [Fact]
        public void SegmentPath_TurnsTheReportedSurfaceVelocity()
        {
            string p = Positioner();
            Assert.Contains("GhostPlaybackLogic.TailPlanetTurn segTurn = lastOrbitPlacementTurn;", p);
            Assert.Contains("segTurn.ApplyVector(GhostSurfaceVelocity.FromOrbitVelocity( zupVelocity, "
                + "segBody.getRFrmVel(segTurn.Unapply(segBody.position, ghostWorldPos))))", p);
        }

        /// <summary>The attitude measure (dRotDeg) turns its expectation with the orbit by the rule the draw
        /// uses. Without it AP-1 read 95.5 deg on a loop launched when Kerbin had turned by that much.</summary>
        [Fact]
        public void AttitudeTrace_TurnsWithTheOrbitAsTheDrawDoes()
        {
            string p = Positioner();
            string trace = Body(p, "private static bool TryResolveOrbitAttitudeForTrace(");
            Assert.Contains("if (framedCheckpoint || turnBack.ConicTurn(segment) != null) GhostPlaybackLogic.TryResolveTailPlanetTurn( "
                + "body, ResolveCheckpointOrbitTurnSeconds(turnBack, segment.bodyName), out turn);", trace);
            Assert.Contains("expected = turn.ApplyRotation(ghostRot);", trace);
            Assert.Contains("activeLoopTurnBack.ConicTurn(segment) != null) planetTurnSeconds = "
                + "ResolveCheckpointOrbitTurnSeconds(activeLoopTurnBack, segment.bodyName).Seconds;",
                Body(p, "void PositionGhostFromOrbit("));
        }

        /// <summary>Review C2: the distance / zone query passes the ghost state to every orbit
        /// resolver, which turns with the same rule the placement uses.</summary>
        [Fact]
        public void PositionQuery_ReadsTheSameTurnAsThePlacement()
        {
            string p = Positioner();
            string query = Body(p, "internal bool TryResolvePlaybackWorldPosition(");
            Assert.Contains("TryResolveOrbitTailWorldPosition( traj, playbackUT, index * 10000, out worldPos, state, coastLeadSeconds)", query);
            Assert.Contains("index * 10000 + CoastBridgePlayback.FlightOrbitCacheOffset, out worldPos, state)", query);
            Assert.Contains("TryResolveOrbitWorldPosition( traj.OrbitSegments, playbackUT, index * 10000, out worldPos, state, coastLeadSeconds, traj)", query);
            string rule = Body(p, "private static double ResolveQueryLandingRiderTurnSeconds(");
            Assert.Contains("GhostPlaybackLogic.ResolveLandingRiderTurnSeconds( riderState.landingTurnRiderBody, bodyName, drawnUT, "
                + "riderState.landingTurnRiderLiveUT, riderState.bodyFixedShiftSeconds)", rule);
            string begin = Body(p, "private void BeginLandingRiderTurn(");
            Assert.Contains("GhostPlaybackLogic.ResolveLandingRiderTurnSeconds( riderBody, riderBody, drawnUT, "
                + "state.landingTurnRiderLiveUT, state.bodyFixedShiftSeconds)", begin);
            Assert.Contains("BeginLandingRiderTurn(state, drawnUT);", Body(p, "private void BeginLoopTurnBack("));
            string endScope = Body(p, "private void EndLoopTurnBack(");
            Assert.Contains("activeLandingRiderBody = null;", endScope);
            Assert.Contains("activeLandingRiderTurnSeconds = 0.0;", endScope);
        }

        /// <summary>Review C3: the engine stamps a rider before it renders it, on the span-clock
        /// instance, clears the scope in a finally, and a state created inside the scope is
        /// stamped at creation.</summary>
        [Fact]
        public void Engine_StampsTheRiderBeforeTheRender_AndAtStateCreation()
        {
            string loop = Read("Ghost", "GhostPlaybackEngine.LoopPlayback.cs");
            string debris = Body(loop, "internal bool TryUpdateLoopSyncedDebris(");
            int resolve = debris.IndexOf("landingRiderBody = GhostPlaybackLogic.ResolveLandingTurnRiderBody( "
                + "parentUnit.ArrivalTurnSource, traj.RecordingId, parentCycle);", StringComparison.Ordinal);
            int scope = debris.IndexOf("SetLandingRiderScope(state, landingRiderBody, ctx.currentUT);", StringComparison.Ordinal);
            Assert.True(resolve >= 0 && scope > resolve, "the rider body is resolved, then the scope opens");
            int render = debris.IndexOf("RenderInRangeGhost(", scope, StringComparison.Ordinal);
            int clear = debris.IndexOf("finally { landingRiderScopeBody = null; ClearDrawnShiftScope(); }", scope, StringComparison.Ordinal);
            Assert.True(render > scope && clear > render, "the scope wraps the render and is cleared in a finally");
            Assert.Equal(1, Count(debris, "SetLandingRiderScope("));

            string turnBack = Read("Ghost", "GhostPlaybackEngine.LoopTurnBack.cs");
            Assert.Contains("GhostPlaybackLogic.StampLandingTurnRider(state, landingRiderScopeBody, landingRiderScopeLiveUT);",
                Body(turnBack, "private void StampNewStateLoopTurnBack("));
            string begin = Body(turnBack, "private void BeginLoopTurnBackScope(");
            Assert.Contains("landingRiderScopeBody = null;", begin);
            Assert.Contains("GhostPlaybackLogic.StampLandingTurnRider(primary, null, liveUT);", begin);
            Assert.Contains("landingRiderScopeBody = null;", Body(turnBack, "private void EndLoopTurnBackScope("));
            string spawn = Read("Ghost", "GhostPlaybackEngine.SpawnDestroy.cs");
            Assert.Contains("StampNewStateLoopTurnBack(state);", Body(spawn, "private GhostPlaybackState CreatePendingSpawnState("));
        }

        /// <summary>Review C8: the Space Center scene draws no loop-synced debris and reads no
        /// rider stamp, so its tail turn keeps today's value.</summary>
        [Fact]
        public void SpaceCenter_ReadsNoRiderStamp()
        {
            string dir = Path.Combine(SourceDir(), "Controllers");
            string[] ksc = Directory.GetFiles(dir, "ParsekKSC*.cs");
            Assert.NotEmpty(ksc);
            foreach (string file in ksc)
            {
                string text = CodeOnly(SourceTextCache.ReadAllText(file));
                foreach (string name in new[] { "landingTurnRider", "ResolveLandingTurnRiderBody", "ResolveLandingRiderTurnSeconds", "LoopSyncParentIdx" })
                    Assert.False(text.Contains(name), Path.GetFileName(file) + " names " + name);
            }
        }

        // Blanks line and block comments; keeps string and char literals.
        private static string CodeOnly(string src)
        {
            var sb = new StringBuilder(src.Length);
            int i = 0;
            while (i < src.Length)
            {
                char c = src[i];
                char next = i + 1 < src.Length ? src[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i < src.Length && src[i] != '\n') { sb.Append(' '); i++; }
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    while (i < src.Length && !(src[i] == '*' && i + 1 < src.Length && src[i + 1] == '/'))
                    { sb.Append(src[i] == '\n' ? '\n' : ' '); i++; }
                    if (i < src.Length) { sb.Append("  "); i += 2; }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    bool verbatim = c == '"' && i > 0 && src[i - 1] == '@';
                    sb.Append(c); i++;
                    while (i < src.Length && src[i] != quote)
                    {
                        if (!verbatim && src[i] == '\\' && i + 1 < src.Length) { sb.Append(src[i]).Append(src[i + 1]); i += 2; continue; }
                        if (src[i] == '\n' && !verbatim) break;
                        sb.Append(src[i]); i++;
                    }
                    if (i < src.Length) { sb.Append(src[i]); i++; }
                    continue;
                }
                sb.Append(c); i++;
            }
            return sb.ToString();
        }
    }
}
