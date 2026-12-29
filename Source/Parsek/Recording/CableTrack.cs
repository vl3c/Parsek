using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One end of a line or cable: a point on a part, or a kerbal's backpack.</summary>
    internal struct CableEnd
    {
        /// <summary>The part's persistentId.</summary>
        public uint partPid;
        /// <summary>On an EVA kerbal's backpack; <see cref="pos"/> and <see cref="normal"/> are unset.</summary>
        public bool backpack;
        /// <summary>The clip point in the part's own frame, metres.</summary>
        public Vector3 pos;
        /// <summary>The way the cable leaves the part there, in the part's own frame.</summary>
        public Vector3 normal;
    }

    /// <summary>One line, cable or pipe as it hangs. The near end is on the ship or kerbal whose recording says so.</summary>
    internal struct CableState
    {
        /// <summary>The mod it is from (<see cref="CableTrack.KspTethers"/>).</summary>
        public string mod;
        /// <summary>A kerbal's safety line, not a cable between two parts.</summary>
        public bool line;
        /// <summary>Metres of rope between the ends.</summary>
        public float length;
        /// <summary>It hangs under gravity (on the ground, in the air); false: it floats.</summary>
        public bool hangs;
        public CableEnd near;
        public CableEnd far;
        /// <summary>The ship at the far end: its persistentId and launch guid (null when unknown).</summary>
        public uint farShipPid;
        public string farShipGuid;
        /// <summary>What draws it, as "part name/renderer name" (<see cref="CableTrack.Kas"/>); null for KSP Tethers.</summary>
        public string look;
        /// <summary>The part named in <see cref="look"/> is the far end: its own ship was not recorded.</summary>
        public bool lookIsFar;
        /// <summary>It was clipped on now; false when the event only says again what already hung.</summary>
        public bool isNew;
    }

    /// <summary>What the recorder knows of one cable it has written as hanging.</summary>
    internal sealed class OpenCable
    {
        internal CableState state;
        internal double lastWriteUT;
        /// <summary>Read back from the recording and not seen in the game yet.</summary>
        internal bool unseen;
        internal double unseenSinceUT;
    }

    /// <summary>One moment of a recording's cable events (<see cref="CableTrack.Read"/>).</summary>
    internal struct CableSample
    {
        public double ut;
        public bool released;
        public string key;
        public CableState state;
    }

    /// <summary>
    /// The lines and cables mods hang between two parts (design:
    /// docs/parsek-flight-recorder-design.md section 4.17). A recording holds only changes: a
    /// <see cref="SegmentEventType.CableHeld"/> when one is clipped on or its length changed by a
    /// step, a <see cref="SegmentEventType.CableReleased"/> when it is gone. Each event has all that
    /// is needed to draw the cable, and what hangs is said again where a recording starts, so one
    /// recording is enough for its end of it. Pure: no live KSP calls.
    /// </summary>
    internal static class CableTrack
    {
        internal const string KspTethers = "tethers";
        /// <summary>Kerbal Attachment System: pipes, winch cables and hoses. They are always straight.</summary>
        internal const string Kas = "kas";

        /// <summary>A change of length is written from this many metres, or this share of the length
        /// when that is more: a kerbal's line pays out all the time he moves away.</summary>
        internal const float LengthStepMeters = 0.5f;
        internal const float LengthStepShare = 0.08f;
        internal const double MinIntervalSeconds = 0.5;
        /// <summary>A change between hanging and floating is written at most this often: a kerbal who
        /// hops is on the ground and off it all the time.</summary>
        internal const double HangIntervalSeconds = 3.0;
        /// <summary>A mod finds the ends of a saved cable again some time after a load. One that has not
        /// come back after this long is gone.</summary>
        internal const double ComeBackSeconds = 5.0;
        /// <summary>The drawn length goes over to the next recorded one in the last second before it.</summary>
        internal const double LengthEaseSeconds = 1.0;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal static bool IsCableEvent(SegmentEventType type)
            => type == SegmentEventType.CableHeld || type == SegmentEventType.CableReleased;

        /// <summary>The event tells of no act: a cable that hung already, or one that paid out.</summary>
        internal static bool IsRestatement(SegmentEvent e)
            => e.type == SegmentEventType.CableHeld && TryParse(e.details, out CableState s) && !s.isNew;

        // ------------------------------------------------------------------ details codec

        internal static string Format(CableState s)
        {
            return "mod=" + (s.mod ?? "")
                + ";kind=" + (s.line ? "line" : "cable")
                + ";len=" + s.length.ToString("0.##", ic)
                + ";hangs=" + (s.hangs ? "1" : "0")
                + ";near=" + FormatEnd(s.near)
                + ";far=" + FormatEnd(s.far)
                + ";farShip=" + s.farShipPid.ToString(ic) + ":" + (s.farShipGuid ?? "")
                + (string.IsNullOrEmpty(s.look) ? "" : ";look=" + s.look + (s.lookIsFar ? ";from=far" : ""))
                + (s.isNew ? ";new=1" : "");
        }

        internal static string FormatRelease(string key) => "cable=" + (key ?? "");

        /// <summary>The same cable in every event of one recording.</summary>
        internal static string KeyOf(CableState s)
            => (s.mod ?? "") + "|" + FormatEnd(s.near) + "|" + FormatEnd(s.far);

        private static string FormatEnd(CableEnd e)
        {
            return e.partPid.ToString(ic) + ":"
                + (e.backpack ? "backpack" : FormatVector(e.pos) + ":" + FormatVector(e.normal));
        }

        private static string FormatVector(Vector3 v)
            => v.x.ToString("0.###", ic) + "," + v.y.ToString("0.###", ic) + "," + v.z.ToString("0.###", ic);

        /// <summary>Reads <see cref="Format"/>. False when an end or the length is missing or not a number.</summary>
        internal static bool TryParse(string details, out CableState s)
        {
            s = default(CableState);
            if (string.IsNullOrEmpty(details)) return false;
            bool near = false, far = false, length = false;
            foreach (string field in details.Split(';'))
            {
                int eq = field.IndexOf('=');
                if (eq <= 0) continue;
                string val = field.Substring(eq + 1);
                switch (field.Substring(0, eq))
                {
                    case "mod": s.mod = val; break;
                    case "kind": s.line = val == "line"; break;
                    case "len": length = TryFloat(val, out s.length); break;
                    case "hangs": s.hangs = val == "1"; break;
                    case "near": near = TryParseEnd(val, out s.near); break;
                    case "far": far = TryParseEnd(val, out s.far); break;
                    case "look": s.look = val; break;
                    case "from": s.lookIsFar = val == "far"; break;
                    case "new": s.isNew = val == "1"; break;
                    case "farShip":
                        int colon = val.IndexOf(':');
                        uint.TryParse(colon >= 0 ? val.Substring(0, colon) : val, NumberStyles.None, ic, out s.farShipPid);
                        s.farShipGuid = colon >= 0 && colon + 1 < val.Length ? val.Substring(colon + 1) : null;
                        break;
                }
            }
            return near && far && length && s.length > 0f && !string.IsNullOrEmpty(s.mod);
        }

        private static bool TryParseEnd(string raw, out CableEnd e)
        {
            e = default(CableEnd);
            string[] parts = raw.Split(':');
            if (parts.Length < 2 || !uint.TryParse(parts[0], NumberStyles.None, ic, out e.partPid) || e.partPid == 0u)
                return false;
            if (parts[1] == "backpack")
            {
                e.backpack = true;
                return true;
            }
            return parts.Length == 3 && TryVector(parts[1], out e.pos) && TryVector(parts[2], out e.normal);
        }

        private static bool TryVector(string raw, out Vector3 v)
        {
            v = Vector3.zero;
            string[] parts = raw.Split(',');
            return parts.Length == 3 && TryFloat(parts[0], out v.x) && TryFloat(parts[1], out v.y)
                && TryFloat(parts[2], out v.z);
        }

        private static bool TryFloat(string raw, out float v)
            => float.TryParse(raw, NumberStyles.Float, ic, out v) && !float.IsNaN(v) && !float.IsInfinity(v);

        // ------------------------------------------------------------------ recording

        /// <summary>The cables a list of events leaves hanging, by key; null when there are none.</summary>
        internal static Dictionary<string, CableState> OpenAtEnd(List<SegmentEvent> events)
        {
            Dictionary<string, CableState> open = null;
            if (events == null) return null;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].type == SegmentEventType.CableHeld)
                {
                    if (!TryParse(events[i].details, out CableState s)) continue;
                    if (open == null) open = new Dictionary<string, CableState>(StringComparer.Ordinal);
                    open[KeyOf(s)] = s;
                }
                else if (events[i].type == SegmentEventType.CableReleased && open != null
                    && TryParseRelease(events[i].details, out string key))
                    open.Remove(key);
            }
            return open != null && open.Count > 0 ? open : null;
        }

        internal static bool TryParseRelease(string details, out string key)
        {
            key = null;
            if (details == null || !details.StartsWith("cable=", StringComparison.Ordinal)) return false;
            key = details.Substring("cable=".Length);
            return key.Length > 0;
        }

        /// <summary>
        /// Writes what changed between the cables written as hanging (<paramref name="open"/>, updated)
        /// and those that hang now. Returns how many events it added.
        /// </summary>
        /// <param name="firstLook">The first look of a recorder at its ship: what hangs is no news.</param>
        internal static int Update(Dictionary<string, OpenCable> open, List<CableState> now, double ut,
            bool firstLook, List<SegmentEvent> into)
        {
            int added = 0;
            for (int i = 0; i < now.Count; i++)
            {
                CableState s = now[i];
                string key = KeyOf(s);
                if (open.TryGetValue(key, out OpenCable known))
                {
                    known.unseen = false;
                    if (!IsStep(known, s, ut)) continue;
                }
                else
                {
                    s.isNew = !firstLook;
                    open[key] = known = new OpenCable();
                }
                known.state = s;
                known.state.isNew = false;
                known.lastWriteUT = ut;
                into.Add(new SegmentEvent { ut = ut, type = SegmentEventType.CableHeld, details = Format(s) });
                added++;
            }

            List<string> gone = null;
            foreach (KeyValuePair<string, OpenCable> kv in open)
            {
                if (Contains(now, kv.Key)) continue;
                if (kv.Value.unseen && ut - kv.Value.unseenSinceUT < ComeBackSeconds) continue;
                (gone ?? (gone = new List<string>())).Add(kv.Key);
            }
            for (int i = 0; gone != null && i < gone.Count; i++)
            {
                open.Remove(gone[i]);
                into.Add(new SegmentEvent { ut = ut, type = SegmentEventType.CableReleased, details = FormatRelease(gone[i]) });
                added++;
            }
            return added;
        }

        private static bool Contains(List<CableState> now, string key)
        {
            for (int i = 0; i < now.Count; i++)
                if (KeyOf(now[i]) == key) return true;
            return false;
        }

        private static bool IsStep(OpenCable known, CableState s, double ut)
        {
            CableState was = known.state;
            // The far part went over to another ship, by an undock or a dock.
            if (was.farShipPid != s.farShipPid || !string.Equals(was.farShipGuid, s.farShipGuid, StringComparison.Ordinal))
                return true;
            double since = ut - known.lastWriteUT + 1e-6;
            if (was.hangs != s.hangs && since >= HangIntervalSeconds) return true;
            float step = Math.Max(LengthStepMeters, was.length * LengthStepShare);
            return Math.Abs(was.length - s.length) >= step && since >= MinIntervalSeconds;
        }

        /// <summary>
        /// After a recording is cut at <paramref name="splitUT"/>, what still hangs at the cut is said
        /// again at the start of the second piece. Returns how many cables that were.
        /// </summary>
        internal static int SeedSecondPieceAtSplit(List<SegmentEvent> first, List<SegmentEvent> second, double splitUT)
        {
            if (second == null) return 0;
            Dictionary<string, CableState> open = OpenAtEnd(first);
            if (open == null) return 0;
            int added = 0;
            foreach (KeyValuePair<string, CableState> kv in open)
            {
                if (SaysSo(second, kv.Key, splitUT)) continue;
                CableState s = kv.Value;
                s.isNew = false;
                second.Insert(added++, new SegmentEvent { ut = splitUT, type = SegmentEventType.CableHeld, details = Format(s) });
            }
            return added;
        }

        /// <summary>The list already tells at <paramref name="ut"/> whether the cable hangs.</summary>
        private static bool SaysSo(List<SegmentEvent> events, string key, double ut)
        {
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].ut > ut || !IsCableEvent(events[i].type)) continue;
                if (events[i].type == SegmentEventType.CableReleased
                        ? TryParseRelease(events[i].details, out string gone) && gone == key
                        : TryParse(events[i].details, out CableState s) && KeyOf(s) == key)
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ playback

        /// <summary>The cable events of a recording, by UT; null when there are none.</summary>
        internal static List<CableSample> Read(List<SegmentEvent> events, out int unreadable)
        {
            unreadable = 0;
            List<CableSample> samples = null;
            for (int i = 0; events != null && i < events.Count; i++)
            {
                SegmentEvent e = events[i];
                if (!IsCableEvent(e.type)) continue;
                var sample = new CableSample { ut = e.ut, released = e.type == SegmentEventType.CableReleased };
                if (sample.released ? !TryParseRelease(e.details, out sample.key) : !TryParse(e.details, out sample.state))
                {
                    unreadable++;
                    continue;
                }
                if (!sample.released) sample.key = KeyOf(sample.state);
                if (samples == null) samples = new List<CableSample>();
                // In order of UT; events of one moment keep the order they were written in.
                int at = samples.Count;
                while (at > 0 && samples[at - 1].ut > sample.ut) at--;
                samples.Insert(at, sample);
            }
            return samples;
        }

        /// <summary>
        /// The cables that hang at <paramref name="ut"/>, into <paramref name="into"/>. A function of the
        /// UT alone, so a loop or a jump shows the same.
        /// </summary>
        internal static void Evaluate(List<CableSample> samples, double ut, List<CableSample> into)
        {
            into.Clear();
            if (samples == null || double.IsNaN(ut)) return;
            int i = 0;
            for (; i < samples.Count && samples[i].ut <= ut; i++)
            {
                int at = IndexOf(into, samples[i].key);
                if (samples[i].released)
                {
                    if (at >= 0) into.RemoveAt(at);
                }
                else if (at >= 0) into[at] = samples[i];
                else into.Add(samples[i]);
            }
            for (; into.Count > 0 && i < samples.Count && samples[i].ut < ut + LengthEaseSeconds; i++)
            {
                int at = IndexOf(into, samples[i].key);
                if (at < 0 || samples[i].released) continue;
                CableSample was = into[at];
                double start = Math.Max(was.ut, samples[i].ut - LengthEaseSeconds);
                float t = samples[i].ut > start ? (float)((ut - start) / (samples[i].ut - start)) : 0f;
                if (t <= 0f) continue;
                was.state.length += (samples[i].state.length - was.state.length) * Math.Min(1f, t);
                into[at] = was;
                break;
            }
        }

        private static int IndexOf(List<CableSample> samples, string key)
        {
            for (int i = 0; i < samples.Count; i++)
                if (string.Equals(samples[i].key, key, StringComparison.Ordinal)) return i;
            return -1;
        }
    }
}
