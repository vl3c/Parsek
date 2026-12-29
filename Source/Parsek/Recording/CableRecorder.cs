using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Writes the lines and cables of one recorded ship or kerbal into its recording
    /// (<see cref="CableTrack"/>, design section 4.17). One per recorder, for the ship in focus and for
    /// each one in the background. A cable is written once: by the recording of the mod's own first end
    /// (the kerbal of a safety line, the winch or pipe part of a KAS link), else, when that ship is not recorded, by the other end's.
    /// </summary>
    internal sealed class CableRecorder
    {
        private readonly Dictionary<string, OpenCable> open = new Dictionary<string, OpenCable>(StringComparer.Ordinal);
        private readonly List<CableState> now = new List<CableState>();
        private bool looked;
        private int seenRead = -1;

        /// <summary>A new recording begins: nothing is written in it yet.</summary>
        internal void Reset()
        {
            open.Clear();
            looked = false;
            seenRead = -1;
        }

        /// <param name="isRecorded">Is the ship with this persistentId recorded in the same flight now?</param>
        /// <param name="written">The events the recording already has when this recorder goes on with one; may be null.</param>
        /// <returns>True when it added an event.</returns>
        internal bool Poll(Vessel v, Func<uint, bool> isRecorded, List<SegmentEvent> written, List<SegmentEvent> into, double ut, string tag)
        {
            if (v == null || !LiveCables.Installed) return false;
            List<LiveCable> cables = LiveCables.At(ut, out int read);
            if (looked && read == seenRead) return false;
            seenRead = read;

            bool firstLook = !looked;
            if (firstLook)
            {
                looked = true;
                TakeWritten(written, ut);
            }
            if (cables.Count == 0 && open.Count == 0) return false;

            now.Clear();
            for (int i = 0; i < cables.Count; i++)
            {
                LiveCable c = cables[i];
                if (c.shipA == v)
                    now.Add(c.SeenFrom(true));
                else if (c.shipB == v && !isRecorded(c.shipA.persistentId))
                    now.Add(c.SeenFrom(false));
            }
            int before = into.Count;
            if (CableTrack.Update(open, now, ut, firstLook, into) == 0) return false;
            for (int i = before; i < into.Count; i++)
                ParsekLog.Info(tag, string.Format(CultureInfo.InvariantCulture,
                    "Cable: {0} ship='{1}' pid={2} ut={3:F2} {4}",
                    into[i].type, v.vesselName, v.persistentId, ut, into[i].details));
            return true;
        }

        private void TakeWritten(List<SegmentEvent> written, double ut)
        {
            Dictionary<string, CableState> left = CableTrack.OpenAtEnd(written);
            if (left == null) return;
            foreach (KeyValuePair<string, CableState> kv in left)
                open[kv.Key] = new OpenCable { state = kv.Value, lastWriteUT = ut, unseen = true, unseenSinceUT = ut };
        }
    }
}
