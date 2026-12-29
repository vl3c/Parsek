using System.Globalization;

namespace Parsek
{
    public enum SegmentEventType
    {
        ControllerChange  = 0,  // controlling part changed (e.g. probe core switched)
        ControllerDisabled = 1, // controller lost (destroyed, no power, etc.)
        ControllerEnabled = 2,  // controller regained
        CrewLost          = 3,  // crew member lost (death, EVA exit handled elsewhere)
        CrewTransfer      = 4,  // crew member moved between parts
        PartDestroyed     = 5,  // part destroyed while vessel stays connected
        PartRemoved       = 6,  // part removed (e.g. inventory removal) without split
        PartAdded         = 7,  // part added (e.g. inventory placement) without merge
        TimeJump          = 8,  // discrete UT skip preserving physics bubble geometry
        FlagPickedUp      = 9,  // the recorded EVA kerbal took a planted flag down (details: FlagPickUp.FormatDetails)
        CrossBodyTeleport = 10, // the recorded vessel was teleported to another body (details: CrossBodyTeleportMarker.FormatDetails)
        // Additive members (no format bump: an older build carries the raw int through the binary
        // sidecar; its ghosting-trigger and switch-segment gates read an unknown type as a change).
        HeldPartPose      = 11, // the EVA kerbal holds a part it is placing, at this pose (details: HeldPartTrack.FormatPose)
        HeldPartReleased  = 12, // the EVA kerbal let go of the held part (details: HeldPartTrack.FormatRelease)
        CableHeld         = 13, // a line or cable of a mod hangs between two parts, like this (details: CableTrack.Format)
        CableReleased     = 14  // that line or cable is gone (details: CableTrack.FormatRelease)
    }

    public struct SegmentEvent
    {
        public double ut;
        public SegmentEventType type;
        public string details;  // Type-specific data. Null means no details (not empty string).

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "SegmentEvent type={0} ut={1:F2} details={2}", type, ut, details ?? "none");
        }
    }
}
