using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Records paint that changes in flight: one <see cref="PartEventType.PartRepainted"/> for each finished
    /// repaint, dated when its last change was made, never one for each step of a colour slider. Shared by
    /// the active and the background recorder, one object each; on a ship with no paint module a poll is one
    /// null check.
    /// <para>What the replay shows without another event is read from the recording itself (its last repaint
    /// of the part, else its start snapshot), so a new recorder that finds the part painted otherwise (after
    /// time warp, a load or a switch) writes the difference, and no start seed is needed.</para>
    /// </summary>
    internal sealed class PartPaintPoll
    {
        /// <summary>A repaint is finished when nothing changed for this long.</summary>
        internal const double SettleSeconds = 1.0;
        internal const double PollSeconds = 0.25;

        internal sealed class Track
        {
            internal string Recorded;
            internal string Pending;
            internal double PendingSinceUT;
        }

        private sealed class PaintedPart
        {
            internal Part Part;
            internal List<string> Names;
            internal List<PartModule> Modules;
            internal BaseField[][] Fields;
            internal string[][] Last;
            internal ModulePartVariants Variants;
            internal string LastVariant;
            internal string Text;
        }

        private List<PaintedPart> parts;
        private readonly Dictionary<uint, Track> tracks = new Dictionary<uint, Track>();
        private double lastPollUT = double.NaN;

        internal bool HasParts => parts != null;

        /// <summary>Finds the ship's parts with a paint module. Called where the recorders collect their
        /// other modules; what is known of a part that stays is kept.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Collect(Vessel v)
        {
            parts = null;
            if (v == null || v.parts == null) return;
            foreach (Part part in v.parts)
            {
                PaintedPart found = part == null ? null : Read(part);
                if (found == null) continue;
                if (parts == null) parts = new List<PaintedPart>();
                parts.Add(found);
            }
        }

        internal void Forget()
        {
            tracks.Clear();
            lastPollUT = double.NaN;
        }

        private static PaintedPart Read(Part part)
        {
            PaintedPart found = null;
            for (int m = 0; part.Modules != null && m < part.Modules.Count; m++)
            {
                PartModule module = part.Modules[m];
                PartPaintRow row = module == null ? null : PartPaint.RowOf(module.moduleName);
                if (row == null) continue;
                if (found == null)
                    found = new PaintedPart { Part = part, Names = new List<string>(), Modules = new List<PartModule>() };
                found.Names.Add(row.Module);
                found.Modules.Add(module);
                if (row.WithVariant) found.Variants = part.FindModuleImplementing<ModulePartVariants>();
            }
            if (found == null) return null;
            found.Fields = new BaseField[found.Names.Count][];
            found.Last = new string[found.Names.Count][];
            for (int m = 0; m < found.Names.Count; m++)
            {
                string[] keys = PartPaint.RowOf(found.Names[m]).Keys;
                found.Fields[m] = new BaseField[keys.Length];
                found.Last[m] = new string[keys.Length];
                for (int k = 0; k < keys.Length; k++) found.Fields[m][k] = found.Modules[m].Fields[keys[k]];
            }
            return found;
        }

        // The text is made again only when one of the strings behind it is another one.
        private static string TextOf(PaintedPart p)
        {
            bool changed = p.Text == null;
            for (int m = 0; m < p.Fields.Length; m++)
                for (int k = 0; k < p.Fields[m].Length; k++)
                {
                    string now = p.Fields[m][k]?.GetValue(p.Modules[m]) as string;
                    if (ReferenceEquals(now, p.Last[m][k])) continue;
                    p.Last[m][k] = now;
                    changed = true;
                }
            string variant = p.Variants != null ? p.Variants.SelectedVariant?.Name : null;
            if (!ReferenceEquals(variant, p.LastVariant))
            {
                p.LastVariant = variant;
                changed = true;
            }
            if (changed)
                p.Text = PartPaint.TextOf(p.Names, (m, key) =>
                    p.Last[m][Array.IndexOf(PartPaint.RowOf(p.Names[m]).Keys, key)], variant);
            return p.Text;
        }

        /// <summary>Reads the ship's paint and appends each finished repaint to <paramref name="events"/>.
        /// <paramref name="recording"/> is what is saved of the flight so far; <paramref name="events"/> may be
        /// its own list or the recorder's.</summary>
        internal void Poll(Vessel v, double ut, Recording recording, List<PartEvent> events, string logTag)
        {
            if (parts == null) return;
            // A clock that went back (a load) polls at once.
            if (ut >= lastPollUT && ut - lastPollUT < PollSeconds) return;
            lastPollUT = ut;
            PollParts(v, ut, recording, events, logTag, finish: false);
        }

        /// <summary>The recording ends: a repaint still settling is finished now.</summary>
        internal void Finish(Vessel v, double ut, Recording recording, List<PartEvent> events, string logTag)
        {
            if (parts != null) PollParts(v, ut, recording, events, logTag, finish: true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void PollParts(Vessel v, double ut, Recording recording, List<PartEvent> events, string logTag, bool finish)
        {
            foreach (PaintedPart p in parts)
            {
                if (p.Part == null || p.Part.vessel != v) continue;
                uint pid = p.Part.persistentId;
                string now = TextOf(p);
                if (!tracks.TryGetValue(pid, out Track track))
                    tracks[pid] = track = new Track { Recorded = Shown(recording, events, pid) ?? now };
                PartEvent? evt = Step(track, pid, now, ut, finish);
                if (!evt.HasValue) continue;
                events.Add(evt.Value);
                ParsekLog.Info(logTag, $"Part event: PartRepainted '{p.Part.partInfo?.name ?? "unknown"}' " +
                    $"pid={pid.ToString(CultureInfo.InvariantCulture)} " +
                    $"ut={evt.Value.ut.ToString("F2", CultureInfo.InvariantCulture)} paint={now}");
            }
        }

        /// <summary>Pure: the event of a repaint that settled at this poll, or null.</summary>
        internal static PartEvent? Step(Track track, uint pid, string now, double ut, bool finish)
        {
            if (PartPaint.Same(now, track.Recorded))
            {
                track.Pending = null;
                return null;
            }
            if (track.Pending != now)
            {
                track.Pending = now;
                track.PendingSinceUT = ut;
            }
            if (!finish && ut - track.PendingSinceUT < SettleSeconds) return null;
            track.Recorded = now;
            track.Pending = null;
            return new PartEvent
            {
                ut = track.PendingSinceUT, partPersistentId = pid, eventType = PartEventType.PartRepainted, partName = now,
            };
        }

        /// <summary>Pure: the paint a replay of the recording shows on the part at its end so far; null when
        /// the recording says nothing (no snapshot yet, a part it does not hold, a mod installed since).</summary>
        internal static string Shown(Recording recording, List<PartEvent> own, uint pid)
        {
            PartEvent? last = null;
            Take(recording?.PartEvents);
            if (!ReferenceEquals(own, recording?.PartEvents)) Take(own);
            if (last.HasValue) return last.Value.partName;
            string id = pid.ToString(CultureInfo.InvariantCulture);
            ConfigNode[] saved = recording?.GhostVisualSnapshot?.GetNodes("PART");
            for (int i = 0; saved != null && i < saved.Length; i++)
                if (saved[i].GetValue("persistentId") == id) return PartPaint.TextOf(saved[i]);
            return null;

            void Take(List<PartEvent> events)
            {
                for (int i = 0; events != null && i < events.Count; i++)
                    if (events[i].eventType == PartEventType.PartRepainted && events[i].partPersistentId == pid
                        && (!last.HasValue || events[i].ut >= last.Value.ut)) last = events[i];
            }
        }
    }
}
