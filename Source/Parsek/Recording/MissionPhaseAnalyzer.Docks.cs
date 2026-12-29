using System;
using System.Collections.Generic;

namespace Parsek
{
    // Docks (design section 4.3): a dock in a stay opens a Docked phase; it ends at the undock,
    // or earlier where the joined ships leave the stay (4.8.3: the maneuver that takes the ship
    // out of a stay opens the next leg). A dock during a leg is an event of that leg.
    internal static partial class MissionPhaseAnalyzer
    {
        // Lays the docks over the marks the line has without them. The base marks are read from
        // a copy, so what one dock changed never decides what the next one is.
        private static void ApplyDockMarks(GroupState st)
        {
            List<ProfileAnchorInput> docks = AnchorsOf(st.Ctx, ProfileEventKind.Docking);
            var flown = new List<Mark>(st.Marks);
            foreach (ProfileAnchorInput dock in docks)
            {
                ProfileAnchorInput undock = NextAnchor(st.Ctx, ProfileEventKind.Undocking, dock.UT);
                double end = undock != null ? undock.UT : double.PositiveInfinity;
                st.Ctx.Plan.JoinedSpans.Add(new ProfileJoinedSpan { StartUT = dock.UT, EndUT = end, Partner = dock.RefName });

                Mark at = LastMarkAt(flown, dock.UT);
                // Past the last section nothing says what was flown, so the dock opens its phase.
                bool inTail = dock.UT > st.Ctx.PhasesEndUT + 1e-6;
                if (!inTail && at != null && !IsStay(at.Kind)) continue;

                Mark leaving = null;
                foreach (Mark m in flown)
                    if (m.UT > dock.UT && m.UT < end - 1e-6 && LeavesDock(at, m)) { leaving = m; break; }
                double until = leaving != null ? leaving.UT : end;
                st.Marks.RemoveAll(m => m != leaving && m.UT > dock.UT && m.UT <= until);
                Mark resume = LastMarkAt(flown, until);
                InsertMark(st.Marks, new Mark
                {
                    UT = dock.UT, Kind = ProfilePhaseKind.Docked, Body = (at ?? resume)?.Body, Rule = "dock", Anchor = dock,
                });
                if (leaving != null || undock == null || resume == null) continue;
                InsertMark(st.Marks, new Mark { UT = undock.UT, Kind = KindAfterUndock(resume.Kind), Body = resume.Body, Rule = "undock" });
            }
        }

        // The phase that was flying resumes after the undock: a rendezvous as the orbit, and a
        // launch that docked before it left the ground as a stay on the surface (it is no longer
        // waiting for its launch, and a Prelaunch phase has no row).
        private static ProfilePhaseKind KindAfterUndock(ProfilePhaseKind k)
            => k == ProfilePhaseKind.Rendezvous ? ProfilePhaseKind.Orbit
                : k == ProfilePhaseKind.Prelaunch ? ProfilePhaseKind.SurfaceStay : k;

        // What a dock is made in without being an event of a leg: an orbit, the approach that
        // ends at the dock, the ground, or a stretch no rule named (no orbit was recorded).
        private static bool IsStay(ProfilePhaseKind k)
            => k == ProfilePhaseKind.Orbit || k == ProfilePhaseKind.Rendezvous || k == ProfilePhaseKind.SurfaceStay
               || k == ProfilePhaseKind.Prelaunch || k == ProfilePhaseKind.Unclassified;

        // Does the joined ship leave the stay it docked in at this mark? A leg, another body, or
        // a rendezvous with a further ship; an orbit change on the same body opens no mark of its
        // own, and the marks an orbit or the ground can still open there are the same stay.
        private static bool LeavesDock(Mark at, Mark m)
            => !IsStay(m.Kind) || m.Kind == ProfilePhaseKind.Rendezvous
               || (at != null && !string.IsNullOrEmpty(at.Body) && !string.IsNullOrEmpty(m.Body) && !SameBodyStrict(at.Body, m.Body));

        private static Mark LastMarkAt(List<Mark> marks, double ut)
        {
            Mark at = null;
            foreach (Mark m in marks)
                if (m.UT <= ut) at = m;
            return at;
        }

        private static List<ProfileAnchorInput> AnchorsOf(Ctx ctx, ProfileEventKind kind)
        {
            var list = new List<ProfileAnchorInput>();
            foreach (ProfileAnchorInput a in ctx.Line.Anchors)
                if (a.Kind == kind) list.Add(a);
            list.Sort((a, b) => a.UT.CompareTo(b.UT));
            return list;
        }

        // A burn toward the next dock opens its Rendezvous once per dock, so one flown after an
        // earlier dock (joined or not) opens the next one. A burn of joined ships that undock
        // before that dock only moves them (a tug): the way to the dock starts after the undock.
        private static void OnRendezvousBurn(GroupState st, Item b)
        {
            ProfileAnchorInput dock = NextAnchor(st.Ctx, ProfileEventKind.Docking, b.BurnEnd);
            Mark last = st.HasCurrent ? st.Marks[st.Marks.Count - 1] : null;
            if (last != null && last.Kind == ProfilePhaseKind.Rendezvous && last.Anchor == dock) return;
            if (dock != null && IsJoinedAt(st.Ctx, b.BurnStart))
            {
                ProfileAnchorInput undock = NextAnchor(st.Ctx, ProfileEventKind.Undocking, b.BurnEnd);
                if (undock != null && undock.UT <= dock.UT) return;
            }
            var m = new Mark
            {
                UT = b.BurnStart, Kind = ProfilePhaseKind.Rendezvous, Body = b.Body, Rule = b.BurnRule, Anchor = dock,
            };
            if (last != null && last.Kind == ProfilePhaseKind.Rendezvous) st.Marks.Add(m);
            else Begin(st, m.UT, m.Kind, m.Body, m.Rule, null, dock);
        }

        // The last dock or undock before `ut` was a dock.
        private static bool IsJoinedAt(Ctx ctx, double ut)
        {
            ProfileAnchorInput last = null;
            foreach (ProfileAnchorInput a in ctx.Line.Anchors)
                if ((a.Kind == ProfileEventKind.Docking || a.Kind == ProfileEventKind.Undocking) && a.UT <= ut
                    && (last == null || a.UT >= last.UT))
                    last = a;
            return last != null && last.Kind == ProfileEventKind.Docking;
        }
    }
}
