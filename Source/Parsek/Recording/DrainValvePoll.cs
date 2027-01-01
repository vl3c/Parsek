using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What <see cref="PartEventType.DrainValveOpened"/> and <see cref="PartEventType.DrainValveClosed"/> say,
    /// for the recorders, the readers of a recording and the ghost.
    /// </summary>
    internal static class DrainValveEvents
    {
        /// <summary>A plume index: no plume, the gas one (fuel, oxidizer, monopropellant, xenon), the one
        /// of ore. The FX groups are the two a stock resource's drain definition names.</summary>
        internal const int NoPlume = 0;
        internal const int GasPlume = 1;
        internal const int ParticlePlume = 2;
        internal const string GasGroup = "gasDraining";
        internal const string ParticleGroup = "particlesDraining";

        /// <summary>DrainValveClosed: the player shut it, the tank ran empty, the recorder stopped watching.</summary>
        internal const float ShutByHand = 0f;
        internal const float RanEmpty = -1f;
        internal const float NoLongerWatched = -2f;

        internal static bool IsEvent(PartEventType type)
            => type == PartEventType.DrainValveOpened || type == PartEventType.DrainValveClosed;

        /// <summary>Somebody opened, set or shut the valve; else it only says what the valve is doing.</summary>
        internal static bool IsPlayerAct(PartEvent evt) => IsEvent(evt.eventType) && evt.value >= 0f;

        /// <summary>The valve did this, or the player: not a recorder that took over or stopped.</summary>
        internal static bool HappenedToTheValve(PartEvent evt)
            => evt.eventType == PartEventType.DrainValveOpened
                ? evt.value >= 0f
                : evt.eventType == PartEventType.DrainValveClosed && evt.value > NoLongerWatched;

        /// <summary>The drain rate in percent of the tank for each second (stock: 1 to 20).</summary>
        internal static float Rate(PartEvent evt)
            => evt.eventType == PartEventType.DrainValveOpened ? Math.Abs(evt.value) : 0f;

        /// <summary>Stock's <c>FXGroup.SetPower(drainRate * 0.05f)</c> (ModuleResourceDrain, KSP 1.12.5).</summary>
        internal static float PlumePower(PartEvent evt) => Rate(evt) * 0.05f;
    }

    /// <summary>
    /// Records a drain valve (stock FTE-1, <c>ModuleResourceDrain</c>): one event when it opens, one when it
    /// shuts, also by itself on an empty tank, and one when the rate or what it drains is set while it is open.
    /// Shared by the active and the background recorder, one object each; on a ship without a valve a poll is
    /// one null check.
    /// <para>What the replay shows without another event is read from the recording (its last event of the
    /// valve, else shut), as <see cref="PartPaintPoll"/> does, so no start seed is needed. A valve this recorder
    /// finds open is a statement, not an act of the player: the value's sign keeps the two apart.</para>
    /// <para>Stock drains only while the part is loaded, also packed in time warp. A recorder that stops
    /// watching an open valve (<see cref="Finish"/>) closes it at that moment, so that the stretch in which
    /// fuel left is never the quiet ending that is cut; the next one states it open again.</para>
    /// </summary>
    internal sealed class DrainValvePoll
    {
        /// <summary>A changed rate or choice is finished when nothing changed for this long.</summary>
        internal const double SettleSeconds = 0.5;
        /// <summary>Half the slider's step.</summary>
        internal const float SameRate = 0.05f;

        /// <summary>What the valve is doing now.</summary>
        internal struct Reading
        {
            internal bool Open;
            /// <summary>Something it is set to let out is in reach.</summary>
            internal bool HasContent;
            /// <summary>It is set to let something out, and none of that is left.</summary>
            internal bool Empty;
            /// <summary>What it is set to let out, one bit for each resource of the tank.</summary>
            internal int Chosen;
            internal float Rate;
            internal int Plume;
            internal double SecondsToEmpty;
        }

        internal sealed class Track
        {
            internal bool Seen;
            internal bool Open;
            internal float Rate;
            internal int Chosen;
            internal int Plume;
            internal bool Pending;
            internal float PendingRate;
            internal int PendingChosen;
            internal int PendingPlume;
            internal double PendingSinceUT;
            /// <summary>When the tank runs dry at the rate last seen; NaN = not known.</summary>
            internal double EmptyUT = double.NaN;
            internal double LastUT = double.NaN;
        }

        private List<KeyValuePair<Part, ModuleResourceDrain>> valves;
        private readonly Dictionary<uint, Track> tracks = new Dictionary<uint, Track>();

        internal bool HasValves => valves != null;

        /// <summary>Finds the ship's valves. Called where the recorders collect their other modules; what is
        /// known of a valve that stays is kept.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Collect(Vessel v)
        {
            valves = null;
            if (v == null || v.parts == null) return;
            foreach (Part part in v.parts)
            {
                ModuleResourceDrain valve = part == null || part.Modules == null
                    ? null : part.FindModuleImplementing<ModuleResourceDrain>();
                if (valve == null) continue;
                if (valves == null) valves = new List<KeyValuePair<Part, ModuleResourceDrain>>();
                valves.Add(new KeyValuePair<Part, ModuleResourceDrain>(part, valve));
            }
        }

        internal void Forget() => tracks.Clear();

        /// <summary>Reads the valves and appends what changed to <paramref name="events"/>.
        /// <paramref name="recording"/> is what is saved of the flight so far; <paramref name="events"/> may be
        /// its own list or the recorder's. Returns the events written. No <paramref name="logTag"/>, no log line:
        /// nothing is recorded yet (<see cref="Acts"/>).</summary>
        internal int Poll(Vessel v, double ut, Recording recording, List<PartEvent> events, string logTag)
            => valves == null ? 0 : PollValves(v, ut, recording, events, logTag, finish: false);

        /// <summary>This recorder stops watching at <paramref name="ut"/>: a valve still open is closed there.</summary>
        internal int Finish(Vessel v, double ut, Recording recording, List<PartEvent> events, string logTag)
            => valves == null ? 0 : PollValves(v, ut, recording, events, logTag, finish: true);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int PollValves(Vessel v, double ut, Recording recording, List<PartEvent> events, string logTag, bool finish)
        {
            int before = events.Count;
            for (int i = 0; i < valves.Count; i++)
            {
                Part part = valves[i].Key;
                // A dead or departed part: its decoupled or destroyed event ends the plume.
                if (part == null || v == null || part.vessel != v) continue;
                uint pid = part.persistentId;
                if (!tracks.TryGetValue(pid, out Track track))
                    tracks[pid] = track = NewTrack(recording, events, pid);
                int from = events.Count;
                string name = part.partInfo?.name ?? "unknown";
                Step(track, pid, name, Read(part, valves[i].Value, track.Open), ut, finish, events);
                for (int e = from; logTag != null && e < events.Count; e++) Log(events[e], logTag);
            }
            if (finish) tracks.Clear();
            return events.Count - before;
        }

        private static void Log(PartEvent evt, string logTag)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            string head = $"Part event: {evt.eventType} '{evt.partName ?? "unknown"}' " +
                $"pid={evt.partPersistentId.ToString(ic)} ut={evt.ut.ToString("F2", ic)}";
            ParsekLog.Info(logTag, evt.eventType == PartEventType.DrainValveOpened
                ? $"{head} rate={DrainValveEvents.Rate(evt).ToString("F1", ic)} plume={evt.moduleIndex.ToString(ic)} " +
                    $"by={(evt.value >= 0f ? "player" : "found-open")}"
                : $"{head} by={(evt.value >= 0f ? "player" : evt.value > DrainValveEvents.NoLongerWatched ? "empty" : "recorder-stop")}");
        }

        // Stock's own reads (ModuleResourceDrain.DrainPart, DrainResourceNotFinished, UpdateVFXToUse): the
        // amounts of the PARENT tank, or of all tanks it can draw from with the flow mode on, and the plume
        // group that plays.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Reading Read(Part part, ModuleResourceDrain valve, bool wasOpen)
        {
            var now = new Reading
            {
                Open = valve.IsDraining, Rate = valve.drainRate, SecondsToEmpty = double.NaN,
            };
            if (!now.Open && !wasOpen) return now;
            Part tank = part.parent;
            if (tank == null || valve.resourcesAvailable == null) return now;
            int chosen = 0;
            for (int i = 0; i < valve.resourcesAvailable.Count; i++)
            {
                PartResource resource = valve.resourcesAvailable[i];
                if (resource == null || resource.info == null || !valve.IsResourceDraining(resource)) continue;
                chosen++;
                now.Chosen |= 1 << (i & 31);
                tank.GetConnectedResourceTotals(resource.info.id,
                    valve.flowMode ? resource.info.resourceFlowMode : ResourceFlowMode.NO_FLOW,
                    out double amount, out double _);
                if (!(amount > 0.0)) continue;
                now.HasContent = true;
                double perSecond = resource.maxAmount * valve.drainRate * 0.01;
                double seconds = perSecond > 0.0 ? amount / perSecond : double.PositiveInfinity;
                if (double.IsNaN(now.SecondsToEmpty) || seconds > now.SecondsToEmpty) now.SecondsToEmpty = seconds;
            }
            now.Empty = chosen > 0 && !now.HasContent;
            if (now.Open)
                now.Plume = Plays(part, DrainValveEvents.GasGroup) ? DrainValveEvents.GasPlume
                    : Plays(part, DrainValveEvents.ParticleGroup) ? DrainValveEvents.ParticlePlume
                    : DrainValveEvents.NoPlume;
            return now;
        }

        private static bool Plays(Part part, string group)
        {
            FXGroup fx = part.findFxGroup(group);
            return fx != null && fx.Active;
        }

        /// <summary>Pure: appends what this poll adds to the recording.</summary>
        internal static void Step(Track track, uint pid, string partName, Reading now, double ut, bool finish,
            List<PartEvent> events)
        {
            bool first = !track.Seen;
            track.Seen = true;
            // Stock flips a valve with nothing to let out open for a frame; that is no drain.
            bool open = now.Open && (track.Open || now.HasContent);

            if (!open && track.Open)
            {
                // Time warp steps over the moment the tank ran dry; the rate says when it was.
                bool empty = now.Empty && !first;
                double at = empty && track.EmptyUT < ut ? Math.Max(track.EmptyUT, track.LastUT) : ut;
                events.Add(Closed(pid, partName, at, empty ? DrainValveEvents.RanEmpty
                    : first ? DrainValveEvents.NoLongerWatched : DrainValveEvents.ShutByHand));
                track.Open = track.Pending = false;
            }
            else if (open && !track.Open)
            {
                Take(track, now);
                events.Add(Opened(pid, partName, ut, now.Rate, now.Plume, act: !first));
            }
            else if (open)
            {
                if (first) track.Chosen = now.Chosen;
                if (Same(track, now)) track.Pending = false;
                else
                {
                    if (!track.Pending || now.Chosen != track.PendingChosen || now.Plume != track.PendingPlume
                        || Math.Abs(now.Rate - track.PendingRate) > 0f)
                    {
                        track.Pending = true;
                        track.PendingRate = now.Rate;
                        track.PendingChosen = now.Chosen;
                        track.PendingPlume = now.Plume;
                        track.PendingSinceUT = ut;
                    }
                    if (first || finish || ut - track.PendingSinceUT >= SettleSeconds)
                    {
                        // The plume alone changes when one of two resources runs out.
                        bool act = !first && (now.Chosen != track.Chosen || !SameRateAs(track, now));
                        Take(track, now);
                        events.Add(Opened(pid, partName, track.PendingSinceUT, now.Rate, now.Plume, act));
                    }
                }
            }

            track.LastUT = ut;
            track.EmptyUT = track.Open ? ut + now.SecondsToEmpty : double.NaN;
            if (finish) Stop(track, pid, partName, ut, events);
        }

        private static void Stop(Track track, uint pid, string partName, double ut, List<PartEvent> events)
        {
            if (!track.Open) return;
            events.Add(Closed(pid, partName, ut, DrainValveEvents.NoLongerWatched));
            track.Open = track.Pending = false;
        }

        private static void Take(Track track, Reading now)
        {
            track.Open = true;
            track.Pending = false;
            track.Rate = now.Rate;
            track.Chosen = now.Chosen;
            track.Plume = now.Plume;
        }

        private static bool Same(Track track, Reading now)
            => now.Chosen == track.Chosen && now.Plume == track.Plume && SameRateAs(track, now);

        private static bool SameRateAs(Track track, Reading now) => Math.Abs(now.Rate - track.Rate) < SameRate;

        private static PartEvent Opened(uint pid, string partName, double ut, float rate, int plume, bool act)
            => new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = PartEventType.DrainValveOpened, partName = partName,
                value = act ? rate : -rate, moduleIndex = plume,
            };

        private static PartEvent Closed(uint pid, string partName, double ut, float how)
            => new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = PartEventType.DrainValveClosed, partName = partName,
                value = how,
            };

        /// <summary>Pure: the player opened a valve, or set one that was open.</summary>
        internal static bool PlayerOpenedOne(List<PartEvent> events)
        {
            for (int i = 0; i < events.Count; i++)
                if (events[i].eventType == PartEventType.DrainValveOpened && DrainValveEvents.IsPlayerAct(events[i]))
                    return true;
            return false;
        }

        /// <summary>
        /// Pure: what the player did to the valves of a ship before its recording started, as events of the
        /// start. <paramref name="watched"/> is what a poll wrote until then. A parked ship no saved flight owns
        /// starts its recording AFTER its first change; when that is a valve, the recorder alone finds it open,
        /// or empty again, and the visit holds no act of the player. A valve nobody touched is left to the
        /// recorder, which states it.
        /// </summary>
        internal static List<PartEvent> Acts(List<PartEvent> watched, double startUT)
        {
            var acts = new List<PartEvent>();
            var done = new HashSet<uint>();
            for (int i = 0; watched != null && i < watched.Count; i++)
            {
                uint pid = watched[i].partPersistentId;
                if (!done.Add(pid)) continue;
                bool touched = false, opened = false;
                PartEvent? open = null, last = null;
                for (int e = i; e < watched.Count; e++)
                {
                    PartEvent evt = watched[e];
                    if (evt.partPersistentId != pid) continue;
                    last = evt;
                    touched |= DrainValveEvents.IsPlayerAct(evt);
                    if (evt.eventType != PartEventType.DrainValveOpened) continue;
                    opened |= DrainValveEvents.IsPlayerAct(evt);
                    open = evt;
                }
                if (!touched) continue;
                if (open.HasValue)
                    acts.Add(Opened(pid, open.Value.partName, startUT, DrainValveEvents.Rate(open.Value),
                        open.Value.moduleIndex, act: opened));
                if (last.Value.eventType == PartEventType.DrainValveClosed)
                    acts.Add(Closed(pid, last.Value.partName, startUT, last.Value.value));
            }
            return acts;
        }

        /// <summary>Pure: a valve as the recording leaves it at its end so far; shut when it says nothing.</summary>
        internal static Track NewTrack(Recording recording, List<PartEvent> own, uint pid)
        {
            PartEvent? last = null;
            Take(recording?.PartEvents);
            if (!ReferenceEquals(own, recording?.PartEvents)) Take(own);
            var track = new Track();
            if (last.HasValue && last.Value.eventType == PartEventType.DrainValveOpened)
            {
                track.Open = true;
                track.Rate = DrainValveEvents.Rate(last.Value);
                track.Plume = last.Value.moduleIndex;
            }
            return track;

            void Take(List<PartEvent> events)
            {
                for (int i = 0; events != null && i < events.Count; i++)
                    if (DrainValveEvents.IsEvent(events[i].eventType) && events[i].partPersistentId == pid
                        && (!last.HasValue || events[i].ut >= last.Value.ut)) last = events[i];
            }
        }
    }
}
