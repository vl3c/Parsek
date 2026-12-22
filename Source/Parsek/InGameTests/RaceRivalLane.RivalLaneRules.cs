using System.Collections;
using System.Globalization;

namespace Parsek.InGameTests
{
    // The rival lane's rules on an engine of their own: what the policy does around a ghost's life.
    public partial class RaceRivalLane
    {
        private const int RivalMaxBuildFrames = 240;

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "RivalPlaybackPolicy on an engine of its own, playing a RivalFlight made from one of the save's own recordings: nothing held and no next piece, the ghost is built and is destroyed in the frame its flight is over, no vessel is added, and a disposed policy no longer acts")]
        public IEnumerator RivalPolicyOnTestEngine()
        {
            Recording own = FirstOwnRecordingForARival();
            if (own == null)
            {
                InGameAssert.Skip(NeedsOwnRecording);
                yield break;
            }
            RivalFlight flight = RivalFlightWithoutPayload(own);
            InGameAssert.IsTrue(flight.AttachPayload(PayloadCopyOf(own), CoastBridgePlayback.LiveBodies, out string reason),
                "The payload must attach, got " + reason);
            var list = new IPlaybackTrajectory[] { flight };
            var flags = new[]
            {
                new TrajectoryPlaybackFlags { recordingId = flight.RecordingId, chainEndUT = flight.EndUT },
            };

            int vessels = FlightGlobals.Vessels.Count;
            var engine = new GhostPlaybackEngine(new GhostSeamHandoverInGameTests.FixedPositioner());
            var policy = new RivalPlaybackPolicy(engine);
            try
            {
                InGameAssert.IsNull(engine.ResolveChainNextIndex, "No next piece to hand over to");
                InGameAssert.IsTrue(engine.IsGhostHeld == null || !engine.IsGhostHeld(0), "Nothing is held");

                int frames = 0;
                while (frames < RivalMaxBuildFrames && !RivalGhostIsBuilt(engine))
                {
                    engine.UpdatePlayback(list, flags, RivalFrameAt(own.Points[0].ut));
                    frames++;
                    yield return null;
                }
                InGameAssert.IsTrue(RivalGhostIsBuilt(engine), "The rival's ghost was never built");

                engine.UpdatePlayback(list, flags, RivalFrameAt(flight.EndUT + 1.0));
                InGameAssert.AreEqual(0, engine.ghostStates.Count, "The ghost goes in the frame its flight is over");
                yield return null;
                InGameAssert.AreEqual(vessels, FlightGlobals.Vessels.Count, "A rival's ending adds no vessel");

                policy.Dispose();
                engine.ghostStates[0] = new GhostPlaybackState { vesselName = flight.VesselName };
                engine.IsGhostHeld = idx => true;
                engine.UpdatePlayback(list, flags, RivalFrameAt(flight.EndUT + 2.0));
                InGameAssert.AreEqual(1, engine.ghostStates.Count, "A disposed policy must leave the ghost alone");
                ParsekLog.Info(LandedTag, "RaceRivalLane rival policy OK: source=" + own.RecordingId
                    + " buildFrames=" + frames.ToString(CultureInfo.InvariantCulture));
            }
            finally
            {
                policy.Dispose();
                engine.Dispose();
            }
        }

        private static bool RivalGhostIsBuilt(GhostPlaybackEngine engine)
            => engine.ghostStates.TryGetValue(0, out GhostPlaybackState state) && state?.ghost != null;

        private static FrameContext RivalFrameAt(double ut)
            => new FrameContext
            {
                currentUT = ut,
                warpRate = 1f,
                protectedIndex = -1,
                protectedLoopCycleIndex = -1,
                autoLoopIntervalSeconds = 120.0,
            };
    }
}
