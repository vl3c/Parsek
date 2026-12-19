using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    public class DebrisFilterTests
    {
        // ShouldRecordDebris thresholds: partCount >= 3 OR mass >= 0.5t

        [Fact]
        public void SinglePartLowMass_NotRecorded()
        {
            Assert.False(ParsekFlight.ShouldRecordDebris(1, 0.1f));
        }

        [Fact]
        public void TwoPartsLowMass_NotRecorded()
        {
            Assert.False(ParsekFlight.ShouldRecordDebris(2, 0.3f));
        }

        [Fact]
        public void ZeroPartsZeroMass_NotRecorded()
        {
            Assert.False(ParsekFlight.ShouldRecordDebris(0, 0f));
        }

        [Fact]
        public void ThreeParts_Recorded()
        {
            // Meets part count threshold even with low mass
            Assert.True(ParsekFlight.ShouldRecordDebris(3, 0.1f));
        }

        [Fact]
        public void ManyParts_Recorded()
        {
            Assert.True(ParsekFlight.ShouldRecordDebris(10, 0.01f));
        }

        [Fact]
        public void HeavySinglePart_Recorded()
        {
            // Meets mass threshold even with one part (e.g., spent SRB)
            Assert.True(ParsekFlight.ShouldRecordDebris(1, 0.5f));
        }

        [Fact]
        public void HeavyMultiPart_Recorded()
        {
            Assert.True(ParsekFlight.ShouldRecordDebris(5, 2.0f));
        }

        [Fact]
        public void JustBelowBothThresholds_NotRecorded()
        {
            Assert.False(ParsekFlight.ShouldRecordDebris(2, 0.49f));
        }

        [Fact]
        public void AtExactPartThreshold_Recorded()
        {
            Assert.True(ParsekFlight.ShouldRecordDebris(3, 0f));
        }
            // ---- separated on purpose (owner ruling 2026-12-12) ----

        // catches: a staged heat shield (one part, 0.1 t) skipped as trivial debris, so its
        // fall under the parachutes has no ghost.
        [Fact]
        public void SmallPieceSeparatedOnPurpose_Recorded()
        {
            Assert.False(ParsekFlight.ShouldRecordDebris(1, 0.1f, 0, separatedOnPurpose: false));
            Assert.True(ParsekFlight.ShouldRecordDebris(1, 0.1f, 0, separatedOnPurpose: true));
        }

        private const uint ShieldPid = 4242u;
        private const double SplitUT = 1000.0;

        private static PartEvent Decoupled(uint pid, double ut, DecoupleFireState state)
        {
            return DecoupleFire.With(FlightRecorder.BuildDecoupledPartEvent(pid, "HeatShield1", ut), state);
        }

        private static bool OnPurpose(BranchPointType type, string cause, params PartEvent[] events)
        {
            return ParsekFlight.IsSeparatedOnPurpose(type, cause, new List<PartEvent>(events),
                new HashSet<uint> { ShieldPid }, SplitUT, SplitUT + 0.02);
        }

        // catches: a decoupler-fired separation (staging, an action group) not read as on purpose.
        [Fact]
        public void DecouplerFiredForThePiece_OnPurpose()
        {
            Assert.True(OnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                Decoupled(ShieldPid, SplitUT, DecoupleFireState.Fired)));
        }

        // catches: a part freed by an explosion (Part.Die decouples each child, no stage
        // separation) or a released launch clamp read as on purpose because the coalescer
        // calls the window DECOUPLE.
        [Fact]
        public void DecoupledButNoDecouplerFired_NotOnPurpose()
        {
            Assert.False(OnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                Decoupled(ShieldPid, SplitUT, DecoupleFireState.NotFired)));
            Assert.False(OnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                Decoupled(ShieldPid, SplitUT, DecoupleFireState.Unrecorded)));
        }

        // catches: a fired decouple of ANOTHER part (or of the same part at another time)
        // lending its intent to a crash fragment.
        [Fact]
        public void FiredEventOfAnotherPartOrTime_NotOnPurpose()
        {
            Assert.False(OnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                Decoupled(ShieldPid + 1, SplitUT, DecoupleFireState.Fired)));
            Assert.False(OnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                Decoupled(ShieldPid, SplitUT - 5.0, DecoupleFireState.Fired)));
            Assert.False(OnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                Decoupled(ShieldPid, SplitUT + 5.0, DecoupleFireState.Fired)));
        }

        // catches: a staged piece inside a window that a crash split escalated to a Breakup
        // losing its intent (the decoupler fired for this piece all the same).
        [Fact]
        public void FiredPieceInsideABreakupWindow_OnPurpose()
        {
            Assert.True(OnPurpose(BranchPointType.Breakup, null,
                Decoupled(ShieldPid, SplitUT + 0.01, DecoupleFireState.Fired)));
        }

        // catches: a pre-attached docking port's clicked Undock (no decoupler module fires) read
        // as a crash fragment; a broken-off joint read as on purpose.
        [Fact]
        public void UndockWindowOnPurpose_BrokeOffNot()
        {
            Assert.True(OnPurpose(BranchPointType.JointBreak, "UNDOCK"));
            Assert.False(OnPurpose(BranchPointType.JointBreak, CrashCoalescer.BrokeOffSplitCause));
            Assert.False(OnPurpose(BranchPointType.Breakup, "UNDOCK"));
        }

        [Fact]
        public void NoEventsOrNoParts_NotOnPurpose()
        {
            Assert.False(ParsekFlight.IsSeparatedOnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                null, new HashSet<uint> { ShieldPid }, SplitUT, SplitUT));
            Assert.False(ParsekFlight.IsSeparatedOnPurpose(BranchPointType.JointBreak, "DECOUPLE",
                new List<PartEvent> { Decoupled(ShieldPid, SplitUT, DecoupleFireState.Fired) },
                new HashSet<uint>(), SplitUT, SplitUT));
        }
    }
}
