using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Every production method that turns a value back into a <see cref="Recording"/> (<c>as</c>,
    /// <c>is</c>, a cast), read from the compiled IL. A rival's flight (<see cref="RivalFlight"/>) is
    /// an <see cref="IPlaybackTrajectory"/> and never a Recording, so each such read gives a rival the
    /// "not a recording" answer without a compile error or a log line: some of them keep a rival out
    /// of the player's own state, some lose a detail of its ghost. The table says which; a new site
    /// reds until someone decides.
    /// </summary>
    public class TrajectoryRecordingCastGateTests
    {
        // "keeps out": the miss is what protects the player's own state. "not run": the rival lane does
        // not reach it. "handled": the rival has its own answer. "accepted loss": a detail of a rival's
        // ghost is not drawn.
        private static readonly Dictionary<string, string> Sites = new Dictionary<string, string>
        {
            { "BreakupCarriedParts.OfEnding", "not run: the rival engine has no resolver, so the whole ship explodes (todo MP-RIVAL-BREAKUP-WHOLE-SHIP)" },
            { "CoastBridgePlayback.Bridges", "handled: a rival's bridges are in its OrbitSegments (RivalCoastHoles)" },
            { "CoastBridgePlayback.PlaybackOrbitSegments", "handled: returns the rival's OrbitSegments, bridges included" },
            { "GhostHeldPart.Apply", "accepted loss: a part a rival kerbal carries in hand is not drawn" },
            { "GhostIconPlacementPass.ResolveFinalPose", "not run: looks the icon up in the committed list first" },
            { "GhostIconPlacementPass.ResolvePose", "not run: looks the icon up in the committed list first" },
            { "GhostMapPresence.IsMaterializedForMapPresence", "not run: own map presence; rivals have their own" },
            { "GhostMapPresence.ResolveGhostProtoPresenceTerminal", "not run: own map presence; rivals have their own" },
            { "GhostMapPresence.ResolveLiveSegmentBearingChainTip", "not run: own map presence; rivals have their own" },
            { "GhostMapPresence.RunFlightMapStateVectorUpdatePass", "not run: own map presence; rivals have their own" },
            { "GhostMapPresence.TryDecideMapPresenceInputGate", "not run: own map presence; rivals have their own" },
            { "GhostMapPresence.TryDecideMapPresenceMaterializedGate", "not run: own map presence; rivals have their own" },
            { "GhostMapPresence.TryDecideTerminalFallbackGate", "not run: own map presence; rivals have their own" },
            { "GhostMapPresence.TryHoldPlacedForTerminalRealSpawn", "not run: own map presence; rivals have their own" },
            { "GhostPlaybackLogic.ApplyFlagPickUps", "keeps out: a pick-up removes real flags and is saved" },
            { "GhostPlaybackLogic.IsLockedStation", "not run: a rival's flight is never part of a loop" },
            { "GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording", "accepted loss: an engine already hot when a later piece of a flight starts begins cold" },
            { "GhostPlaybackLogic.ResolveTimelineEndFlagWalkUT", "keeps out: only the flag walk's end, and a rival has no flag events" },
            { "GhostPlaybackLogic.SettlePersistedGlowLevels", "not used as a flight: only words a log line; the history lookup it calls is listed above" },
            { "GroundPartPlacement.IsCommittedPlacedPartMember", "accepted loss: a placed ground part appears at its first sample, not at its placement" },
            { "LoopTails.JumpsTo", "not run: a rival's flight is never part of a loop" },
            { "LoopTurnBackBodies.Unwrap", "not run: a rival's flight is never part of a loop" },
            { "ParsekFlightGhostPositioner.OrbitJoinOf", "accepted loss: where the recorded points meet a stored orbit a rival's ship is not moved onto the points" },
            { "ParsekFlightGhostPositioner.TryPositionContinuationCoast", "accepted loss: where the recorded points meet a stored orbit a rival's ship is not moved onto the points" },
            { "ParsekFlightGhostPositioner.TryResolveOrbitPlace", "accepted loss: where the recorded points meet a stored orbit a rival's ship is not moved onto the points" },
            { "ParsekPlaybackPolicy.MayCompletionSpawn", "not run: the own lane's policy; a rival never becomes a vessel" },
            { "RecordedRelativeAnchorPoseResolver.TryFindFocusRecording", "keeps out: falls to a lookup by id, which a rival's paired id never answers; no relative section reaches it" },
            { "ReaimPlaybackResolver.TailDigest", "not run: a rival's flight is never part of a loop" },
            { "Recording.CreateReadViewWithTrackSections", "not a trajectory: clones a Recording" },
            { "Recording.CreateShipRow", "not a trajectory: clones a Recording" },
        };

        private static List<string> FoundSites()
        {
            const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.DeclaredOnly;
            Type[] types;
            try { types = typeof(Recording).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            var found = new List<string>();
            foreach (Type t in types)
            {
                if ((t.Namespace ?? "").StartsWith("Parsek.InGameTests", StringComparison.Ordinal))
                    continue;
                foreach (MethodBase m in t.GetMethods(All).Cast<MethodBase>().Concat(t.GetConstructors(All)))
                    if (IlFieldWriteWalk.CastTargets(m).Contains(typeof(Recording)))
                        found.Add(SourceName(t, m));
            }
            return found.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        }

        // Generated closures and iterators are named after the method they came from
        // (<Method>b__0 in a <>c class, MoveNext in <Method>d__1).
        private static string SourceName(Type type, MethodBase method)
        {
            string name = method.Name;
            while (type.DeclaringType != null && type.Name.StartsWith("<", StringComparison.Ordinal))
            {
                if (type.Name[1] != '>')
                    name = type.Name;
                type = type.DeclaringType;
            }
            int close = name.StartsWith("<", StringComparison.Ordinal) ? name.IndexOf('>') : -1;
            return type.Name + "." + (close > 1 ? name.Substring(1, close - 1) : name);
        }

        [Fact]
        public void EveryCastBackToARecording_IsClassifiedForRivals()
        {
            List<string> found = FoundSites();
            Assert.True(found.Except(Sites.Keys).Count() == 0,
                "New casts back to a Recording. A rival's flight is not one, so say in Sites what it gets here: "
                + string.Join(", ", found.Except(Sites.Keys)));
            Assert.True(Sites.Keys.Except(found).Count() == 0,
                "Listed sites with no cast any more; drop them: " + string.Join(", ", Sites.Keys.Except(found)));
        }

        private static object PlantedCast(IPlaybackTrajectory traj)
        {
            Func<object> inClosure = () => traj as Recording;
            return inClosure();
        }

        [Fact]
        public void TheScan_SeesACast_AndNotAPassThrough()
        {
            Type closure = GetType().GetNestedTypes(BindingFlags.NonPublic).Single(t => t.GetMethods(
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Any(m => m.Name.StartsWith("<PlantedCast>", StringComparison.Ordinal)));
            MethodInfo body = closure.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.DeclaredOnly).Single(m => m.Name.StartsWith("<PlantedCast>", StringComparison.Ordinal));
            Assert.Contains(typeof(Recording), IlFieldWriteWalk.CastTargets(body));
            Assert.Equal(GetType().Name + ".PlantedCast", SourceName(closure, body));

            Assert.DoesNotContain(typeof(Recording), IlFieldWriteWalk.CastTargets(
                GetType().GetMethod(nameof(PlantedCast), BindingFlags.NonPublic | BindingFlags.Static)));
            Assert.Null(PlantedCast(new MockTrajectory()));
        }
    }
}
