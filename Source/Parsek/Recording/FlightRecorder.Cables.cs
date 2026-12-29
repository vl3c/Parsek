using System;
using System.Collections.Generic;

namespace Parsek
{
    // Lines and cables of mods between two parts (CableTrack; design section 4.17).
    public partial class FlightRecorder
    {
        private readonly CableRecorder cableRecorder = new CableRecorder();
        private Func<uint, bool> isShipRecorded;

        private void CheckCables(Vessel v)
        {
            // What the recording already says, when this recorder goes on with one.
            List<SegmentEvent> written = null;
            string activeId = ActiveTree?.ActiveRecordingId;
            if (!string.IsNullOrEmpty(activeId) && ActiveTree.Recordings.TryGetValue(activeId, out Recording active))
                written = active?.SegmentEvents;
            if (isShipRecorded == null) isShipRecorded = pid => ActiveTree != null && ActiveTree.IsRecordingShip(pid);
            cableRecorder.Poll(v, isShipRecorded, written, SegmentEvents, Planetarium.GetUniversalTime(), "Recorder");
        }
    }
}
