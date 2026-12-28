using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One stretch of a kerbal's replay in one motion.</summary>
    internal struct KerbalMotionSpan
    {
        public double startUT;
        /// <summary>When the motion itself began: earlier than <see cref="startUT"/> where the recording
        /// starts, or an override ends, in the middle of it.</summary>
        public double phaseUT;
        public EvaMotion motion;
    }

    /// <summary>The jetpack came out or went away.</summary>
    internal struct KerbalJetpackEdge
    {
        public double ut;
        public bool deployed;
    }

    /// <summary>
    /// What one kerbal of a recording does, as a list of spans in UT order: from his recorded motion
    /// changes, or worked out from his path where the recording has none
    /// (<see cref="KerbalMotionInference"/>). A pure function of the recording, read at any UT, so a loop,
    /// a seek and a rewatch need no replay state. Design: docs/parsek-flight-recorder-design.md 4.16.
    /// </summary>
    internal sealed class KerbalMotionTimeline
    {
        internal readonly List<KerbalMotionSpan> Spans = new List<KerbalMotionSpan>();
        internal readonly List<KerbalJetpackEdge> JetpackEdges = new List<KerbalJetpackEdge>();
        /// <summary>True when the spans were worked out, not recorded.</summary>
        internal bool Inferred;
        /// <summary>Surface gravity of the kerbal's body in g: a walk turns into a skip as it falls.</summary>
        internal double Gee = 1.0;

        /// <summary>The recorded motion changes and jetpack edges of one part; no spans when it has none.</summary>
        internal static KerbalMotionTimeline FromEvents(List<PartEvent> events, uint pid)
        {
            var timeline = new KerbalMotionTimeline();
            if (events == null) return timeline;
            for (int i = 0; i < events.Count; i++)
            {
                PartEvent e = events[i];
                if (e.partPersistentId != pid) continue;
                switch (e.eventType)
                {
                    case PartEventType.EvaMotionChanged:
                        var motion = (EvaMotion)(int)e.value;
                        // A newer build's motion: the kerbal goes on with what he did before it.
                        if (!KerbalMotionClips.Knows(motion)) break;
                        timeline.Add(e.ut, motion, e.ut - EvaMotionElapsed.Decode(e.moduleIndex));
                        break;
                    case PartEventType.EvaJetpackDeployed:
                    case PartEventType.EvaJetpackStowed:
                        timeline.AddJetpackEdge(e.ut, e.eventType == PartEventType.EvaJetpackDeployed);
                        break;
                }
            }
            return timeline;
        }

        /// <summary>Appends a span. A repeat of the motion under way changes nothing (the seed at an
        /// optimizer's cut, a merge of two halves), except a motion that plays once and starts anew.</summary>
        internal void Add(double startUT, EvaMotion motion, double phaseUT)
        {
            var span = new KerbalMotionSpan { startUT = startUT, motion = motion, phaseUT = phaseUT };
            int at = Spans.Count;
            // A debounced change is stamped with its true start, so it can lie before the event ahead of it.
            while (at > 0 && Spans[at - 1].startUT > startUT) at--;
            if (at > 0 && Spans[at - 1].motion == motion
                && (!KerbalMotionClips.PlaysOnce(motion) || phaseUT - Spans[at - 1].phaseUT < SameRunSeconds))
                return;
            Spans.Insert(at, span);
        }

        /// <summary>A repeated one-shot motion whose start agrees this closely is the same one.</summary>
        private const double SameRunSeconds = 0.05;

        internal void AddJetpackEdge(double ut, bool deployed)
        {
            if (JetpackEdges.Count > 0 && JetpackEdges[JetpackEdges.Count - 1].deployed == deployed) return;
            JetpackEdges.Add(new KerbalJetpackEdge { ut = ut, deployed = deployed });
        }

        /// <summary>The span at <paramref name="ut"/>; the first one also covers the time before it. -1 with none.</summary>
        internal int IndexAt(double ut)
        {
            if (Spans.Count == 0) return -1;
            int lo = 0, hi = Spans.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Spans[mid].startUT <= ut) lo = mid;
                else hi = mid - 1;
            }
            return lo;
        }

        /// <summary>Whether the jetpack is out at <paramref name="ut"/>, and since when (NaN: since before
        /// the recording). With no edge at all the ghost's own state answers.</summary>
        internal bool JetpackOutAt(double ut, bool withoutEdges, out double sinceUT)
        {
            sinceUT = double.NaN;
            if (JetpackEdges.Count == 0) return withoutEdges;
            bool deployed = !JetpackEdges[0].deployed;
            for (int i = 0; i < JetpackEdges.Count && JetpackEdges[i].ut <= ut; i++)
            {
                // The state a recording starts in is written as an event at its first moment.
                sinceUT = i == 0 && Spans.Count > 0 && JetpackEdges[i].ut <= Spans[0].startUT
                    ? double.NaN : JetpackEdges[i].ut;
                deployed = JetpackEdges[i].deployed;
            }
            return deployed;
        }

        /// <summary>Whether the kerbal has his welding gun in hand at span <paramref name="index"/>, and
        /// where the span that drew it is (-1 when the recording starts with it out).</summary>
        internal bool WeldGunOutAt(int index, out int drawnAt)
        {
            drawnAt = -1;
            for (int i = index; i >= 0; i--)
            {
                switch (Spans[i].motion)
                {
                    case EvaMotion.WeldGunDraw:
                        drawnAt = i;
                        return true;
                    case EvaMotion.WeldGunPutAway:
                        drawnAt = i;
                        return false;
                    case EvaMotion.Weld:
                    case EvaMotion.WeldSuspended:
                        // Welding with no draw before it: out since before the recording.
                        for (int j = i - 1; j >= 0; j--)
                            if (Spans[j].motion == EvaMotion.WeldGunDraw) { drawnAt = j; break; }
                        return true;
                }
            }
            return false;
        }
    }
}
