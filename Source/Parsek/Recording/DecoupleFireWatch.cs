using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What a recorded <see cref="PartEventType.Decoupled"/> event says about a decoupler firing
    /// behind its joint break, carried in the event's <c>value</c> field (design-part-ghost-parity.md
    /// G.7, "Y4 torn decouplers"). A Decoupled event wrote 0 there before this, so 0 reads as
    /// <see cref="Unrecorded"/> and playback keeps the structural rule for it.
    /// </summary>
    internal enum DecoupleFireState
    {
        /// <summary>The recorder said nothing (older recordings, the fallback split event).</summary>
        Unrecorded = 0,
        /// <summary>Stock fired a decoupler on this joint (its <c>onStageSeparation</c> named a side).</summary>
        Fired = 1,
        /// <summary>The joint broke and no decoupler on either side fired in the same call.</summary>
        NotFired = 2,
    }

    /// <summary>The <see cref="DecoupleFireState"/> encoding on a part event. Pure.</summary>
    internal static class DecoupleFire
    {
        internal const float FiredValue = 1f;
        internal const float NotFiredValue = 2f;

        /// <summary>The fire state a part event carries; <see cref="DecoupleFireState.Unrecorded"/>
        /// for any other event type or value.</summary>
        internal static DecoupleFireState Read(PartEvent evt)
        {
            if (evt.eventType != PartEventType.Decoupled) return DecoupleFireState.Unrecorded;
            if (evt.value == FiredValue) return DecoupleFireState.Fired;
            if (evt.value == NotFiredValue) return DecoupleFireState.NotFired;
            return DecoupleFireState.Unrecorded;
        }

        internal static PartEvent With(PartEvent evt, DecoupleFireState state)
        {
            evt.value = state == DecoupleFireState.Fired ? FiredValue
                : state == DecoupleFireState.NotFired ? NotFiredValue : 0f;
            return evt;
        }

        internal static string Word(DecoupleFireState state)
        {
            switch (state)
            {
                case DecoupleFireState.Fired: return "fired";
                case DecoupleFireState.NotFired: return "not-fired";
                default: return "unrecorded";
            }
        }
    }

    /// <summary>
    /// The Decoupled events one recorder wrote for joint breaks of the current call, waiting for
    /// stock's fire signal. Decompiled KSP 1.12.5: <c>ModuleDecouple.OnDecouple</c> and
    /// <c>ModuleAnchoredDecoupler.OnDecouple</c> burst their FX, decouple the joint (the
    /// synchronous <c>onPartJointBreak</c> the recorder writes), then fire
    /// <c>GameEvents.onStageSeparation</c> with the decoupler as origin, all in one call at one UT.
    /// A joint that breaks under force (<c>PartJoint.OnJointBreak</c> -&gt;
    /// <c>Part.OnPartJointBreak</c> -&gt; <c>Part.decouple</c>) fires no stage separation, so its
    /// event keeps <see cref="DecoupleFireState.NotFired"/>. Several Update frames can share one UT
    /// between physics steps, so a joint torn in the physics step and a decoupler the player stages
    /// on one side of it before UT moves would otherwise read as one call: each wait carries the
    /// call scope it was written in (frame and physics-step phase, <see cref="ReadCallScope"/>) and
    /// only a fire in the same scope marks it; every wait is dropped once a fire has been handled.
    /// Pure apart from <see cref="ReadCallScope"/>: holds list references only.
    /// </summary>
    internal sealed class DecoupleFireWatch
    {
        private struct Waiting
        {
            public List<PartEvent> Events;
            public int Index;
            public uint ChildPid;
            public uint ParentPid;
            public double UT;
            public long Scope;
        }

        private readonly List<Waiting> waiting = new List<Waiting>();

        internal int WaitingCount => waiting.Count;

        /// <summary>
        /// Stamps <paramref name="events"/>[<paramref name="index"/>] (a Decoupled event just
        /// written) not fired and waits for a fire of either joint side at its UT. Entries of an
        /// earlier UT can no longer be fired and are dropped. Returns false (nothing stamped) for
        /// an index that is not a Decoupled event.
        /// </summary>
        internal bool Note(List<PartEvent> events, int index, uint parentPid, long scope)
        {
            if (events == null || index < 0 || index >= events.Count) return false;
            PartEvent evt = events[index];
            if (evt.eventType != PartEventType.Decoupled) return false;
            DropOtherThan(evt.ut);
            events[index] = DecoupleFire.With(evt, DecoupleFireState.NotFired);
            waiting.Add(new Waiting
            {
                Events = events,
                Index = index,
                ChildPid = evt.partPersistentId,
                ParentPid = parentPid,
                UT = evt.ut,
                Scope = scope,
            });
            return true;
        }

        /// <summary>
        /// Stock fired the decoupler <paramref name="decouplerPid"/> at <paramref name="ut"/> in
        /// call scope <paramref name="scope"/>: every waiting event of that UT and scope whose joint
        /// has it on either side reads fired. A decoupler's joints all break inside its own call,
        /// before its fire, so no wait left after a fire can belong to a later one: all are dropped.
        /// Returns how many events changed.
        /// </summary>
        internal int MarkFired(uint decouplerPid, double ut, long scope)
        {
            int marked = 0;
            for (int i = 0; decouplerPid != 0 && i < waiting.Count; i++)
            {
                Waiting w = waiting[i];
                if (w.UT != ut || w.Scope != scope) continue;
                if (w.ChildPid != decouplerPid && w.ParentPid != decouplerPid) continue;
                int at = Locate(w);
                if (at < 0) continue;
                w.Events[at] = DecoupleFire.With(w.Events[at], DecoupleFireState.Fired);
                marked++;
            }
            waiting.Clear();
            return marked;
        }

        /// <summary>
        /// The call scope of a joint break or a fire: Unity's frame and whether it runs in the
        /// physics step (a joint torn by physics or a crash) or outside it (staging, an action
        /// group, a click). 0 where Unity cannot be read (the headless test host).
        /// </summary>
        internal static long ReadCallScope()
        {
            try { return ReadCallScopeCore(); }
            catch (Exception) { return 0; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long ReadCallScopeCore()
            => (long)UnityEngine.Time.frameCount * 2 + (UnityEngine.Time.inFixedTimeStep ? 1 : 0);

        internal void Clear() => waiting.Clear();

        private void DropOtherThan(double ut)
        {
            for (int i = waiting.Count - 1; i >= 0; i--)
                if (waiting[i].UT != ut) waiting.RemoveAt(i);
        }

        /// <summary>The waiting event's index now: its own slot, else the newest matching event.</summary>
        private static int Locate(Waiting w)
        {
            List<PartEvent> list = w.Events;
            if (list == null) return -1;
            if (w.Index < list.Count && Matches(list[w.Index], w)) return w.Index;
            for (int i = list.Count - 1; i >= 0; i--)
                if (Matches(list[i], w)) return i;
            return -1;
        }

        private static bool Matches(PartEvent e, Waiting w)
            => e.eventType == PartEventType.Decoupled && e.partPersistentId == w.ChildPid && e.ut == w.UT
               && DecoupleFire.Read(e) == DecoupleFireState.NotFired;
    }
}
