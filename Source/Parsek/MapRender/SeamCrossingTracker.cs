using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.MapRender
{
    /// <summary>
    /// The census of jumps at sphere-of-influence changes, measured at the change itself: when a
    /// ghost's drawn orbit changes its body, how far apart are the end of the orbit it was drawn on
    /// and the start of the orbit it is drawn on now, both read at the recorded instant of the change?
    /// One rule covers an arrival, a departure, a change between moons and a hand-over to the vessel's
    /// next recording. <see cref="SeamEndpointOracle"/> predicts an arrival from the leg before it;
    /// this reports what the map drew.
    ///
    /// <para>Pure: the positions, sphere radii and recording links come through
    /// <see cref="IGeometry"/> (<c>MapRenderProbe.SeamCrossing.cs</c> in the game). The caller feeds
    /// every ghost once per frame through <see cref="Observe"/>, after <see cref="BeginFrame"/>. A
    /// change it saw but could not measure is counted <c>unmeasured</c> with a reason, never clean, so
    /// <c>measured=N jumps=0 unmeasured=0</c> means N changes were checked and none jumped.
    /// Report-only: a jump writes a census line, never an anomaly.</para>
    /// </summary>
    internal sealed class SeamCrossingTracker
    {
        /// <summary>The largest gap, as a fraction of the smaller sphere of the two bodies, that is
        /// still a clean change: the slack of <see cref="SeamEndpointOracle.DefaultRatioTolerance"/>
        /// (a healthy recorded seam reads under 5e-4).</summary>
        internal const double CleanRatio = SeamEndpointOracle.DefaultRatioTolerance - 1.0;

        /// <summary>How far (seconds) an orbit may be read past its own leg and still stand for it: a
        /// recorded hole between two legs, or a frame step across a change with no recorded instant.
        /// Leaving out the other body's pull for this long moves a point near the sphere of any stock
        /// body by under a fifth of <see cref="CleanRatio"/>.</summary>
        internal const double MaxReadPastLegSeconds = 600.0;

        /// <summary>Drawn frames the orbit may keep the old body, or a clock that cannot be told, after
        /// the recorded change before the change is counted as not measured (the orbit follows the
        /// ghost's clock, and a re-used map vessel its new recording, a frame or two late).</summary>
        internal const int LateBodyChangeFrames = 30;

        private const int MaxStates = 512;

        internal const string VerdictClean = "clean";
        internal const string VerdictPhaseLocked = "phase-locked";
        internal const string VerdictJump = "jump";
        internal const string VerdictUnmeasured = "unmeasured";

        internal const string WhySeveralSeams = "several-seams-in-step";
        internal const string WhyOldLeg = "old-leg-not-drawn";
        internal const string WhyNewLeg = "new-leg-not-drawn";
        internal const string WhyBodies = "bodies-differ-from-recording";
        internal const string WhyRecordedGap = "recorded-gap";
        internal const string WhyNoRecordedSeam = "no-recorded-seam";
        internal const string WhyReaimed = "reaimed-seam-instant-unknown";
        internal const string WhyBodyNotChanged = "body-not-changed";
        internal const string WhyNotDrawnAfter = "not-drawn-after-seam";
        internal const string WhyNoGeometry = "no-geometry";
        internal const string WhyOrbitClock = "orbit-clock-unknown";

        /// <summary>One ghost on one frame.</summary>
        internal struct Sample
        {
            internal uint Pid;
            internal string RecId;
            /// <summary>The ghost's launch (<see cref="SeamCycleTokens"/>): another value is another
            /// flight, and a body change across it is a loop restart.</summary>
            internal string Cycle;
            /// <summary>The recorded instant the ghost shows.</summary>
            internal double HeadUT;
            /// <summary>Live clock minus <see cref="HeadUT"/>.</summary>
            internal double Shift;
            /// <summary>The ghost's live orbit, its epoch as it stands: on the live clock once the
            /// icon drive has moved it by <see cref="Shift"/>, on the recorded clock before that
            /// (the first frame of a map vessel, or of a new orbit on it).</summary>
            internal OrbitSegment Conic;
            /// <summary>The orbit the map is to draw, epoch on the recorded clock; null when none is
            /// known this frame.</summary>
            internal OrbitSegment? Seed;
            /// <summary>What to add to a recorded instant to read <see cref="Conic"/> there; NaN when
            /// its epoch is on neither clock. Set by the tracker.</summary>
            internal double ReadShift;
            /// <summary>The map shows the ghost on <see cref="Conic"/> this frame. False for a ghost
            /// placed from its recorded points, or with neither its icon nor its line on the orbit.</summary>
            internal bool OnConic;
            /// <summary>The ghost's loop unit is re-aimed: its legs do not meet at the recorded instants.</summary>
            internal bool Reaimed;
            internal IReadOnlyList<OrbitSegment> Segments;
        }

        /// <summary>One body change, measured or not.</summary>
        internal struct Crossing
        {
            internal uint Pid;
            internal string RecId;
            internal string Cycle;
            internal string FromBody;
            internal string ToBody;
            internal string Verdict;
            /// <summary>Why it was not measured; null when it was.</summary>
            internal string Why;
            internal double GapMeters;
            internal string SoiBody;
            internal double SoiMeters;
            internal double Ratio;
            internal double Tolerance;
            /// <summary>The recorded instant both orbits were read at.</summary>
            internal double RecordedUT;
            internal double Shift;
            /// <summary>True when that instant is the recorded body change, false when it is the
            /// frame the change was drawn on.</summary>
            internal bool AtRecordedSeam;
            internal bool Reaimed;
            /// <summary>The recording the ghost of the old leg replayed, when it is another one.</summary>
            internal string FromRecId;
        }

        internal interface IGeometry
        {
            /// <summary>Distance between <paramref name="oldConic"/> read at
            /// <paramref name="oldReadUT"/> and <paramref name="newConic"/> read at
            /// <paramref name="newReadUT"/>, each around its body where that body is at
            /// <paramref name="liveUT"/>. False when either cannot be read.</summary>
            bool TryGapMeters(OrbitSegment oldConic, double oldReadUT,
                OrbitSegment newConic, double newReadUT, double liveUT, out double meters);

            /// <summary>The body's sphere of influence, metres; not finite for the Sun.</summary>
            double SoiRadius(string bodyName);

            /// <summary>The part of the gap, over the body's sphere, that a loop held in the
            /// PhaseLock band leaves at <paramref name="shift"/> by design; 0 when it is not held.</summary>
            double PhaseLockAllowance(string bodyName, double shift);

            /// <summary>Does the vessel of <paramref name="oldRecId"/> fly on in
            /// <paramref name="newRecId"/>?</summary>
            bool ContinuesInto(string oldRecId, string newRecId);
        }

        private sealed class GhostTrack
        {
            /// <summary>The last frame the ghost was drawn on its orbit.</summary>
            internal Sample Drawn;
            internal bool HasDrawn;
            internal double HeadSeen;
            internal int LateFrames;
            internal bool Gone;

            /// <summary>The hand-over from the vessel's previous recording is still to be judged:
            /// <see cref="From"/> is that recording's last drawn frame.</summary>
            internal bool HandOverPending;
            internal Sample From;
            /// <summary>The next recording has taken over from this ghost: one hand-over, one count.
            /// </summary>
            internal bool HandedOver;

            /// <summary>Changes up to this recorded instant are already counted, the last of them into
            /// <see cref="CountedBody"/>: an orbit that turns to it later is not another change.</summary>
            internal double CountedUpTo = double.NegativeInfinity;
            internal string CountedBody;
        }

        private readonly IGeometry geometry;
        private readonly Dictionary<uint, GhostTrack> states = new Dictionary<uint, GhostTrack>();
        private readonly List<uint> pidScratch = new List<uint>();
        private readonly SortedDictionary<string, int> unmeasuredByWhy =
            new SortedDictionary<string, int>(StringComparer.Ordinal);

        internal int Crossings { get; private set; }
        internal int Measured { get; private set; }
        internal int Clean { get; private set; }
        internal int PhaseLocked { get; private set; }
        internal int Jumps { get; private set; }
        internal int Unmeasured { get; private set; }

        internal SeamCrossingTracker(IGeometry geometry)
        {
            this.geometry = geometry;
        }

        internal void Clear()
        {
            states.Clear();
            unmeasuredByWhy.Clear();
            Crossings = Measured = Clean = PhaseLocked = Jumps = Unmeasured = 0;
        }

        /// <summary>Before the ghosts of the frame are observed: settle the ghosts that left the map,
        /// so a vessel that takes over from one in the same frame finds it.</summary>
        internal void BeginFrame(ICollection<uint> livePids, List<Crossing> output)
        {
            pidScratch.Clear();
            foreach (KeyValuePair<uint, GhostTrack> kv in states)
                if (!kv.Value.Gone && (livePids == null || !livePids.Contains(kv.Key)))
                    pidScratch.Add(kv.Key);
            for (int i = 0; i < pidScratch.Count; i++)
                Retire(states[pidScratch[i]], output);
            if (states.Count <= MaxStates)
                return;
            pidScratch.Clear();
            foreach (KeyValuePair<uint, GhostTrack> kv in states)
                if (kv.Value.Gone)
                    pidScratch.Add(kv.Key);
            for (int i = 0; i < pidScratch.Count; i++)
                states.Remove(pidScratch[i]);
        }

        /// <summary>Take one ghost's frame; body changes it completes are appended to
        /// <paramref name="output"/>.</summary>
        internal void Observe(in Sample sample, List<Crossing> output)
        {
            if (!IsFinite(sample.HeadUT) || !IsFinite(sample.Shift))
                return;
            Sample s = sample;
            states.TryGetValue(s.Pid, out GhostTrack st);
            if (st != null && (st.Gone || !SameFlight(st.Drawn, s)))
            {
                Retire(st, output);
                st = null;
            }
            if (!s.OnConic || string.IsNullOrEmpty(s.Conic.bodyName))
            {
                if (st != null)
                    st.HeadSeen = s.HeadUT;
                return;
            }
            s.ReadShift = ResolveReadShift(s);
            if (st == null)
            {
                st = Adopt(s) ?? StartTrack(s, output);
                states[s.Pid] = st;
            }
            if (st.HandOverPending)
                StepHandOver(st, s, output);
            else if (st.HasDrawn)
                Step(st, s, output);
            else
                Accept(st, s);
        }

        // Kept under the pid until another flight is drawn on it: the vessel's next recording, or the
        // same one on a new map vessel, may continue this orbit.
        private void Retire(GhostTrack st, List<Crossing> output)
        {
            if (st.Gone)
                return;
            CountUndrawn(st, output);
            st.Gone = true;
        }

        // A launch counted by restarts gets its loop's own token as soon as the loop unit is known.
        private static bool SameFlight(in Sample a, in Sample b) =>
            string.Equals(a.RecId, b.RecId, StringComparison.Ordinal)
            && (string.Equals(a.Cycle, b.Cycle, StringComparison.Ordinal)
                || (SeamCycleTokens.IsRestartCount(a.Cycle) && !SeamCycleTokens.IsRestartCount(b.Cycle)
                    && Math.Abs(a.Shift - b.Shift) <= 1.0))
            && b.HeadUT >= a.HeadUT - 1.0;

        /// <summary>
        /// Which clock the drawn orbit's epoch is on, told from the recorded legs around its body and
        /// from the orbit the map is to draw (<see cref="SeamEndpointOracle.IsEpochOnLiveClock"/>):
        /// the ghost's shift once the icon drive has moved the epoch, 0 while it is the recorded one.
        /// NaN when it is neither.
        /// </summary>
        private static double ResolveReadShift(in Sample s)
        {
            if (s.Shift == 0.0)
                return 0.0; // one clock
            bool raw = false;
            int legs = s.Segments != null ? s.Segments.Count : 0;
            for (int i = s.Seed.HasValue ? -1 : 0; i < legs; i++)
            {
                OrbitSegment recorded = i < 0 ? s.Seed.Value : s.Segments[i];
                if (!SameName(recorded.bodyName, s.Conic.bodyName))
                    continue;
                if (SeamEndpointOracle.IsEpochOnLiveClock(
                        s.Conic.epoch, recorded.epoch, s.Shift, out bool isRaw))
                    return s.Shift;
                raw |= isRaw;
            }
            return raw ? 0.0 : double.NaN;
        }

        private void Step(GhostTrack st, in Sample s, List<Crossing> output)
        {
            Sample old = st.Drawn;
            bool flipped = !SameName(old.Conic.bodyName, s.Conic.bodyName);
            bool clockKnown = IsFinite(s.ReadShift);
            bool legsMeet = !s.Reaimed && s.Segments != null && s.Segments.Count > 0;
            int count = 0, seam = -1;
            double after = Math.Max(old.HeadUT, st.CountedUpTo);
            if (legsMeet)
                CollectSeams(s.Segments, after, s.HeadUT, out count, out seam);
            if (count > 1)
            {
                st.CountedBody = CountSeams(s, after, s.HeadUT, WhySeveralSeams, output);
                Accept(st, s);
                return;
            }
            if (count == 0 && (!flipped || SameName(s.Conic.bodyName, st.CountedBody)))
            {
                if (clockKnown || !IsFinite(old.ReadShift))
                    Accept(st, s);
                else
                    st.HeadSeen = s.HeadUT; // the last orbit that can be read stays the old side
                return;
            }

            string from = count > 0 ? BodyBefore(s.Segments, seam) : old.Conic.bodyName;
            string to = count > 0 ? s.Segments[seam].bodyName : s.Conic.bodyName;
            if (!flipped || !clockKnown)
            {
                // The recording changed body and the drawn orbit has not (yet), or it did and is not
                // on a clock it can be read on (yet).
                st.HeadSeen = s.HeadUT;
                if (++st.LateFrames <= LateBodyChangeFrames)
                    return;
                Add(NotMeasured(s, from, to, count > 0 ? s.Segments[seam].startUT : s.HeadUT,
                    flipped ? WhyOrbitClock : WhyBodyNotChanged), output);
                st.CountedUpTo = s.HeadUT;
                st.CountedBody = to;
                Accept(st, s);
                return;
            }
            Add(count > 0
                ? MeasureAtSeam(old, s, s.Segments, seam, s.Segments, seam)
                : MeasureOnThisFrame(old, s, legsMeet ? WhyNoRecordedSeam : WhyReaimed), output);
            Accept(st, s);
        }

        private static void Accept(GhostTrack st, in Sample s)
        {
            st.Drawn = s;
            st.HasDrawn = true;
            st.HeadSeen = s.HeadUT;
            st.LateFrames = 0;
            if (SameName(s.Conic.bodyName, st.CountedBody))
                st.CountedBody = null;
        }

        // The same flight on a new map vessel continues its track.
        private GhostTrack Adopt(in Sample s)
        {
            foreach (KeyValuePair<uint, GhostTrack> kv in states)
            {
                GhostTrack other = kv.Value;
                if (!other.Gone || !SameFlight(other.Drawn, s)
                    || Math.Abs(other.Drawn.Shift - s.Shift) > 1.0)
                    continue;
                states.Remove(kv.Key);
                other.Gone = false;
                return other;
            }
            return null;
        }

        // A ghost new to the census. The vessel's next recording is checked against the leg the
        // previous one ended on (StepHandOver).
        private GhostTrack StartTrack(in Sample s, List<Crossing> output)
        {
            var fresh = new GhostTrack();
            if (s.Segments == null || s.Segments.Count == 0 || string.IsNullOrEmpty(s.Segments[0].bodyName))
                return fresh;
            OrbitSegment first = s.Segments[0];
            foreach (KeyValuePair<uint, GhostTrack> kv in states)
            {
                GhostTrack other = kv.Value;
                Sample old = other.Drawn;
                if (other.HandedOver || old.Segments == null || old.Segments.Count == 0
                    || Math.Abs(old.Shift - s.Shift) > 1.0
                    || SameName(old.RecId, s.RecId))
                    continue;
                OrbitSegment last = old.Segments[old.Segments.Count - 1];
                if (string.IsNullOrEmpty(last.bodyName) || SameName(last.bodyName, first.bodyName)
                    || Math.Abs(first.startUT - last.endUT) > MaxReadPastLegSeconds
                    || !geometry.ContinuesInto(old.RecId, s.RecId))
                    continue;
                other.HandedOver = true;
                fresh.HandOverPending = true;
                fresh.From = old;
                // Changes the previous recording still had ahead were stepped over too.
                if (other.Gone && !old.Reaimed)
                    CountSeams(old, Math.Max(old.HeadUT, other.CountedUpTo), double.PositiveInfinity,
                        WhySeveralSeams, output);
                break;
            }
            return fresh;
        }

        // The change at the start of this recording: judged once, on the first frame that draws the
        // new body on a clock the orbit can be read on. A re-used map vessel shows the previous
        // recording's orbit for a frame or two after it is given the new one.
        private void StepHandOver(GhostTrack st, in Sample s, List<Crossing> output)
        {
            Sample old = st.From;
            OrbitSegment first = s.Segments[0];
            bool turned = SameName(s.Conic.bodyName, first.bodyName);
            CollectSeams(s.Segments, first.startUT, s.HeadUT, out int later, out int _);
            Crossing c;
            if (s.Reaimed || old.Reaimed)
            {
                c = HandOverNotMeasured(st, s, WhyReaimed);
            }
            else if (later > 0)
            {
                c = HandOverNotMeasured(st, s, WhySeveralSeams);
            }
            else if (!turned || !IsFinite(s.ReadShift))
            {
                st.Drawn = s;
                st.HeadSeen = s.HeadUT;
                if (++st.LateFrames <= LateBodyChangeFrames)
                    return;
                c = HandOverNotMeasured(st, s, turned ? WhyOrbitClock : WhyBodyNotChanged);
                st.CountedBody = first.bodyName;
            }
            else
            {
                c = MeasureAtSeam(old, s, old.Segments, old.Segments.Count, s.Segments, 0);
                c.FromRecId = old.RecId;
            }
            st.HandOverPending = false;
            Add(c, output);
            if (!s.Reaimed)
                st.CountedBody = CountSeams(s, first.startUT, s.HeadUT, WhySeveralSeams, output)
                    ?? st.CountedBody;
            Accept(st, s);
        }

        private static Crossing HandOverNotMeasured(GhostTrack st, in Sample s, string why)
        {
            Sample old = st.From;
            Crossing c = NotMeasured(s, old.Segments[old.Segments.Count - 1].bodyName,
                s.Segments[0].bodyName, s.Segments[0].startUT, why);
            c.FromRecId = old.RecId;
            return c;
        }

        // Recorded body changes the ghost's clock passed since it was last drawn on an orbit, with
        // nothing drawn after them.
        private void CountUndrawn(GhostTrack st, List<Crossing> output)
        {
            Sample s = st.Drawn;
            double after = Math.Max(s.HeadUT, st.CountedUpTo);
            if (st.HandOverPending)
            {
                st.HandOverPending = false;
                Add(HandOverNotMeasured(st, s, WhyNotDrawnAfter), output);
                after = s.Segments[0].startUT;
                st.CountedBody = s.Segments[0].bodyName;
            }
            if (s.Reaimed || s.Segments == null)
                return;
            string last = CountSeams(s, after, st.HeadSeen, WhyNotDrawnAfter, output);
            if (last == null)
                return;
            st.CountedUpTo = st.HeadSeen;
            st.CountedBody = last;
        }

        // Counts every recorded change in (after, upTo] as not measured; the last one's new body, or
        // null when there is none.
        private string CountSeams(in Sample s, double after, double upTo, string why, List<Crossing> output)
        {
            string last = null;
            for (int i = 0; i < s.Segments.Count; i++)
                if (IsSeam(s.Segments, i, after, upTo))
                {
                    last = s.Segments[i].bodyName;
                    Add(NotMeasured(s, BodyBefore(s.Segments, i), last, s.Segments[i].startUT, why), output);
                }
            return last;
        }

        // newLeg is the first leg around the new body; the old leg is the one before index
        // oldLegEnd in the old recording's list.
        private Crossing MeasureAtSeam(
            in Sample old, in Sample s, IReadOnlyList<OrbitSegment> oldLegs, int oldLegEnd,
            IReadOnlyList<OrbitSegment> newLegs, int newLeg)
        {
            int oldLeg = PreviousNamed(oldLegs, oldLegEnd);
            double seamUT = newLegs[newLeg].startUT;
            string from = oldLeg >= 0 ? oldLegs[oldLeg].bodyName : old.Conic.bodyName;
            string to = newLegs[newLeg].bodyName;
            if (oldLeg < 0 || !SameName(from, old.Conic.bodyName) || !SameName(to, s.Conic.bodyName))
                return NotMeasured(s, old.Conic.bodyName, s.Conic.bodyName, seamUT, WhyBodies);
            if (seamUT - oldLegs[oldLeg].endUT > MaxReadPastLegSeconds)
                return NotMeasured(s, from, to, seamUT, WhyRecordedGap);
            if (!OnLeg(oldLegs, oldLeg, old.HeadUT))
                return NotMeasured(s, from, to, seamUT, WhyOldLeg);
            if (!OnLeg(newLegs, newLeg, s.HeadUT))
                return NotMeasured(s, from, to, seamUT, WhyNewLeg);
            if (!IsFinite(old.ReadShift))
                return NotMeasured(s, from, to, seamUT, WhyOrbitClock);
            return Measure(old, s, seamUT, atSeam: true);
        }

        // No recorded instant to read both orbits at: the frame the change was drawn on stands for
        // it when the step onto that frame is short.
        private Crossing MeasureOnThisFrame(in Sample old, in Sample s, string whyNot)
        {
            bool clockKnown = IsFinite(old.ReadShift);
            return clockKnown && s.HeadUT - old.HeadUT <= MaxReadPastLegSeconds
                ? Measure(old, s, s.HeadUT, atSeam: false)
                : NotMeasured(s, old.Conic.bodyName, s.Conic.bodyName, s.HeadUT,
                    clockKnown ? whyNot : WhyOrbitClock);
        }

        private Crossing Measure(in Sample old, in Sample s, double recordedUT, bool atSeam)
        {
            Crossing c = Named(s, old.Conic.bodyName, s.Conic.bodyName, recordedUT);
            c.AtRecordedSeam = atSeam;
            double fromSoi = geometry.SoiRadius(c.FromBody), toSoi = geometry.SoiRadius(c.ToBody);
            bool useFrom = Usable(fromSoi) && (!Usable(toSoi) || fromSoi <= toSoi);
            c.SoiBody = useFrom ? c.FromBody : c.ToBody;
            c.SoiMeters = useFrom ? fromSoi : toSoi;
            if (!Usable(c.SoiMeters)
                || !geometry.TryGapMeters(old.Conic, recordedUT + old.ReadShift,
                    s.Conic, recordedUT + s.ReadShift, recordedUT + s.Shift, out c.GapMeters)
                || !IsFinite(c.GapMeters))
            {
                c.Verdict = VerdictUnmeasured;
                c.Why = WhyNoGeometry;
                c.GapMeters = c.Ratio = double.NaN;
                return c;
            }
            c.Ratio = c.GapMeters / c.SoiMeters;
            double allowance = s.Reaimed ? 0.0 : geometry.PhaseLockAllowance(c.SoiBody, s.Shift);
            c.Tolerance = CleanRatio + (IsFinite(allowance) && allowance > 0.0 ? allowance : 0.0);
            c.Verdict = c.Ratio <= CleanRatio ? VerdictClean
                : c.Ratio <= c.Tolerance ? VerdictPhaseLocked
                : VerdictJump;
            return c;
        }

        private static Crossing Named(in Sample s, string from, string to, double recordedUT) =>
            new Crossing
            {
                Pid = s.Pid, RecId = s.RecId, Cycle = s.Cycle, FromBody = from, ToBody = to,
                RecordedUT = recordedUT, Shift = s.Shift, Reaimed = s.Reaimed,
                GapMeters = double.NaN, SoiMeters = double.NaN, Ratio = double.NaN,
                Tolerance = CleanRatio, AtRecordedSeam = true,
            };

        private static Crossing NotMeasured(
            in Sample s, string from, string to, double recordedUT, string why)
        {
            Crossing c = Named(s, from, to, recordedUT);
            c.Verdict = VerdictUnmeasured;
            c.Why = why;
            return c;
        }

        private void Add(in Crossing c, List<Crossing> output)
        {
            Crossings++;
            if (c.Verdict == VerdictUnmeasured)
            {
                Unmeasured++;
                unmeasuredByWhy.TryGetValue(c.Why, out int n);
                unmeasuredByWhy[c.Why] = n + 1;
            }
            else
            {
                Measured++;
                if (c.Verdict == VerdictJump) Jumps++;
                else if (c.Verdict == VerdictPhaseLocked) PhaseLocked++;
                else Clean++;
            }
            output.Add(c);
        }

        // --- the recording's own legs ---

        private static void CollectSeams(
            IReadOnlyList<OrbitSegment> legs, double afterUT, double upToUT, out int count, out int first)
        {
            count = 0;
            first = -1;
            for (int i = 0; i < legs.Count; i++)
            {
                if (!IsSeam(legs, i, afterUT, upToUT))
                    continue;
                if (count++ == 0)
                    first = i;
            }
        }

        private static bool IsSeam(IReadOnlyList<OrbitSegment> legs, int i, double afterUT, double upToUT)
        {
            double start = legs[i].startUT;
            if (!(start > afterUT) || !(start <= upToUT) || string.IsNullOrEmpty(legs[i].bodyName))
                return false;
            int before = PreviousNamed(legs, i);
            return before >= 0 && !SameName(legs[before].bodyName, legs[i].bodyName);
        }

        private static int PreviousNamed(IReadOnlyList<OrbitSegment> legs, int end)
        {
            for (int i = end - 1; i >= 0; i--)
                if (!string.IsNullOrEmpty(legs[i].bodyName))
                    return i;
            return -1;
        }

        private static string BodyBefore(IReadOnlyList<OrbitSegment> legs, int i)
        {
            int before = PreviousNamed(legs, i);
            return before >= 0 ? legs[before].bodyName : null;
        }

        // Was the ghost on this leg, or on another recorded piece of the same orbit, at headUT?
        // Within the read-past limit of its ends counts (a recorded hole, a late frame).
        private static bool OnLeg(IReadOnlyList<OrbitSegment> legs, int leg, double headUT)
        {
            OrbitSegment want = legs[leg];
            for (int i = 0; i < legs.Count; i++)
            {
                if (headUT < legs[i].startUT - 1.0 || headUT > legs[i].endUT + 1.0)
                    continue;
                if (i == leg || SameOrbit(legs[i], want))
                    return true;
            }
            return headUT > want.endUT && headUT - want.endUT <= MaxReadPastLegSeconds
                && !CoveredByOther(legs, leg, headUT);
        }

        private static bool CoveredByOther(IReadOnlyList<OrbitSegment> legs, int leg, double headUT)
        {
            for (int i = 0; i < legs.Count; i++)
                if (i != leg && headUT >= legs[i].startUT && headUT <= legs[i].endUT)
                    return true;
            return false;
        }

        // Two stored pieces of one coast: the same shape and plane, whatever the epoch.
        private static bool SameOrbit(in OrbitSegment a, in OrbitSegment b) =>
            SameName(a.bodyName, b.bodyName)
            && Math.Abs(a.semiMajorAxis - b.semiMajorAxis) <= Math.Max(1.0, Math.Abs(a.semiMajorAxis)) * 1e-5
            && Math.Abs(a.eccentricity - b.eccentricity) <= 1e-5
            && Math.Abs(a.inclination - b.inclination) <= 1e-3
            && Math.Abs(a.longitudeOfAscendingNode - b.longitudeOfAscendingNode) <= 1e-3
            && Math.Abs(a.argumentOfPeriapsis - b.argumentOfPeriapsis) <= 1e-3;

        private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);
        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        private static bool Usable(double soi) => IsFinite(soi) && soi > 0.0;

        // --- the log lines (docs/dev/design-map-ts-render-tracer.md, Appendix A) ---

        /// <summary>One line per body change.</summary>
        internal static string FormatCrossing(in Crossing c)
        {
            var sb = new StringBuilder("seam-crossing pid=");
            sb.Append(c.Pid.ToString(CultureInfo.InvariantCulture))
              .Append(" recId=").Append(c.RecId ?? "(null)")
              .Append(" cycle=").Append(c.Cycle ?? "(null)")
              .Append(" from=").Append(c.FromBody ?? "(null)")
              .Append(" to=").Append(c.ToBody ?? "(null)")
              .Append(" verdict=").Append(c.Verdict);
            if (c.Why != null)
                sb.Append(" why=").Append(c.Why);
            sb.Append(" ratio=").Append(Num(c.Ratio, "F4"))
              .Append(" tol=").Append(Num(c.Tolerance, "F4"))
              .Append(" gap=").Append(Num(c.GapMeters, "F0")).Append('m')
              .Append(" soi=").Append(Num(c.SoiMeters, "F0")).Append('m')
              .Append(" soiBody=").Append(c.SoiBody ?? "(none)")
              .Append(" recordedUT=").Append(Num(c.RecordedUT, "F1"))
              .Append(" liveUT=").Append(Num(c.RecordedUT + c.Shift, "F1"))
              .Append(" readAt=").Append(c.AtRecordedSeam ? "seam" : "frame")
              .Append(" reaimed=").Append(c.Reaimed ? "true" : "false");
            if (c.FromRecId != null)
                sb.Append(" fromRecId=").Append(c.FromRecId);
            return sb.ToString();
        }

        /// <summary>The running count since the scene was entered.</summary>
        internal string FormatCensus()
        {
            var sb = new StringBuilder("seam-crossing census crossings=");
            sb.Append(Crossings.ToString(CultureInfo.InvariantCulture))
              .Append(" measured=").Append(Measured.ToString(CultureInfo.InvariantCulture))
              .Append(" jumps=").Append(Jumps.ToString(CultureInfo.InvariantCulture))
              .Append(" phaseLocked=").Append(PhaseLocked.ToString(CultureInfo.InvariantCulture))
              .Append(" clean=").Append(Clean.ToString(CultureInfo.InvariantCulture))
              .Append(" unmeasured=").Append(Unmeasured.ToString(CultureInfo.InvariantCulture));
            foreach (KeyValuePair<string, int> kv in unmeasuredByWhy)
                sb.Append(" unmeasured.").Append(kv.Key).Append('=')
                  .Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static string Num(double v, string format) =>
            IsFinite(v) ? v.ToString(format, CultureInfo.InvariantCulture) : "n/a";
    }

    /// <summary>
    /// Which launch of its mission a ghost is replaying, as a log token, so one ghost's second pass
    /// over a seam is told from its first: <c>o3</c> for overlap copy 3, <c>u3</c> for cycle 3 of the
    /// loop unit's clock, else <c>r0</c>, <c>r1</c>, ... counted by the recorded clock running back.
    /// A frame without the unit keeps the last token, and a hold does not move it.
    /// </summary>
    internal sealed class SeamCycleTokens
    {
        private struct Entry
        {
            internal string Token;
            internal double HeadUT;
            internal int Restarts;
            internal long Cycle;
            internal char Kind;
        }

        private readonly Dictionary<uint, Entry> byPid = new Dictionary<uint, Entry>();

        internal void Clear() => byPid.Clear();

        /// <summary>Is <paramref name="token"/> a count of restarts, the loop's own clock unknown?</summary>
        internal static bool IsRestartCount(string token) =>
            !string.IsNullOrEmpty(token) && token[0] == 'r';

        internal string Resolve(uint pid, double headUT, long? copyCycle, long? unitCycle)
        {
            bool known = byPid.TryGetValue(pid, out Entry e);
            bool ranBack = known && headUT < e.HeadUT - 1.0;
            char kind = copyCycle.HasValue ? 'o' : unitCycle.HasValue ? 'u' : '\0';
            if (kind != '\0')
            {
                long cycle = copyCycle ?? unitCycle.Value;
                if (!known || e.Kind != kind || e.Cycle != cycle)
                    e.Token = kind + cycle.ToString(CultureInfo.InvariantCulture);
                e.Kind = kind;
                e.Cycle = cycle;
            }
            else if (!known || ranBack)
            {
                if (ranBack)
                    e.Restarts++;
                e.Kind = 'r';
                e.Token = "r" + e.Restarts.ToString(CultureInfo.InvariantCulture);
            }
            e.HeadUT = headUT;
            byPid[pid] = e;
            return e.Token;
        }
    }

    /// <summary>
    /// A ghost's loop shift across a stretch that has none registered. An orbit built from recorded
    /// points, and a ghost placed from them, drop it, so the recorded instant read without it is the
    /// live clock. The last registered shift stands in there, marked as such: good for telling how far
    /// the ghost has come (the loop clock runs with the live one between holds), not for reading an
    /// orbit. A ghost that never had one is on the recorded clock.
    /// </summary>
    internal sealed class SeamLoopShifts
    {
        private readonly Dictionary<uint, double> lastByPid = new Dictionary<uint, double>();

        internal void Clear() => lastByPid.Clear();

        internal double Resolve(uint pid, double? registered, out bool standIn)
        {
            standIn = false;
            if (registered.HasValue && !double.IsNaN(registered.Value) && !double.IsInfinity(registered.Value))
            {
                lastByPid[pid] = registered.Value;
                return registered.Value;
            }
            if (!lastByPid.TryGetValue(pid, out double last))
                return 0.0;
            standIn = last != 0.0;
            return last;
        }
    }
}
