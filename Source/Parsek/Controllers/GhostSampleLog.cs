using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>One ghost on one rendered frame, as the game has it (<see cref="GhostSampler"/>).</summary>
    internal struct DrawnGhostSample
    {
        internal int Frame;
        internal double LiveUT;
        /// <summary>The id of the drawn row, the recorded id behind it and its tree.</summary>
        internal string RowId, RecordingId, TreeId;
        internal long Cycle;
        /// <summary>The recorded time the placement was made for.</summary>
        internal double DrawnUT;
        internal string Body;
        internal double Latitude, Longitude, Altitude, BodyRadius;
        /// <summary>The mesh exists, and it is switched on in the scene.</summary>
        internal bool Built, Active;
        internal int VisibleParts, AttachedParts, Renderers;
        internal bool InView;
        internal double OriginMeters;
        internal string Hidden;
        internal string IconMode, IconRule;
        internal double IconMeters;
        internal bool LinePainted;
        internal uint NearPid;
        internal double NearMeters;
    }

    /// <summary>
    /// The pure half of the ghost sampler: which trees it follows, when a frame is written, and the lines of the file
    /// (docs/dev/design-autotest-autorun-hooks.md, "Ghost samples"). One JSON object on each line, invariant numbers.
    /// </summary>
    internal sealed class GhostSampleLog
    {
        /// <summary><c>all</c>, or tree ids separated by commas. Unset or empty: no sampling.</summary>
        internal const string EnvVarName = "PARSEK_GHOST_SAMPLES";
        internal const string FileName = "parsek-ghost-samples.jsonl";
        internal const string All = "all";
        internal const int FormatVersion = 1;
        /// <summary>Real seconds between two frames on which every followed ghost is written.</summary>
        internal const float StepSeconds = 0.5f;
        internal const long MaxFileBytes = 64L * 1024 * 1024;
        /// <summary>Lines of frames between two steps, for one ghost and copy: a ghost that jumps on every frame must not
        /// fill the file.</summary>
        internal const int MaxChangeLines = 400;
        internal const double JumpMeters = 100.0;

        private readonly HashSet<string> trees;

        private GhostSampleLog(HashSet<string> trees) => this.trees = trees;

        /// <summary>The log for a value of <see cref="EnvVarName"/>, null when it asks for nothing.</summary>
        internal static GhostSampleLog For(string value)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (string part in (value ?? string.Empty).Split(','))
                if (part.Trim().Length > 0)
                    ids.Add(part.Trim());
            return ids.Count == 0 ? null : new GhostSampleLog(ids.Contains(All) ? null : ids);
        }

        internal bool Follows(string treeId) => trees == null || (treeId != null && trees.Contains(treeId));

        internal string Followed => trees == null ? All : string.Join(",", new List<string>(trees).ToArray());

        // ------------------------------------------------------------------ when a frame is written

        private sealed class Track
        {
            internal DrawnGhostSample Last;
            internal bool HasLast, LastWritten, HasStep;
            internal double[] At, Step;
            internal double StepSeconds;
            internal int ChangeLines;
            internal int SeenFrame;
        }

        private readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>(StringComparer.Ordinal);

        /// <summary>
        /// Takes one ghost of this frame. <paramref name="previous"/> is the frame before when it was not written and this one
        /// shows a change (mesh switched, another body, a step that does not follow from the last one): both sides of a
        /// change are in the file, one frame apart. Null when this frame needs no line outside the regular step.
        /// </summary>
        internal string Take(in DrawnGhostSample now, bool regular, out DrawnGhostSample? previous)
        {
            previous = null;
            string key = now.RowId + "|" + now.Cycle.ToString(CultureInfo.InvariantCulture);
            if (!tracks.TryGetValue(key, out Track t))
                tracks[key] = t = new Track();
            string why = regular ? "step" : null;
            double[] at = now.Active && now.Body != null ? BodyFixed(now) : null;
            double[] step = null;
            double seconds = 0.0;
            string change = null;
            if (!t.HasLast)
                change = "first";
            else if (t.Last.Active != now.Active || t.Last.Built != now.Built)
                change = "shown";
            else if (!string.Equals(t.Last.Body, now.Body, StringComparison.Ordinal))
                change = "body";
            else if (at != null && t.At != null)
            {
                seconds = now.LiveUT - t.Last.LiveUT;
                step = new[] { at[0] - t.At[0], at[1] - t.At[1], at[2] - t.At[2] };
                if (t.HasStep && IsJump(t.Step, t.StepSeconds, step, seconds))
                    change = "jump";
            }
            if (change != null && t.ChangeLines < MaxChangeLines)
            {
                t.ChangeLines++;
                why = change;
                if (t.HasLast && !t.LastWritten)
                    previous = t.Last;
            }
            t.Last = now;
            t.LastWritten = why != null;
            t.HasLast = true;
            t.At = at;
            // A paused frame says nothing of the speed: keep the last one.
            if (step == null || seconds > 0.0)
            {
                t.HasStep = step != null;
                t.Step = step;
                t.StepSeconds = seconds;
            }
            t.SeenFrame = now.Frame;
            return why;
        }

        /// <summary>Forgets the ghosts that were not taken on <paramref name="frame"/> and hands them out: they are gone.</summary>
        internal List<DrawnGhostSample> Gone(int frame)
        {
            List<DrawnGhostSample> gone = null;
            foreach (KeyValuePair<string, Track> t in tracks)
                if (t.Value.SeenFrame != frame)
                    (gone = gone ?? new List<DrawnGhostSample>()).Add(t.Value.Last);
            if (gone != null)
                foreach (DrawnGhostSample g in gone)
                    tracks.Remove(g.RowId + "|" + g.Cycle.ToString(CultureInfo.InvariantCulture));
            return gone;
        }

        /// <summary>Whether a step differs from the one before it, for its time, by more than the way a ship turns.</summary>
        internal static bool IsJump(double[] before, double beforeSeconds, double[] step, double seconds)
        {
            if (!(beforeSeconds > 0.0) || !(seconds >= 0.0))
                return false;
            double k = seconds / beforeSeconds, off = 0.0, went = 0.0;
            for (int i = 0; i < 3; i++)
            {
                off += (step[i] - before[i] * k) * (step[i] - before[i] * k);
                went += before[i] * k * before[i] * k;
            }
            return Math.Sqrt(off) > Math.Max(JumpMeters, 0.25 * Math.Sqrt(went));
        }

        private static double[] BodyFixed(in DrawnGhostSample s)
        {
            double r = s.BodyRadius + s.Altitude, la = s.Latitude * Math.PI / 180.0, lo = s.Longitude * Math.PI / 180.0;
            return new[] { r * Math.Cos(la) * Math.Cos(lo), r * Math.Cos(la) * Math.Sin(lo), r * Math.Sin(la) };
        }

        // ------------------------------------------------------------------ the lines

        internal static string GhostLine(in DrawnGhostSample s, string why)
        {
            var b = new Line("g").Put("n", s.Frame).Put("ut", s.LiveUT, "F6").Put("id", s.RowId);
            if (!string.Equals(s.RowId, s.RecordingId, StringComparison.Ordinal))
                b.Put("rec", s.RecordingId);
            b.Put("tree", s.TreeId).Put("c", s.Cycle).Put("rut", s.DrawnUT, "F6").Put("body", s.Body);
            // Without a mesh in the scene there is no place to read: the scene moves on when a watch ends, and what is switched off is
            // not moved with it, so it would be read where the player's own ship is.
            if (s.Body != null && s.Active)
                b.Put("lat", s.Latitude, "F9").Put("lon", s.Longitude, "F9").Put("alt", s.Altitude, "F3").Put("org", s.OriginMeters, "F0");
            b.Put("built", s.Built ? 1 : 0).Put("on", s.Active ? 1 : 0);
            if (s.VisibleParts >= 0)
                b.Put("parts", s.VisibleParts).Put("of", s.AttachedParts).Put("rend", s.Renderers).Put("seen", s.InView ? 1 : 0);
            if (s.Hidden != null)
                b.Put("hid", s.Hidden);
            if (s.IconMode != null)
                b.Put("icon", s.IconMode).Put("rule", s.IconRule).Put("iconM", s.IconMeters, "F1").Put("line", s.LinePainted ? 1 : 0);
            if (s.NearPid != 0)
                b.Put("nearPid", s.NearPid).Put("nearM", s.NearMeters, "F2");
            return b.Put("why", why).End();
        }

        /// <summary>One line, its fields in the order they are put.</summary>
        internal sealed class Line
        {
            private readonly StringBuilder text = new StringBuilder(256);

            internal Line(string kind) => text.Append("{\"k\":\"").Append(kind).Append('"');

            private StringBuilder Key(string key) => text.Append(",\"").Append(key).Append("\":");

            internal Line Put(string key, long value)
            {
                Key(key).Append(value.ToString(CultureInfo.InvariantCulture));
                return this;
            }

            internal Line Put(string key, double value, string format)
            {
                Key(key).Append(double.IsNaN(value) || double.IsInfinity(value) ? "null" : value.ToString(format, CultureInfo.InvariantCulture));
                return this;
            }

            internal Line Put(string key, string value)
            {
                Key(key);
                if (value == null)
                {
                    text.Append("null");
                    return this;
                }
                text.Append('"');
                foreach (char c in value)
                {
                    if (c == '"' || c == '\\')
                        text.Append('\\').Append(c);
                    else if (c < ' ' || c > '~')
                        text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        text.Append(c);
                }
                text.Append('"');
                return this;
            }

            internal string End() => text.Append('}').ToString();
        }
    }
}
