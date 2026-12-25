using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.MapRender
{
    /// <summary>
    /// The census of jumps at sphere-of-influence changes, measured at the change itself: how far
    /// apart are the end of the orbit the ghost was drawn on and the start of the orbit it is drawn on
    /// now, both read at the recorded instant of the change? <see cref="SeamEndpointOracle"/> predicts
    /// an arrival from the leg before it; this reports what the map drew.
    ///
    /// <para>THE RULE. A ghost's flight is one ordered list of recorded legs: its recording's, then
    /// the legs of the vessel's next recordings as the ghost reaches them (<see cref="Follow"/>, on the
    /// same map vessel or a new one). <c>GhostTrack.Leg</c> is the leg the census has the ghost on, and
    /// it only moves forward; every body change it moves over is counted, once
    /// (<see cref="Step"/>, <see cref="Retire"/>). A recorded flight moves with the ghost's clock. A
    /// re-aimed one draws its changes at other instants than the recorded ones, so there the drawn
    /// body moves it. A change is measured only when it is the only one in the move and both sides
    /// were drawn on their own leg; every other one is <c>unmeasured</c> with a reason, so
    /// <c>measured=N jumps=0 unmeasured=0</c> means N changes were checked and none jumped.</para>
    ///
    /// <para>Pure: positions, sphere radii and recording links come through <see cref="IGeometry"/>
    /// (<c>MapRenderProbe.SeamCrossing.cs</c> in the game). The caller feeds every ghost once per frame
    /// through <see cref="Observe"/>, after <see cref="BeginFrame"/>. Report-only: a jump writes a
    /// census line, never an anomaly.</para>
    /// </summary>
    internal sealed class SeamCrossingTracker
    {
        /// <summary>The largest gap, as a fraction of the smaller sphere of the two bodies, that is
        /// still a clean change: the slack of <see cref="SeamEndpointOracle.DefaultRatioTolerance"/>
        /// (a healthy recorded seam reads under 5e-4).</summary>
        internal const double CleanRatio = SeamEndpointOracle.DefaultRatioTolerance - 1.0;

        /// <summary>How far (seconds) an orbit may be read past its own leg and still stand for it: a
        /// recorded hole between two legs, or a frame step across a change with no known instant.
        /// Leaving out the other body's pull for this long moves a point near the sphere of any stock
        /// body by under a fifth of <see cref="CleanRatio"/>.</summary>
        internal const double MaxReadPastLegSeconds = 600.0;

        /// <summary>Drawn frames a change waits for an orbit of the new leg on a clock it can be read
        /// on before it is counted as not measured (the orbit follows the ghost's clock, and a re-used
        /// map vessel its new recording, a frame or two late).</summary>
        internal const int LateBodyChangeFrames = 30;

        /// <summary>How far (seconds) a ghost's recorded clock may fall back within one launch: twice the
        /// game time between two registrations of its offset
        /// (<see cref="ParsekPlaybackPolicy.MapOrbitReseedMaxGameSecondsPerTick"/>).</summary>
        internal const double MaxFallInHoldSeconds = 2.0 * ParsekPlaybackPolicy.MapOrbitReseedMaxGameSecondsPerTick;

        private const int MaxGoneFlights = 512;
        private const int MaxNextRecordings = 64;

        internal const string VerdictClean = "clean";
        internal const string VerdictPhaseLocked = "phase-locked";
        internal const string VerdictJump = "jump";
        internal const string VerdictUnmeasured = "unmeasured";

        internal const string WhySeveralSeams = "several-seams-in-step";
        internal const string WhyOldLeg = "old-leg-not-drawn";
        internal const string WhyNewLeg = "new-leg-not-drawn";
        internal const string WhyRecordedGap = "recorded-gap";
        internal const string WhyReaimed = "reaimed-seam-instant-unknown";
        internal const string WhyBodyNotChanged = "body-not-changed";
        internal const string WhyNotDrawnAfter = "not-drawn-after-seam";
        internal const string WhyNoGeometry = "no-geometry";
        internal const string WhyOrbitClock = "orbit-clock-unknown";

        /// <summary>How far apart (metres) the two arcs of a re-aimed transfer may be at the instant one
        /// hands over to the other: they are solved to meet there, within some 13 m on the stock planets.
        /// Under a thousandth of the map's icon-jump floor.</summary>
        internal const double JoinToleranceMeters = 1000.0;

        internal const string VerdictGap = "gap";

        /// <summary>One ghost on one frame.</summary>
        internal struct Sample
        {
            internal uint Pid;
            internal string RecId;
            /// <summary>The ghost's launch (<see cref="SeamCycleTokens"/>).</summary>
            internal string Cycle;
            /// <summary>The recorded instant the ghost shows.</summary>
            internal double HeadUT;
            /// <summary>Live clock minus <see cref="HeadUT"/>, less <see cref="LeadSeconds"/>.</summary>
            internal double Shift;
            /// <summary>How far past <see cref="HeadUT"/> the orbit is read while the loop's clock stands
            /// and the ship flies on (<see cref="OnStandingClock"/>).</summary>
            internal double LeadSeconds;
            /// <summary>This launch flies its last leg to the target on for as long as the clock stands
            /// there, so the leg ends that much later than it was recorded to.</summary>
            internal bool ArrivesLater;
            /// <summary>This launch flies its last leg to the target that much shorter than recorded: the
            /// loop's clock goes over these seconds at the edge, the ship does not.</summary>
            internal double ArrivesEarlierSeconds;
            internal double LiveUT => HeadUT + Shift + LeadSeconds;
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
            /// <summary>The legs the ghost flies, on its recorded clock: its recording's, or this launch's own.</summary>
            internal IReadOnlyList<OrbitSegment> Segments;
            /// <summary><see cref="Segments"/> are aimed for this launch (a tour): they meet at the recorded
            /// instants, and no hold leaves a part of a gap by design.</summary>
            internal bool LaunchLegs;
        }

        /// <summary>
        /// <paramref name="s"/> on its loop's own clock where that clock stands while the ship flies on to
        /// its target (<see cref="GhostPlaybackLogic.TryGetHoldFlownOnTo"/>) or circles: the head is where the clock
        /// stands and the rest is the lead. A map vessel's offset leaves the lead out, so the head read from
        /// it runs on past the arrival for the whole stand and falls back after it, as a restart would.
        /// Every other launch is unchanged. Pure.
        /// </summary>
        internal static Sample OnStandingClock(Sample s, in GhostPlaybackLogic.LoopUnit unit, double liveUT)
        {
            double later = GhostPlaybackLogic.ArrivesLaterSecondsAt(unit, liveUT, unit.AimedArrivalUT);
            s.ArrivesEarlierSeconds = Math.Max(0.0, -later);
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT, out double loopUT, out _)
                || !(later > 0.0 || GhostPlaybackLogic.ArrivesLaterSecondsAt(unit, liveUT, unit.OrbitWaitUT) > 0.0
                    || GhostPlaybackLogic.CirclesNow(unit, liveUT, loopUT) || GhostPlaybackLogic.TryGetSecondWait(unit, liveUT, out _)))
                return s;
            s.ArrivesLater = later > 0.0;
            s.LeadSeconds = s.HeadUT + s.LeadSeconds - loopUT;
            s.HeadUT = loopUT;
            return s;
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
            /// frame the change was drawn on (a re-aimed ghost).</summary>
            internal bool AtRecordedSeam;
            internal bool Reaimed;
            /// <summary>The recording the ghost was last drawn in on its own leg, when it is another
            /// one than <see cref="RecId"/>.</summary>
            internal string FromRecId;
        }

        /// <summary>One hand-over between two built arcs around the same body (the mid-course bend of a
        /// re-aimed transfer). Not a body change, so it is in none of the crossing counts.</summary>
        internal struct Join
        {
            internal uint Pid;
            internal string RecId;
            internal string Cycle;
            internal string Body;
            internal string Verdict;
            internal double GapMeters;
            internal double RecordedUT;
            internal double Shift;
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

            /// <summary>The recording the vessel of <paramref name="recId"/> flies on in, and its
            /// legs. False when there is none.</summary>
            bool TryNextRecording(string recId, out string nextRecId, out IReadOnlyList<OrbitSegment> legs);
        }

        /// <summary>One flight: one launch of one vessel, over its recordings and map vessels.</summary>
        private sealed class GhostTrack
        {
            internal uint Pid;
            /// <summary>The recording the ghost is in.</summary>
            internal string RecId;
            /// <summary>The flight's legs up to the end of <see cref="RecId"/>.</summary>
            internal readonly List<OrbitSegment> Legs = new List<OrbitSegment>();
            /// <summary>The leg the ghost is on: every body change up to its start is counted. -1
            /// while there are no legs.</summary>
            internal int Leg = -1;

            /// <summary>The last frame the ghost was drawn on an orbit.</summary>
            internal Sample Last;
            /// <summary>The last frame its orbit was its own leg's, and that leg (-1: none yet): the
            /// old side of the next change.</summary>
            internal Sample Drawn;
            internal int DrawnLeg = -1;

            internal double HeadSeen;
            internal int LateFrames;
            internal bool Reaimed;
            /// <summary>What the map vessel last showed for another flight, until it shows this
            /// one's: a kept vessel can carry the old orbit, and its seed, into the first frames.</summary>
            internal OrbitSegment? Before;
            /// <summary>A frame that still showed it was passed over.</summary>
            internal bool Waited;
            /// <summary>The flight has gone on to another map vessel while this one is still there.</summary>
            internal bool HandedOver;
        }

        private readonly IGeometry geometry;
        private readonly Dictionary<uint, GhostTrack> live = new Dictionary<uint, GhostTrack>();
        // Flights whose map vessel is gone, oldest first: the same recording on a new map vessel, or
        // the vessel's next recording, may go on with one.
        private readonly List<GhostTrack> gone = new List<GhostTrack>();
        private readonly List<uint> pidScratch = new List<uint>();
        private Join? join;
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
            live.Clear();
            gone.Clear();
            unmeasuredByWhy.Clear();
            Crossings = Measured = Clean = PhaseLocked = Jumps = Unmeasured = 0;
        }

        /// <summary>Before the ghosts of the frame are observed: settle the ghosts that left the map,
        /// so a vessel that takes over from one in the same frame finds it.</summary>
        internal void BeginFrame(ICollection<uint> livePids, List<Crossing> output)
        {
            pidScratch.Clear();
            foreach (KeyValuePair<uint, GhostTrack> kv in live)
                if (livePids == null || !livePids.Contains(kv.Key))
                    pidScratch.Add(kv.Key);
            for (int i = 0; i < pidScratch.Count; i++)
                Retire(pidScratch[i], output);
            if (gone.Count > MaxGoneFlights)
                gone.RemoveRange(0, gone.Count - MaxGoneFlights);
        }

        /// <summary>Take one ghost's frame; body changes it completes are appended to
        /// <paramref name="output"/>.</summary>
        internal void Observe(in Sample sample, List<Crossing> output)
        {
            join = null;
            if (!IsFinite(sample.HeadUT) || !IsFinite(sample.Shift))
                return;
            Sample s = sample;
            bool drawn = s.OnConic && !string.IsNullOrEmpty(s.Conic.bodyName);
            live.TryGetValue(s.Pid, out GhostTrack own);
            GhostTrack st = Follow(s, drawn, output);
            if (st == null)
            {
                if (!drawn)
                    return;
                st = new GhostTrack { Pid = s.Pid, RecId = s.RecId };
                Append(st, s.Segments);
                st.Leg = LegAt(st.Legs, 0, s.HeadUT);
                live[s.Pid] = st;
            }
            if (own != null && own != st)
                st.Before = own.Last.Conic;
            if (st.HandedOver)
                return;
            st.HeadSeen = s.HeadUT;
            if (!drawn)
                return;
            st.Last = s;
            if (s.Reaimed && StillShowsBefore(st, s))
                return;
            if (s.Reaimed && !st.Reaimed)
            {
                st.Reaimed = true;
                // After a wait a leg ahead was reached by a change: only a leg behind is a start.
                if (st.DrawnLeg < 0)
                    st.Leg = NearestLegAround(st.Legs, st.Leg, s.Conic.bodyName, ahead: !st.Waited);
            }
            st.Before = null;
            if (st.Reaimed)
                StepReaimed(st, s, output);
            else
                Step(st, s, output);
        }

        // Is a re-aimed ghost still drawn on the orbit of the flight before this one? The body of a
        // re-aimed orbit says which leg it is on, so that one would be taken for a later leg. Not when
        // the recorded leg it is due on is the same orbit; not past LateBodyChangeFrames.
        private static bool StillShowsBefore(GhostTrack st, in Sample s)
        {
            if (!st.Before.HasValue)
                return false;
            int due = LegAt(st.Legs, st.Leg, s.HeadUT);
            if (SameOrbit(st.Before.Value, s.Conic) && !(due >= 0 && SameOrbit(st.Legs[due], s.Conic))
                && ++st.LateFrames <= LateBodyChangeFrames)
                return st.Waited = true;
            st.LateFrames = 0;
            return false;
        }

        // --- the flight a frame belongs to ---

        // The flight this frame goes on with: this map vessel's own, else the one that last showed
        // this recording, else the one whose vessel flies on into it. Null when it starts one. A map vessel that
        // is not drawn takes none over: the one of a later recording is kept, hidden, into the next launch, and
        // reads as on that launch while the loop's clock stands.
        private GhostTrack Follow(in Sample s, bool drawn, List<Crossing> output)
        {
            if (live.TryGetValue(s.Pid, out GhostTrack own))
            {
                if (SameLaunch(own.Last, s)
                    && (SameName(own.RecId, s.RecId) || (!own.HandedOver && FliesOnInto(own.RecId, s.RecId))))
                {
                    Enter(own, s);
                    return own;
                }
                Retire(s.Pid, output);
            }
            GhostTrack from = null;
            foreach (GhostTrack other in gone)
                if (SameLaunch(other.Last, s) && (from == null || other.Last.HeadUT > from.Last.HeadUT)
                    && (SameName(other.RecId, s.RecId) || (drawn && FliesOnInto(other.RecId, s.RecId))))
                    from = other;
            foreach (GhostTrack other in live.Values)
                if (drawn && !other.HandedOver && !SameName(other.RecId, s.RecId) && SameLaunch(other.Last, s)
                    && (from == null || other.Last.HeadUT > from.Last.HeadUT)
                    && FliesOnInto(other.RecId, s.RecId))
                    from = other;
            if (from == null)
                return null;
            if (!gone.Remove(from))
                live[from.Pid] = new GhostTrack
                { Pid = from.Pid, RecId = from.RecId, Last = from.Last, HandedOver = true };
            from.Pid = s.Pid;
            live[s.Pid] = from;
            Enter(from, s);
            return from;
        }

        // One launch: the recorded clock has not run back, and it is offset from the live one as
        // before, or the loop names the launch the same (a hold moves the offset, a restart count is
        // per map vessel). A map vessel's offset is registered each half second only, so in a hold its
        // recorded clock runs on with the live one and then falls back by that much: there the loop's name
        // decides, as long as the live clock has not run back. A longer fall is a restart, under the same
        // name too: the name changes with the live clock, frames before the offset does.
        private static bool SameLaunch(in Sample a, in Sample b)
        {
            bool sameName = string.Equals(a.Cycle, b.Cycle, StringComparison.Ordinal);
            bool loopName = sameName && !string.IsNullOrEmpty(a.Cycle) && !SeamCycleTokens.IsRestartCount(a.Cycle);
            if (loopName && a.Pid == b.Pid && b.HeadUT >= a.HeadUT - MaxFallInHoldSeconds
                && b.LiveUT >= a.LiveUT - 1.0)
                return true;
            return b.HeadUT >= a.HeadUT - 1.0
                && (Math.Abs(a.Shift - b.Shift) <= 1.0 || (sameName && (a.Pid == b.Pid || !SeamCycleTokens.IsRestartCount(a.Cycle))));
        }

        private bool FliesOnInto(string recId, string target)
        {
            for (int i = 0; i < MaxNextRecordings; i++)
            {
                if (!geometry.TryNextRecording(recId, out recId, out IReadOnlyList<OrbitSegment> _))
                    return false;
                if (SameName(recId, target))
                    return true;
            }
            return false;
        }

        // Puts the flight in the sample's recording: the legs of every recording it flew on through
        // are joined on, the ones no ghost was seen in included.
        private void Enter(GhostTrack st, in Sample s)
        {
            while (!SameName(st.RecId, s.RecId)
                && geometry.TryNextRecording(st.RecId, out string next, out IReadOnlyList<OrbitSegment> legs))
            {
                Append(st, SameName(next, s.RecId) ? s.Segments : legs);
                st.RecId = next;
            }
        }

        // A recording's legs from its own first one on; what the one before it still had there (a
        // predicted tail) was not flown.
        private static void Append(GhostTrack st, IReadOnlyList<OrbitSegment> legs)
        {
            bool first = true;
            for (int i = 0; legs != null && i < legs.Count; i++)
            {
                if (string.IsNullOrEmpty(legs[i].bodyName))
                    continue;
                if (first)
                {
                    int keep = st.Leg + 1;
                    while (keep < st.Legs.Count && st.Legs[keep].startUT < legs[i].startUT)
                        keep++;
                    st.Legs.RemoveRange(keep, st.Legs.Count - keep);
                    first = false;
                }
                st.Legs.Add(legs[i]);
            }
            if (st.Leg < 0 && st.Legs.Count > 0)
                st.Leg = 0;
        }

        // The map vessel no longer shows this flight. Changes its clock passed since it was last
        // drawn on an orbit have nothing drawn after them.
        private void Retire(uint pid, List<Crossing> output)
        {
            GhostTrack st = live[pid];
            live.Remove(pid);
            if (st.HandedOver)
                return;
            int at = LegAt(st.Legs, st.Leg, st.HeadSeen);
            CountUnmeasured(st, st.Last, at, WhyNotDrawnAfter, output);
            st.Leg = at;
            st.LateFrames = 0;
            gone.Add(st);
        }

        // --- the walk ---

        // A flight drawn on its recorded legs: the ghost's clock says which leg it is on.
        private void Step(GhostTrack st, in Sample sample, List<Crossing> output)
        {
            Sample s = sample;
            int at = LegAt(st.Legs, st.Leg, s.HeadUT);
            bool onOwnLeg = IsOnLeg(st.Legs, at, ref s);
            int changes = CountChanges(st.Legs, st.Leg, at, out int change);
            if (changes == 1)
            {
                // The orbit follows the clock, or is moved to the live one, a frame or two late.
                if (!onOwnLeg && ++st.LateFrames <= LateBodyChangeFrames)
                    return;
                Add(onOwnLeg
                    ? MeasureAtSeam(st, s, change, at)
                    : NotMeasured(st, s, change,
                        !SameName(s.Conic.bodyName, st.Legs[change].bodyName) ? WhyBodyNotChanged
                        : IsFinite(s.ReadShift) ? WhyNewLeg : WhyOrbitClock), output);
            }
            else
            {
                CountUnmeasured(st, s, at, WhySeveralSeams, output);
            }
            Arrive(st, s, at, onOwnLeg);
        }

        // A re-aimed flight: its legs are moved in time, so the body it is drawn around says which
        // leg it is on, and the frame the change is drawn on stands for the instant of it.
        private void StepReaimed(GhostTrack st, in Sample sample, List<Crossing> output)
        {
            Sample s = sample;
            // The fresh seed is the orbit the map is to draw; without one a recorded leg must do.
            bool readable = s.Seed.HasValue
                ? TryReadShift(s.Seed.Value, s, out s.ReadShift)
                : TryReadShift(st.Legs, s, out s.ReadShift);
            if (readable)
                MeasureJoin(st, s);
            int at = st.Leg;
            while (at >= 0 && at < st.Legs.Count && !SameName(st.Legs[at].bodyName, s.Conic.bodyName))
                at++;
            if (at < 0 || at >= st.Legs.Count)
                return; // no such leg ahead: an orbit of a leg already left
            if (CountChanges(st.Legs, st.Leg, at, out int change) == 1)
            {
                if (!readable && ++st.LateFrames <= LateBodyChangeFrames)
                    return;
                Add(!readable ? NotMeasured(st, s, change, WhyOrbitClock)
                    : st.DrawnLeg != st.Leg ? NotMeasured(st, s, change, WhyOldLeg)
                    : s.HeadUT - st.Drawn.HeadUT - WentOver(st, s) > MaxReadPastLegSeconds
                        ? NotMeasured(st, s, change, WhyReaimed)
                    : MeasureReaimed(st, s, change), output);
            }
            else
            {
                CountUnmeasured(st, s, at, WhySeveralSeams, output);
            }
            Arrive(st, s, at, readable);
        }

        // The seconds the loop's clock went over between the two frames: the shorter way of this launch, once its
        // offset from the live clock has moved by them.
        private static double WentOver(GhostTrack st, in Sample s)
            => s.ArrivesEarlierSeconds > 0.0 && st.Drawn.Shift - s.Shift > 0.5 * s.ArrivesEarlierSeconds
                ? s.ArrivesEarlierSeconds : 0.0;

        // Read on the frame the change is drawn on, a step in the ship's speed at the edge (an aimed coast has
        // one) counts as a gap that grows with the time since: what is no jump at the instant one drawn orbit
        // hands over to the other is none. A clock that stood between the two frames leaves no such instant: one of
        // them then has a lead. A launch that arrives later has none at the edge it leaves by, only never quite 0.
        private Crossing MeasureReaimed(GhostTrack st, in Sample s, int change)
        {
            if (IsReadAtMoonEdge(st.Drawn, s, st.Legs[change].startUT))
                return Measure(st, st.Drawn, s, change, st.Legs[change].startUT, atSeam: true);
            Crossing c = Measure(st, st.Drawn, s, change, s.HeadUT, atSeam: false);
            if (c.Verdict != VerdictJump || !st.Drawn.Seed.HasValue || !s.Seed.HasValue
                || Math.Abs(st.Drawn.Shift - s.Shift) > 1.0
                || Math.Abs(s.LeadSeconds) > 1.0 || Math.Abs(st.Drawn.LeadSeconds) > 1.0
                || Math.Abs(st.Drawn.Seed.Value.endUT - s.Seed.Value.startUT) > TrajectoryMath.EdgeHoleSeconds)
                return c;
            Crossing there = Measure(st, st.Drawn, s, change, s.Seed.Value.startUT, atSeam: true);
            return there.Verdict == VerdictClean ? there : c;
        }

        // Between a planet and its moon the drawn coast ends at the recorded instant the moon's leg starts. A coast
        // aimed at a moon turns a corner of up to some hundred m/s there, so read a minute late on orbits that
        // meet it would be off by a good part of a small moon's sphere. A clock that stood between the two frames
        // leaves no such instant. The lead is a difference of two clocks, so on a launch that arrived later it is
        // never quite 0 again.
        private bool IsReadAtMoonEdge(in Sample from, in Sample to, double edgeUT)
            => from.Seed.HasValue && Math.Abs(from.Seed.Value.endUT - edgeUT) <= TrajectoryMath.EdgeHoleSeconds
                && Math.Abs(from.Shift - to.Shift) <= 1.0
                && Math.Abs(from.LeadSeconds) <= 1.0 && Math.Abs(to.LeadSeconds) <= 1.0
                && Usable(geometry.SoiRadius(from.Conic.bodyName)) && Usable(geometry.SoiRadius(to.Conic.bodyName));

        // The orbit went on from one built arc to the next around the same body: how far apart are the two
        // DRAWN orbits at the instant one ends and the other starts? Both are read inside their own arc, so
        // a clock jump over that instant measures it as well as a flight through it. A recorded piece on
        // either side is not one: the recording's own seams are not solved to meet.
        private void MeasureJoin(GhostTrack st, in Sample s)
        {
            if (st.DrawnLeg < 0 || !st.Drawn.Seed.HasValue || !s.Seed.HasValue)
                return;
            OrbitSegment from = st.Drawn.Seed.Value, to = s.Seed.Value;
            if (!SameName(from.bodyName, to.bodyName) || Math.Abs(from.endUT - to.startUT) > 1e-3
                || SameOrbit(from, to) || IsRecordedLeg(st.Legs, from) || IsRecordedLeg(st.Legs, to))
                return;
            var j = new Join
            {
                Pid = st.Pid, RecId = st.RecId, Cycle = s.Cycle, Body = to.bodyName,
                RecordedUT = to.startUT, Shift = s.Shift, GapMeters = double.NaN, Verdict = VerdictUnmeasured,
            };
            if (geometry.TryGapMeters(st.Drawn.Conic, to.startUT + st.Drawn.ReadShift,
                    s.Conic, to.startUT + s.ReadShift, to.startUT + s.Shift, out double gap) && IsFinite(gap))
            {
                j.GapMeters = gap;
                j.Verdict = gap <= JoinToleranceMeters ? VerdictClean : VerdictGap;
            }
            join = j;
        }

        private static bool IsRecordedLeg(List<OrbitSegment> legs, in OrbitSegment orbit)
        {
            for (int i = 0; i < legs.Count; i++)
                if (SameOrbit(legs[i], orbit))
                    return true;
            return false;
        }

        /// <summary>The arc hand-over the last <see cref="Observe"/> saw, if any.</summary>
        internal bool TryGetJoin(out Join seen)
        {
            seen = join.GetValueOrDefault();
            return join.HasValue;
        }

        private static void Arrive(GhostTrack st, in Sample s, int at, bool onOwnLeg)
        {
            st.Leg = at;
            st.LateFrames = 0;
            if (!onOwnLeg)
                return;
            st.Drawn = s;
            st.DrawnLeg = at;
        }

        private void CountUnmeasured(GhostTrack st, in Sample s, int upTo, string why, List<Crossing> output)
        {
            for (int i = st.Leg + 1; i <= upTo; i++)
                if (IsChange(st.Legs, i))
                    Add(NotMeasured(st, s, i, why), output);
        }

        private Crossing MeasureAtSeam(GhostTrack st, in Sample s, int change, int at)
        {
            double seamUT = st.Legs[change].startUT;
            string why =
                seamUT - st.Legs[change - 1].endUT > MaxReadPastLegSeconds ? WhyRecordedGap
                : st.DrawnLeg < 0 || !IsOneOrbit(st.Legs, st.DrawnLeg, change - 1) ? WhyOldLeg
                : !IsOneOrbit(st.Legs, change, at) ? WhyNewLeg
                : null;
            return why != null
                ? NotMeasured(st, s, change, why)
                : Measure(st, OnClockOf(st.Drawn, st.Legs[st.DrawnLeg], st.Legs[change - 1]),
                    OnClockOf(s, st.Legs[at], st.Legs[change]), change, seamUT, atSeam: true);
        }

        // An arc a launch stretches or shortens is one orbit in two pieces, the second told later or earlier: the ship is
        // on the same live orbit in both, and the offset of its clock differs by as much. A frame drawn on one piece is
        // read as the other's.
        private static Sample OnClockOf(Sample drawn, in OrbitSegment on, in OrbitSegment to)
        {
            double moved = to.aimedClockSeconds - on.aimedClockSeconds;
            drawn.Shift += moved;
            drawn.ReadShift += moved;
            return drawn;
        }

        private Crossing Measure(GhostTrack st, in Sample before, in Sample s, int change, double recordedUT, bool atSeam)
        {
            Crossing c = Named(st, s, change);
            c.RecordedUT = recordedUT;
            c.AtRecordedSeam = atSeam;
            double fromSoi = geometry.SoiRadius(c.FromBody), toSoi = geometry.SoiRadius(c.ToBody);
            bool useFrom = Usable(fromSoi) && (!Usable(toSoi) || fromSoi <= toSoi);
            c.SoiBody = useFrom ? c.FromBody : c.ToBody;
            c.SoiMeters = useFrom ? fromSoi : toSoi;
            // One live instant for both sides. They differ where the clock waited between the two frames
            // (a landing waits on the first instant of its planet's leg while the planet moves on). The orbit
            // around the outer body is a place in space at the live instant of its own frame; the other one
            // rides with its body, so that body is taken where it was then. A ship that waits on the outer
            // orbit has been left behind by then, and reads the jump it is about to make.
            c.Shift = useFrom ? s.Shift : before.Shift;
            // A ship that flew on while the clock stood reaches the edge at the live instant of the change.
            double flownOn = useFrom || atSeam ? 0.0
                : s.ArrivesLater ? s.Shift + s.LeadSeconds - c.Shift : -WentOver(st, s);
            c.Shift += flownOn;
            if (!Usable(c.SoiMeters)
                || !geometry.TryGapMeters(before.Conic, recordedUT + before.ReadShift + flownOn,
                    s.Conic, recordedUT + s.ReadShift, recordedUT + c.Shift, out c.GapMeters)
                || !IsFinite(c.GapMeters))
            {
                c.Verdict = VerdictUnmeasured;
                c.Why = WhyNoGeometry;
                c.GapMeters = c.Ratio = double.NaN;
                return c;
            }
            c.Ratio = c.GapMeters / c.SoiMeters;
            double allowance = st.Reaimed || s.LaunchLegs ? 0.0 : geometry.PhaseLockAllowance(c.SoiBody, s.Shift);
            c.Tolerance = CleanRatio + (IsFinite(allowance) && allowance > 0.0 ? allowance : 0.0);
            c.Verdict = c.Ratio <= CleanRatio ? VerdictClean
                : c.Ratio <= c.Tolerance ? VerdictPhaseLocked
                : VerdictJump;
            return c;
        }

        private static Crossing NotMeasured(GhostTrack st, in Sample s, int change, string why)
        {
            Crossing c = Named(st, s, change);
            c.Verdict = VerdictUnmeasured;
            c.Why = why;
            return c;
        }

        private static Crossing Named(GhostTrack st, in Sample s, int change) =>
            new Crossing
            {
                Pid = st.Pid, RecId = st.RecId, Cycle = s.Cycle, Shift = s.Shift, Reaimed = st.Reaimed,
                FromBody = st.Legs[change - 1].bodyName, ToBody = st.Legs[change].bodyName,
                RecordedUT = st.Legs[change].startUT, AtRecordedSeam = true,
                FromRecId = st.DrawnLeg < 0 || SameName(st.Drawn.RecId, st.RecId) ? null : st.Drawn.RecId,
                GapMeters = double.NaN, SoiMeters = double.NaN, Ratio = double.NaN, Tolerance = CleanRatio,
            };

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

        // --- the legs ---

        // The last leg started by headUT, never before `from`; -1 while there are none.
        private static int LegAt(List<OrbitSegment> legs, int from, double headUT)
        {
            int at = Math.Min(Math.Max(from, 0), legs.Count - 1);
            for (int i = at + 1; i < legs.Count; i++)
                if (legs[i].startUT <= headUT)
                    at = i;
            return at;
        }

        private static int NearestLegAround(List<OrbitSegment> legs, int from, string body, bool ahead)
        {
            for (int i = from; i >= 0; i--)
                if (SameName(legs[i].bodyName, body))
                    return i;
            for (int i = from + 1; ahead && i < legs.Count; i++)
                if (SameName(legs[i].bodyName, body))
                    return i;
            return from;
        }

        private static bool IsChange(List<OrbitSegment> legs, int i) =>
            i > 0 && !SameName(legs[i - 1].bodyName, legs[i].bodyName);

        private static int CountChanges(List<OrbitSegment> legs, int after, int upTo, out int first)
        {
            int count = 0;
            first = -1;
            for (int i = after + 1; i <= upTo; i++)
                if (IsChange(legs, i) && count++ == 0)
                    first = i;
            return count;
        }

        // Is the drawn orbit the one of leg `at`, or of another stored piece of the same coast? Told
        // by its body and epoch. ReadShift is set from any leg it could be, NaN when it is none.
        private static bool IsOnLeg(List<OrbitSegment> legs, int at, ref Sample s)
        {
            for (int i = 0; i < legs.Count; i++)
                if (TryReadShift(legs[i], s, out double shift)
                    && s.HeadUT <= legs[at].endUT + MaxReadPastLegSeconds
                    && IsOneOrbit(legs, Math.Min(i, at), Math.Max(i, at)))
                {
                    s.ReadShift = shift;
                    return true;
                }
            TryReadShift(legs, s, out s.ReadShift);
            return false;
        }

        private static bool TryReadShift(List<OrbitSegment> legs, in Sample s, out double shift)
        {
            for (int i = 0; i < legs.Count; i++)
                if (TryReadShift(legs[i], s, out shift))
                    return true;
            shift = double.NaN;
            return false;
        }

        // Is the drawn orbit this recorded one, told by body and epoch
        // (SeamEndpointOracle.IsEpochOnLiveClock), and on which clock: the ghost's shift once the
        // icon drive has moved the epoch, 0 while it is the recorded one.
        private static bool TryReadShift(in OrbitSegment recorded, in Sample s, out double shift)
        {
            shift = double.NaN;
            if (!SameName(recorded.bodyName, s.Conic.bodyName))
                return false;
            if (SeamEndpointOracle.IsEpochOnLiveClock(
                    s.Conic.epoch, recorded.epoch, s.Shift, out bool onRecordedClock))
                shift = s.Shift;
            else if (onRecordedClock)
                shift = 0.0;
            return IsFinite(shift);
        }

        // Stored pieces a to b are one coast: no other body between them, the same shape and plane,
        // whatever the epoch.
        private static bool IsOneOrbit(List<OrbitSegment> legs, int a, int b) =>
            a == b || (CountChanges(legs, a, b, out int _) == 0 && SameOrbit(legs[a], legs[b]));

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

        /// <summary>One line per hand-over between two built arcs.</summary>
        internal static string FormatJoin(in Join j) =>
            "seam-join pid=" + j.Pid.ToString(CultureInfo.InvariantCulture)
            + " recId=" + (j.RecId ?? "(null)") + " cycle=" + (j.Cycle ?? "(null)")
            + " body=" + (j.Body ?? "(null)") + " verdict=" + j.Verdict
            + " gap=" + Num(j.GapMeters, "F0") + "m tol=" + Num(JoinToleranceMeters, "F0")
            + "m recordedUT=" + Num(j.RecordedUT, "F1") + " liveUT=" + Num(j.RecordedUT + j.Shift, "F1");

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
