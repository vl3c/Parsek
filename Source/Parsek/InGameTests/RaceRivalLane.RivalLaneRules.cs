using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    // The rival lane's rules on an engine of their own: what the policy does around a ghost's
    // life, and which flights a frame plays, leaves out and opens.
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
            var engine = new GhostPlaybackEngine(new GhostSeamHandoverInGameTests.FixedPositioner(),
                new ParsekFlightRivalLane.DiagnosticsSink());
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

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "RivalLaneFrame over a RivalFlight made from one of the save's own recordings: before, inside and after its window, without and with its payload, shown and hidden; what it opens is what it waits for")]
        public void RivalFrameFlagsAndOpens()
        {
            Recording own = FirstOwnRecordingForARival();
            if (own == null)
            {
                InGameAssert.Skip(NeedsOwnRecording);
                return;
            }
            const double lead = 60.0;
            RivalFlight flight = RivalFlightWithoutPayload(own);
            var flights = new[] { flight };
            var flags = new TrajectoryPlaybackFlags[1];
            var verdicts = new RivalLaneVerdict[1];
            var opens = new List<RivalFlight>();
            string hidden = null;

            void Expect(double ut, RivalLaneVerdict verdict, string when)
            {
                RivalLaneFrame.ComputeFlags(flights, ut, lead, p => p != hidden, flags, verdicts);
                RivalLaneFrame.SelectOpens(flights, ut, lead, p => p != hidden, 1, opens);
                InGameAssert.AreEqual(verdict, verdicts[0], when);
                InGameAssert.AreEqual(verdict != RivalLaneVerdict.Play, flags[0].skipGhost, when + ": skipped");
                InGameAssert.AreEqual(verdict == RivalLaneVerdict.Pending ? 1 : 0, opens.Count, when + ": opened");
                InGameAssert.IsFalse(flags[0].needsSpawn, when + ": a rival never asks for a vessel");
            }

            double recorded = own.Points[0].ut;
            Expect(flight.StartUT - lead - 1.0, RivalLaneVerdict.OutsideWindow, "Long before the flight");
            Expect(flight.StartUT - lead + 1.0, RivalLaneVerdict.Pending, "Just before the flight, not opened");
            Expect(recorded, RivalLaneVerdict.Pending, "During the flight, not opened");
            Expect(flight.EndUT + 1.0, RivalLaneVerdict.OutsideWindow, "After the flight, never opened");

            InGameAssert.IsTrue(flight.AttachPayload(PayloadCopyOf(own), CoastBridgePlayback.LiveBodies, out string reason),
                "The payload must attach, got " + reason);
            Expect(recorded, RivalLaneVerdict.Play, "During the flight, opened");
            Expect(flight.EndUT + 1.0, RivalLaneVerdict.Play, "Past its end the engine ends an opened flight");
            hidden = flight.Header.PlayerId;
            Expect(recorded, RivalLaneVerdict.Hidden, "The rival is hidden");
            ParsekLog.Info(LandedTag, "RaceRivalLane rival frame OK: source=" + own.RecordingId);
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
