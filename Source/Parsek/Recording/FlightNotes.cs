using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What a <see cref="FlightNote"/> says of the flown ship. Saved by its name: a member is never renamed or used for something else.</summary>
    internal enum FlightNoteKind
    {
        /// <summary>A kind of a newer Parsek: kept and written back, read by nobody.</summary>
        Unknown,

        // Of a moment.
        /// <summary>Tonnes as its first recording began, launch clamps left out; written for a launch only.</summary>
        LaunchWeight,
        /// <summary>The same moment, in funds, as the game prices it with what is in its tanks and containers.</summary>
        LaunchValue,
        /// <summary>Tonnes as it came into an orbit, or as a recording began in one.</summary>
        OrbitWeight,
        OrbitValue,
        OrbitParts,
        /// <summary>Tonnes once it has been down for 10 s after a flight, or as it was left before that.</summary>
        LandedWeight,
        /// <summary>How fast it sank right before it touched ground or water after a flight, in metres a second.</summary>
        Touchdown,

        // The best so far.
        /// <summary>Held for one second.</summary>
        GForce,
        /// <summary>Of its running engines, in kN.</summary>
        Thrust,
        /// <summary>Extended and whole, in space; a pod's own is none.</summary>
        Antennas,
        /// <summary>Of a thermometer, in kelvin.</summary>
        Hottest,
        Coldest,
        /// <summary>Of a barometer, in kPa.</summary>
        Pressure,
        /// <summary>Of a gravity detector, in metres a second squared.</summary>
        Gravity,
        /// <summary>Metres from the middle of the home world while it has a connection to it.</summary>
        Signal,
        /// <summary>The share of ore (0 to 1) under a running drill.</summary>
        Ore,
        /// <summary>Science one antenna sent without a break, before the difficulty setting.</summary>
        Transmission,
    }

    /// <summary>One thing that only the running game knows of the flown ship, with its date. Never changed once it is in a list.</summary>
    internal struct FlightNote
    {
        internal FlightNoteKind Kind;
        internal double UT;
        internal double Value;
        /// <summary>The world it was at; null when none is known.</summary>
        internal string World;
        /// <summary>Of an <see cref="FlightNoteKind.Unknown"/> one, as it was saved.</summary>
        internal string KindName;

        /// <summary>Kept to a hundredth of a second and six digits, so that it reads back as the same number and takes little room.</summary>
        internal static FlightNote Of(FlightNoteKind kind, double ut, double value, string world)
        {
            return new FlightNote { Kind = kind, UT = Math.Floor(ut * 100) / 100, Value = SixDigits(value), World = string.IsNullOrEmpty(world) ? null : world };
        }

        internal static double SixDigits(double value)
        {
            if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
                return value;
            int digits = 5 - (int)Math.Floor(Math.Log10(Math.Abs(value)));
            double scale = Math.Pow(10, Math.Abs(digits));
            return digits >= 0 ? Math.Round(value * scale) / scale : Math.Round(value / scale) * scale;
        }

        internal FlightNote At(double ut)
        {
            FlightNote moved = this;
            moved.UT = ut;
            return moved;
        }
    }

    /// <summary>
    /// Pure operations on <see cref="Recording.FlightNotes"/>: in UT order, at most <see cref="MaxOfAKind"/> of a kind; null for none.
    /// What is noted is only ever added to, so a flight cut at any date keeps what was true of the part before the cut.
    /// </summary>
    internal static class FlightNoteList
    {
        internal const int MaxOfAKind = 32;

        /// <summary>The kinds of which only the best counts: each note of one is better than those before it.</summary>
        internal static bool IsBest(FlightNoteKind kind) => kind >= FlightNoteKind.GForce;

        internal static bool Beats(FlightNoteKind kind, double value, double than)
        {
            return double.IsNaN(than) || (kind == FlightNoteKind.Coldest ? value < than : value > than);
        }

        /// <summary>Adds a note by its date. True when its kind was full and had to be thinned.</summary>
        internal static bool Insert(ref List<FlightNote> list, FlightNote note)
        {
            if (list == null)
                list = new List<FlightNote>();
            int at = list.Count;
            while (at > 0 && list[at - 1].UT > note.UT)
                at--;
            list.Insert(at, note);
            return Thin(list, note.Kind);
        }

        /// <summary>The best note of a kind; null for none.</summary>
        internal static FlightNote? Best(List<FlightNote> list, FlightNoteKind kind)
        {
            FlightNote? best = null;
            for (int i = 0; i < (list?.Count ?? 0); i++)
            {
                if (list[i].Kind == kind && Beats(kind, list[i].Value, best?.Value ?? double.NaN))
                    best = list[i];
            }
            return best;
        }

        internal static List<FlightNote> Copy(List<FlightNote> source) => source != null && source.Count > 0 ? new List<FlightNote>(source) : null;

        /// <summary>Split carry: the notes from <paramref name="splitUT"/> on go to the returned list.</summary>
        internal static List<FlightNote> SplitAtUT(ref List<FlightNote> first, double splitUT)
        {
            if (first == null || first.Count == 0)
                return null;
            List<FlightNote> later = first.FindAll(n => n.UT >= splitUT);
            if (later.Count == 0)
                return null;
            List<FlightNote> kept = first.FindAll(n => !(n.UT >= splitUT));
            first = kept.Count > 0 ? kept : null;
            return later;
        }

        /// <summary>Merge carry: the notes of both, by date.</summary>
        internal static List<FlightNote> Concat(List<FlightNote> target, List<FlightNote> absorbed)
        {
            List<FlightNote> merged = Copy(target);
            for (int i = 0; i < (absorbed?.Count ?? 0); i++)
                Insert(ref merged, absorbed[i]);
            return merged;
        }

        /// <summary>Drops every note later than <paramref name="cutoffUT"/>: the clock went back.</summary>
        internal static bool TrimPastUT(List<FlightNote> list, double cutoffUT)
        {
            return list != null && !double.IsNaN(cutoffUT) && list.RemoveAll(n => n.UT > cutoffUT) > 0;
        }

        /// <summary>Moves every note later than <paramref name="endUT"/> onto it: the recording lost a quiet tail, and what was measured stands.</summary>
        internal static void ClampPastUT(List<FlightNote> list, double endUT)
        {
            if (list == null || double.IsNaN(endUT))
                return;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].UT > endUT)
                    list[i] = list[i].At(endUT);
            }
        }

        /// <summary>
        /// A full kind loses notes until it fits. Of a best: those that are none (two recordings became one), then every second one, never the
        /// last. Of a moment: the lowest, never the first, which says what the ship was as it got there.
        /// </summary>
        private static bool Thin(List<FlightNote> list, FlightNoteKind kind)
        {
            if (kind == FlightNoteKind.Unknown || Count(list, kind) <= MaxOfAKind)
                return false;
            if (!IsBest(kind))
            {
                int first = list.FindIndex(n => n.Kind == kind), lowest = -1;
                for (int i = first + 1; i < list.Count; i++)
                {
                    if (list[i].Kind == kind && (lowest < 0 || list[i].Value < list[lowest].Value))
                        lowest = i;
                }
                list.RemoveAt(lowest);
                return true;
            }
            double best = double.NaN;
            list.RemoveAll(n =>
            {
                if (n.Kind != kind)
                    return false;
                if (!Beats(kind, n.Value, best))
                    return true;
                best = n.Value;
                return false;
            });
            int left = Count(list, kind);
            if (left > MaxOfAKind)
                list.RemoveAll(n => n.Kind == kind && --left % 2 == 1);
            return true;
        }

        internal static int Count(List<FlightNote> list, FlightNoteKind kind)
        {
            int count = 0;
            for (int i = 0; i < (list?.Count ?? 0); i++)
            {
                if (list[i].Kind == kind)
                    count++;
            }
            return count;
        }
    }
}
