using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Keeps a part state that swings back and forth from filling the recording. A coolant loop at
    /// its balance point turns its radiators hot and cold at every physics step in time warp, and
    /// each turn is a part event.
    ///
    /// <para>One channel is one part, one kind of state and one module. A change counts as a
    /// return when it goes back to a state the channel was in a moment ago, so a state that only
    /// moves on (a tank running dry, an arm on its way) never counts. After
    /// <see cref="ReturnsToHold"/> returns inside the window the channel is held: one event says
    /// what it stands at meanwhile (a glow at its middle level, anything else switched on), and
    /// nothing more is written until it has been quiet for <see cref="QuietPolls"/> polls. Then
    /// the state it ended in is written, dated when it began.</para>
    ///
    /// <para>Everything is counted in polls (one per physics step), not game seconds: a step is
    /// 0.02 s at 1x and 20 s at 1000x. The window is short off rails for states a player switches
    /// by hand, so no hand is fast enough to be held.</para>
    ///
    /// <para>The recorders' tracking sets are not touched: they hold the live state all along, so
    /// a seed or a hand-over reads the truth.</para>
    /// </summary>
    internal sealed class PartStateFlickerGate
    {
        internal const int ReturnsToHold = 8;
        /// <summary>Returns that hold a channel again soon after it was let go.</summary>
        internal const int ReturnsToHoldAgain = 2;
        internal const int PackedWindowPolls = 1500;
        internal const int GlowWindowPolls = 1000;
        internal const int HandWindowPolls = 100;
        internal const int QuietPolls = 500;
        /// <summary>What a glow event written for a held channel carries: between its two levels.</summary>
        internal const float HeldGlowValue = 0.5f;

        private const int RememberedStates = 4;

        internal enum Family { None, Glow, Deploy, Light, Bay, Gear, Converter, Clip, Spin }

        private sealed class Channel
        {
            public Family Family;
            public readonly List<long> States = new List<long>(RememberedStates);
            public readonly Queue<int> Returns = new Queue<int>(ReturnsToHold);
            public PartEvent Written;
            public PartEvent Latest;
            public bool Holding;
            public int HeldChanges;
            public int LastChangePoll;
            public bool WasHeld;
            public int LetGoPoll;
        }

        private readonly Dictionary<ulong, Channel> channels = new Dictionary<ulong, Channel>();
        private readonly List<ulong> due = new List<ulong>();
        private int poll;
        private bool packed;
        private int holding;

        internal int HoldingCount => holding;

        /// <summary>One poll of the vessel begins.</summary>
        internal void BeginPoll(bool vesselPacked)
        {
            poll++;
            packed = vesselPacked;
        }

        /// <summary>
        /// Writes <paramref name="evt"/> to the sink, or keeps it back. True when it was written:
        /// the caller then logs its own line.
        /// </summary>
        internal bool Offer(PartEvent evt, PartPollSink sink)
        {
            Family family = FamilyOf(evt);
            if (family == Family.None)
            {
                sink.Events.Add(evt);
                return true;
            }

            ulong key = KeyOf(evt, family);
            if (!channels.TryGetValue(key, out Channel channel))
                channels[key] = channel = new Channel { Family = family };

            NoteState(channel, StateOf(evt, family));
            channel.Latest = evt;
            channel.LastChangePoll = poll;
            if (channel.Holding)
            {
                channel.HeldChanges++;
                return false;
            }
            if (!ShouldHold(channel))
            {
                channel.Written = evt;
                sink.Events.Add(evt);
                return true;
            }

            Hold(channel, evt, sink);
            return false;
        }

        /// <summary>One poll of the vessel is over: lets go of every channel quiet for long enough.
        /// Returns how many events that wrote, each dated back to when its state began.</summary>
        internal int EndPoll(PartPollSink sink)
        {
            if (holding == 0) return 0;
            due.Clear();
            foreach (KeyValuePair<ulong, Channel> pair in channels)
                if (pair.Value.Holding && poll - pair.Value.LastChangePoll >= QuietPolls) due.Add(pair.Key);
            int written = 0;
            for (int i = 0; i < due.Count; i++)
                if (LetGo(channels[due[i]], sink, "quiet")) written++;
            return written;
        }

        /// <summary>
        /// The recorder stops polling this vessel (the recording ends or changes hands): writes the
        /// state every held channel is in and forgets all of them. Returns how many events it wrote.
        /// </summary>
        internal int Finish(PartPollSink sink)
        {
            int written = LetGoOfAll(sink, "finish");
            Clear();
            return written;
        }

        /// <summary>
        /// A save writes the recording now and the recorder goes on: every held channel writes the
        /// state it is in, for a load of that save has no gate to do it. One that still swings is
        /// held again after <see cref="ReturnsToHoldAgain"/> returns.
        /// </summary>
        internal int SettleForSave(PartPollSink sink) => LetGoOfAll(sink, "save");

        private int LetGoOfAll(PartPollSink sink, string reason)
        {
            if (holding == 0) return 0;
            int written = 0;
            foreach (Channel channel in channels.Values)
                if (channel.Holding && LetGo(channel, sink, reason)) written++;
            return written;
        }

        internal void Clear()
        {
            channels.Clear();
            holding = 0;
        }

        private void NoteState(Channel channel, long state)
        {
            int at = channel.States.IndexOf(state);
            if (at >= 0)
            {
                channel.States.RemoveAt(at);
                if (channel.Returns.Count == ReturnsToHold) channel.Returns.Dequeue();
                channel.Returns.Enqueue(poll);
            }
            else if (channel.States.Count == RememberedStates)
            {
                channel.States.RemoveAt(0);
            }
            channel.States.Add(state);
        }

        private bool ShouldHold(Channel channel)
        {
            int window = packed ? PackedWindowPolls
                : channel.Family == Family.Glow ? GlowWindowPolls : HandWindowPolls;
            while (channel.Returns.Count > 0 && poll - channel.Returns.Peek() > window) channel.Returns.Dequeue();
            bool again = channel.WasHeld && poll - channel.LetGoPoll <= window;
            return channel.Returns.Count >= (again ? ReturnsToHoldAgain : ReturnsToHold);
        }

        private void Hold(Channel channel, PartEvent evt, PartPollSink sink)
        {
            channel.Holding = true;
            channel.HeldChanges = 1;
            holding++;
            PartEvent? stand = StandingEvent(channel.Family, channel.Written, evt);
            if (stand.HasValue)
            {
                channel.Written = stand.Value;
                sink.Events.Add(stand.Value);
            }
            ParsekLog.Verbose(sink.Tag,
                $"Part state swings back and forth: '{evt.partName}' pid={evt.partPersistentId} " +
                $"midx={evt.moduleIndex} kind={channel.Family} packed={packed}; its changes are held, " +
                $"it stands at {channel.Written.eventType} from ut={Num(evt.ut)} (held now={HoldingCount}){sink.EventSuffix()}");
        }

        /// <summary>Returns whether the state it ended in had to be written.</summary>
        private bool LetGo(Channel channel, PartPollSink sink, string reason)
        {
            channel.Holding = false;
            channel.WasHeld = true;
            channel.LetGoPoll = poll;
            channel.Returns.Clear();
            holding--;
            PartEvent last = channel.Latest;
            bool write = StateOf(last, channel.Family) != StateOf(channel.Written, channel.Family);
            if (write)
            {
                channel.Written = last;
                InsertInOrder(sink.Events, last);
            }
            ParsekLog.Verbose(sink.Tag,
                $"Part state settled ({reason}): '{last.partName}' pid={last.partPersistentId} " +
                $"midx={last.moduleIndex} kind={channel.Family} at {last.eventType} since ut={Num(last.ut)} " +
                $"written={write} heldChanges={channel.HeldChanges}{sink.EventSuffix()}");
            channel.HeldChanges = 0;
            return write;
        }

        /// <summary>The event is older than what was written since: it goes where its time is, after
        /// the events of the same instant.</summary>
        private static void InsertInOrder(List<PartEvent> events, PartEvent evt)
        {
            int at = events.Count;
            while (at > 0 && events[at - 1].ut > evt.ut) at--;
            events.Insert(at, evt);
        }

        /// <summary>Pure: the event a channel stands at while it is held, or null when what is written
        /// last already says it.</summary>
        internal static PartEvent? StandingEvent(Family family, PartEvent written, PartEvent evt)
        {
            if (family == Family.Glow)
            {
                if (written.eventType == PartEventType.ThermalAnimationMedium) return null;
                evt.eventType = PartEventType.ThermalAnimationMedium;
                evt.value = HeldGlowValue;
                return evt;
            }
            return !IsOn(written) && IsOn(evt) ? evt : (PartEvent?)null;
        }

        internal static Family FamilyOf(PartEvent evt)
        {
            switch (evt.eventType)
            {
                case PartEventType.ThermalAnimationHot:
                case PartEventType.ThermalAnimationMedium:
                case PartEventType.ThermalAnimationCold:
                    return Family.Glow;
                case PartEventType.DeployableExtended:
                case PartEventType.DeployableRetracted:
                    return Family.Deploy;
                case PartEventType.LightOn:
                case PartEventType.LightOff:
                    return Family.Light;
                case PartEventType.CargoBayOpened:
                case PartEventType.CargoBayClosed:
                    return Family.Bay;
                case PartEventType.GearDeployed:
                case PartEventType.GearRetracted:
                    return Family.Gear;
                case PartEventType.ConverterActivated:
                case PartEventType.ConverterDeactivated:
                case PartEventType.ConvertersChanged:
                    return Family.Converter;
                case PartEventType.ModuleSpinStarted:
                case PartEventType.ModuleSpinStopped:
                    return Family.Spin;
                case PartEventType.ModuleClipPlayed:
                    // A clip that plays once is a run of its own, not a state.
                    return ModClipEvents.IsHeldLevel(evt.value) ? Family.Clip : Family.None;
                default:
                    return Family.None;
            }
        }

        private static ulong KeyOf(PartEvent evt, Family family)
            => ((ulong)evt.partPersistentId << 24) | ((ulong)(byte)family << 16) | (ushort)evt.moduleIndex;

        private static bool IsOn(PartEvent evt)
        {
            switch (evt.eventType)
            {
                case PartEventType.DeployableRetracted:
                case PartEventType.LightOff:
                case PartEventType.CargoBayClosed:
                case PartEventType.GearRetracted:
                case PartEventType.ConverterDeactivated:
                case PartEventType.ModuleSpinStopped:
                    return false;
                case PartEventType.ModuleClipPlayed:
                    return evt.value >= ModClipEvents.LevelEpsilon;
                default:
                    return true;
            }
        }

        /// <summary>One number per state. The value counts only where it is part of the state: a
        /// lamp's pattern, a clip's level, which converters run (its sign says who switched them).</summary>
        private static long StateOf(PartEvent evt, Family family)
        {
            bool valueCounts = family == Family.Clip
                || (IsOn(evt) && (family == Family.Light || family == Family.Converter));
            long value = valueCounts ? (long)System.Math.Round(System.Math.Abs(evt.value) * 100.0) : 0L;
            // Activated and Changed both say "these run now".
            int type = family == Family.Converter && IsOn(evt)
                ? (int)PartEventType.ConverterActivated : (int)evt.eventType;
            return ((long)type << 40) | value;
        }

        private static string Num(double value) => value.ToString("F2", CultureInfo.InvariantCulture);
    }
}
