using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Shared logging utilities for the Parsek mod.
    /// </summary>
    public static partial class ParsekLog
    {
        // When true, suppresses Debug.Log calls (unit tests, and SuppressScope around walks
        // whose lines a visible walk prints). Every keyed helper below (rate-limited,
        // on-change, TryClaimRateLimitSlot) returns before reading or writing its per-key
        // state while it is set: a hidden call that claimed a slot or stored an on-change
        // key would make the next VISIBLE call for that key print nothing.
        [ThreadStatic]
        internal static bool SuppressLogging;

        internal sealed class RateLimitState
        {
            public double LastEmitSeconds;
            public int SuppressedCount;

            // The shortest interval the key was ever used with. An interpolated message is
            // dropped unbuilt only when it is too early even for this one (RateLimitedMessage).
            public double ShortestIntervalSeconds;

            public void NoteInterval(double minIntervalSeconds)
            {
                if (minIntervalSeconds < ShortestIntervalSeconds)
                    ShortestIntervalSeconds = minIntervalSeconds;
            }
        }

        /// <summary>One on-change identity's last printed state and its repeats since. A per-frame
        /// caller may hold it between frames (<see cref="FindOnChangeState"/>).</summary>
        internal sealed class OnChangeState
        {
            internal string LastKey;
            internal int SuppressedCount;
            // The table no longer holds it: a holder has to ask by identity again.
            internal bool Forgotten;
        }

        // ThreadStatic so each xUnit thread gets its own rate-limit state.
        // Backing field is null on non-initial threads; property lazy-creates.
        [ThreadStatic]
        private static Dictionary<StateKey, RateLimitState> t_rateLimitStateByKey;
        private static Dictionary<StateKey, RateLimitState> rateLimitStateByKey =>
            t_lane?.RateLimits
            ?? t_rateLimitStateByKey
            ?? (t_rateLimitStateByKey = new Dictionary<StateKey, RateLimitState>(StateKeyComparer.Instance));

        // Tracks last-emitted key per stable identity for VerboseOnChange. The
        // dictionary is keyed by a caller-chosen "identity" (e.g., "GhostMap|<recId>")
        // and stores the most recent decision key plus a suppressed counter. A new
        // emission fires only when the decision key flips; otherwise the suppressed
        // counter is bumped and surfaced via "| suppressed=N" on the next change.
        [ThreadStatic]
        private static Dictionary<StateKey, OnChangeState> t_onChangeStateByIdentity;
        private static Dictionary<StateKey, OnChangeState> onChangeStateByIdentity =>
            t_lane?.OnChanges
            ?? t_onChangeStateByIdentity
            ?? (t_onChangeStateByIdentity = new Dictionary<StateKey, OnChangeState>(StateKeyComparer.Instance));

        /// <summary>
        /// A second user of the code that logs per ghost and per frame. Its keys are built from
        /// slot numbers and recording ids, which repeat from one ghost engine to the next, so
        /// with one memory of what was printed the lines of one would hide the other's. While a
        /// lane is entered, the keyed helpers read and write its memory, and every line ends in
        /// its name.
        /// </summary>
        internal sealed class Lane
        {
            internal readonly string Suffix;
            internal readonly Dictionary<StateKey, RateLimitState> RateLimits =
                new Dictionary<StateKey, RateLimitState>(StateKeyComparer.Instance);
            internal readonly Dictionary<StateKey, OnChangeState> OnChanges =
                new Dictionary<StateKey, OnChangeState>(StateKeyComparer.Instance);

            internal Lane(string name)
            {
                Suffix = " | lane=" + name;
            }
        }

        [ThreadStatic]
        private static Lane t_lane;

        /// <summary>Enters <paramref name="lane"/> and returns the one it was in (null: none), which
        /// the caller hands to <see cref="ExitLane"/> in a finally block.</summary>
        internal static Lane EnterLane(Lane lane)
        {
            Lane before = t_lane;
            t_lane = lane;
            return before;
        }

        internal static void ExitLane(Lane before)
        {
            t_lane = before;
        }

        /// <summary>Keys the calling thread's rate limiter holds (read-only; the automation
        /// MemoryProbe verb logs it, because a key composed from a changing value is never
        /// dropped).</summary>
        internal static int RateLimitKeyCount => t_rateLimitStateByKey?.Count ?? 0;

        /// <summary>Identities the calling thread's on-change logger holds (read-only).</summary>
        internal static int OnChangeKeyCount => t_onChangeStateByIdentity?.Count ?? 0;

        // internal so satellite log helpers that share the one rate-limit
        // dictionary (see TryClaimRateLimitSlot) can use the same default.
        internal const double DefaultRateLimitSeconds = 5.0;
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1);
        [ThreadStatic]
        internal static Func<double> ClockOverrideForTesting;
        [ThreadStatic]
        private static Action<string> t_testSinkForTesting;

        // Test-only override: receives the rendered line and suppresses Debug.Log.
        // Installing a sink means "capture this class's log", so it also clears
        // SuppressLogging: hundreds of Sequential test classes end Dispose() by
        // re-suppressing the global flag, and without this the NEXT class's capture
        // came back empty whenever xUnit happened to order it right after one of them.
        // The class's own later SuppressLogging = true (or a SuppressScope) still wins.
        // Restoring a saved non-null sink clears the flag too, so a save/restore pair
        // must restore the sink BEFORE the flag.
        internal static Action<string> TestSinkForTesting
        {
            get => t_testSinkForTesting;
            set
            {
                t_testSinkForTesting = value;
                if (value != null)
                    SuppressLogging = false;
            }
        }
        [ThreadStatic]
        // Test-only observer: receives the rendered line but still lets Debug.Log run.
        internal static Action<string> TestObserverForTesting;
        [ThreadStatic]
        internal static bool? VerboseOverrideForTesting;

        // Test seam: when set, ScreenMessage routes through this callback
        // instead of Unity's ScreenMessages.PostScreenMessage so unit tests
        // can assert on user-facing toasts without a live Unity canvas.
        [ThreadStatic]
        internal static Action<string, float> ScreenMessageSinkForTesting;

        // Production wiring for the verbose gate, installed by the settings type
        // rather than read from it: this class must reference nothing else in the
        // assembly so the most-referenced type in the tree stays a dependency leaf.
        // Null until the settings type is first touched, and a null provider means
        // verbose ON - the same answer the old "no settings object yet" branch gave.
        // NOT a test override: ResetTestOverrides must not clear it, or every test
        // running after the first reset would lose the installed production gate.
        internal static Func<bool> VerboseProvider;

        public static bool IsVerboseEnabled =>
            quietVerboseDepth <= 0
            && (VerboseOverrideForTesting ?? (VerboseProvider?.Invoke() ?? true));

        // Open VerboseQuietScopes on this thread: Verbose lines are dropped, Info, Warn and
        // Error lines still write.
        [ThreadStatic]
        private static int quietVerboseDepth;

        /// <summary>
        /// Drops every Verbose line (the keyed helpers included, which then touch no per-key
        /// state, as with verbose off) until disposed; Info, Warn and Error still write. For
        /// a walk whose per-row lines no reader needs (a ledger walk inside a Mission Rewatch
        /// visit, whose career the return throws away): the caller logs its own summary.
        /// </summary>
        internal static IDisposable VerboseQuietScope()
        {
            return new QuietVerboseScopeHandle();
        }

        /// <summary>The scope's allocation-free form for a per-frame caller: every
        /// <see cref="EnterVerboseQuiet"/> is paired with one <see cref="ExitVerboseQuiet"/>
        /// in a finally block.</summary>
        internal static void EnterVerboseQuiet()
        {
            quietVerboseDepth++;
        }

        internal static void ExitVerboseQuiet()
        {
            if (quietVerboseDepth > 0)
                quietVerboseDepth--;
        }

        private sealed class QuietVerboseScopeHandle : IDisposable
        {
            private bool disposed;

            internal QuietVerboseScopeHandle()
            {
                EnterVerboseQuiet();
            }

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;
                ExitVerboseQuiet();
            }
        }

        /// <summary>
        /// True when a <see cref="Verbose"/> line would be written now: verbose is on and no
        /// suppress scope is open. A per-row site of a ledger walk checks it before building a
        /// line that a hidden walk (the projection, a probe) or verbose off would drop.
        /// </summary>
        public static bool WritesVerbose => !SuppressLogging && IsVerboseEnabled;

        // Test-reset callbacks published by satellite log helpers (RecorderStateLog)
        // whose own sequence/transition state must clear with this class's overrides.
        // Registered from the helper's static constructor, so a helper no test ever
        // touched contributes nothing here. Keeping the callback indirect is what lets
        // this class stay free of references to the types those helpers format.
        private static Action satelliteTestResets;

        internal static void RegisterTestResetHook(Action reset)
        {
            if (reset == null)
                return;

            satelliteTestResets += reset;
        }

        /// <summary>Forgets every rate-limit and on-change key, so the next line of each prints
        /// again: a shared harness boot gives each lane the log a fresh process would.</summary>
        internal static void ResetRateLimits()
        {
            rateLimitStateByKey.Clear();
            foreach (OnChangeState state in onChangeStateByIdentity.Values)
                state.Forgotten = true;
            onChangeStateByIdentity.Clear();
        }

        internal static void ResetRateLimitsForTesting() => ResetRateLimits();

        internal static void ResetTestOverrides()
        {
            SuppressLogging = false;
            quietVerboseDepth = 0;
            t_lane = null;
            t_captureLines = null;
            ClockOverrideForTesting = null;
            TestSinkForTesting = null;
            TestObserverForTesting = null;
            VerboseOverrideForTesting = null;
            ScreenMessageSinkForTesting = null;
            ResetRateLimitsForTesting();
            satelliteTestResets?.Invoke();
        }

        internal static IDisposable SuppressScope()
        {
            return new SuppressLoggingScope(SuppressLogging);
        }

        private sealed class SuppressLoggingScope : IDisposable
        {
            private readonly bool previous;
            private bool disposed;

            internal SuppressLoggingScope(bool previous)
            {
                this.previous = previous;
                SuppressLogging = true;
            }

            public void Dispose()
            {
                if (disposed)
                    return;

                SuppressLogging = previous;
                disposed = true;
            }
        }

        /// <summary>One log line held back by <see cref="CaptureScope"/>, written later by
        /// <see cref="Replay"/> exactly as it would have been written then.</summary>
        internal readonly struct CapturedLine
        {
            internal CapturedLine(string level, string subsystem, string message)
            {
                Level = level;
                Subsystem = subsystem;
                Message = message;
            }

            internal string Level { get; }
            internal string Subsystem { get; }
            internal string Message { get; }
        }

        // The list a CaptureScope appends this thread's lines to, or null.
        [ThreadStatic]
        private static List<CapturedLine> t_captureLines;

        /// <summary>
        /// Holds back every line this thread writes until the scope is disposed, appending each
        /// to <paramref name="into"/> instead of writing it, even inside a suppress scope (which
        /// it lifts for its own duration). For a one-shot computation whose result is memoized:
        /// when its first run happens inside a hidden walk the caller keeps the lines and
        /// <see cref="Replay"/>s them at its first visible read, so they still print once. A
        /// suppress scope opened INSIDE the capture still hides its own lines.
        /// </summary>
        internal static IDisposable CaptureScope(List<CapturedLine> into)
        {
            return new CaptureLinesScope(into);
        }

        /// <summary>Writes lines a <see cref="CaptureScope"/> held back (a no-op while
        /// logging is suppressed: the caller replays at a visible moment).</summary>
        internal static void Replay(IReadOnlyList<CapturedLine> lines)
        {
            if (lines == null)
                return;
            for (int i = 0; i < lines.Count; i++)
                Write(lines[i].Level, lines[i].Subsystem, lines[i].Message);
        }

        private sealed class CaptureLinesScope : IDisposable
        {
            private readonly bool previousSuppress;
            private readonly List<CapturedLine> previousCapture;
            private bool disposed;

            internal CaptureLinesScope(List<CapturedLine> into)
            {
                previousSuppress = SuppressLogging;
                previousCapture = t_captureLines;
                SuppressLogging = false;
                t_captureLines = into;
            }

            public void Dispose()
            {
                if (disposed)
                    return;

                t_captureLines = previousCapture;
                SuppressLogging = previousSuppress;
                disposed = true;
            }
        }

        public static void Info(string subsystem, string message)
        {
            Write("INFO", subsystem, message);
        }

        public static void Verbose(string subsystem, string message)
        {
            if (!IsVerboseEnabled) return;
            Write("VERBOSE", subsystem, message);
        }

        public static void Warn(string subsystem, string message)
        {
            Write("WARN", subsystem, message);
        }

        public static void Error(string subsystem, string message)
        {
            Write("ERROR", subsystem, message);
        }

        public static void VerboseRateLimited(
            string subsystem,
            string key,
            string message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (string.IsNullOrEmpty(key))
            {
                Verbose(subsystem, message);
                return;
            }

            VerboseRateLimitedBuilt(
                subsystem, new StateKey(subsystem, key), message, GetLogClockSeconds(), minIntervalSeconds);
        }

        private static void VerboseRateLimitedBuilt(
            string subsystem,
            StateKey key,
            string message,
            double now,
            double minIntervalSeconds)
        {
            if (TryClaimSlot(key, now, minIntervalSeconds, out bool firstEmit, out int suppressed))
                Verbose(subsystem, firstEmit ? message : WithSuppressedSuffix(message, suppressed));
        }

        // The one throttle decision of the rate-limited helpers: true when the line prints now
        // (the slot is taken and the count handed out), false when it was counted instead.
        // Stores the whole-text form of the key, so a key read from a borrowed buffer stays
        // valid in the table.
        private static bool TryClaimSlot(
            StateKey key,
            double now,
            double minIntervalSeconds,
            out bool firstEmit,
            out int suppressedCount)
        {
            suppressedCount = 0;
            firstEmit = !rateLimitStateByKey.TryGetValue(key, out RateLimitState state);
            if (firstEmit)
            {
                rateLimitStateByKey[key.IsWhole ? key : new StateKey(key.ToString())] = new RateLimitState
                {
                    LastEmitSeconds = now,
                    ShortestIntervalSeconds = minIntervalSeconds
                };
                return true;
            }

            state.NoteInterval(minIntervalSeconds);
            if ((now - state.LastEmitSeconds) >= minIntervalSeconds)
            {
                suppressedCount = state.SuppressedCount;
                state.LastEmitSeconds = now;
                state.SuppressedCount = 0;
                return true;
            }

            state.SuppressedCount++;
            return false;
        }

        private static string WithSuppressedSuffix(string message, int suppressedCount)
        {
            string suffix = suppressedCount > 0
                ? $" | suppressed={suppressedCount}"
                : string.Empty;
            return $"{message}{suffix}";
        }

        public static void VerboseRateLimited(
            string subsystem,
            string key,
            Func<string> messageFactory,
            double minIntervalSeconds = DefaultRateLimitSeconds)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (messageFactory == null)
                return;

            if (string.IsNullOrEmpty(key))
            {
                Verbose(subsystem, messageFactory());
                return;
            }

            VerboseRateLimitedCore(subsystem, ComposeKey(subsystem, key), messageFactory, InvokeFactory, minIntervalSeconds);
        }

        /// <summary>
        /// The rate-limit / on-change key the keyed helpers build from a subsystem and a
        /// caller key (<c>subsystem|key</c>). A per-frame caller that logs under the same key
        /// every frame builds it once with this and passes it to
        /// <see cref="VerboseRateLimitedComposed"/> / <see cref="VerboseOnChangeComposed"/>,
        /// which share the one state dictionary with the string-keyed overloads, so the two
        /// forms of one key are the same entry.
        /// </summary>
        internal static string ComposeKey(string subsystem, string key) => $"{subsystem}|{key}";

        /// <summary>
        /// An exception for a Warn / Error line: its type name, its message
        /// (<c>(no message)</c> when empty, as a Unity <c>MissingReferenceException</c> can be)
        /// and the first frame of its stack trace, so a catch site never logs a bare, possibly
        /// empty, message. Pure.
        /// </summary>
        internal static string DescribeException(Exception ex)
        {
            if (ex == null)
                return "(null exception)";
            string message = string.IsNullOrEmpty(ex.Message) ? "(no message)" : ex.Message;
            return ex.GetType().Name + ": " + message + " at " + FirstStackFrame(ex.StackTrace);
        }

        /// <summary>The first frame of a stack trace, trimmed, or "(no stack)". Pure.</summary>
        internal static string FirstStackFrame(string stackTrace)
        {
            if (string.IsNullOrEmpty(stackTrace))
                return "(no stack)";
            string[] lines = stackTrace.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length > 0)
                    return line;
            }
            return "(no stack)";
        }

        /// <summary>
        /// <see cref="VerboseRateLimited(string,string,Func{string},double)"/> with the key
        /// already composed by <see cref="ComposeKey"/>: the same throttling and output,
        /// without building the key string on every call.
        /// </summary>
        internal static void VerboseRateLimitedComposed(
            string subsystem,
            string compositeKey,
            Func<string> messageFactory,
            double minIntervalSeconds = DefaultRateLimitSeconds)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (messageFactory == null)
                return;

            if (string.IsNullOrEmpty(compositeKey))
            {
                Verbose(subsystem, messageFactory());
                return;
            }

            VerboseRateLimitedCore(subsystem, compositeKey, messageFactory, InvokeFactory, minIntervalSeconds);
        }

        /// <summary>
        /// <see cref="VerboseRateLimitedComposed(string,string,Func{string},double)"/> with the
        /// message built from <paramref name="state"/> by <paramref name="messageFactory"/>: a
        /// per-frame caller passes its values in a struct and a lambda that captures nothing
        /// (the compiler caches it), so a call that does not emit allocates nothing at all.
        /// </summary>
        internal static void VerboseRateLimitedComposed<TState>(
            string subsystem,
            string compositeKey,
            TState state,
            Func<TState, string> messageFactory,
            double minIntervalSeconds = DefaultRateLimitSeconds)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (messageFactory == null)
                return;

            if (string.IsNullOrEmpty(compositeKey))
            {
                Verbose(subsystem, messageFactory(state));
                return;
            }

            VerboseRateLimitedCore(subsystem, compositeKey, state, messageFactory, minIntervalSeconds);
        }

        // Adapts a Func<string> to the state-passing core without a closure.
        private static readonly Func<Func<string>, string> InvokeFactory = factory => factory();

        private static void VerboseRateLimitedCore<TState>(
            string subsystem,
            string compositeKey,
            TState messageState,
            Func<TState, string> messageFactory,
            double minIntervalSeconds)
        {
            double now = GetLogClockSeconds();
            var key = new StateKey(compositeKey);
            if (!rateLimitStateByKey.TryGetValue(key, out RateLimitState state))
            {
                TryClaimSlot(key, now, minIntervalSeconds, out _, out _);
                Verbose(subsystem, messageFactory(messageState));
                return;
            }

            if ((now - state.LastEmitSeconds) >= minIntervalSeconds)
            {
                // Built before the slot is taken: a factory that throws leaves it free.
                string message = messageFactory(messageState);
                TryClaimSlot(key, now, minIntervalSeconds, out _, out int suppressed);
                Verbose(subsystem, WithSuppressedSuffix(message, suppressed));
            }
            else
            {
                state.NoteInterval(minIntervalSeconds);
                state.SuppressedCount++;
            }
        }

        /// <summary>
        /// State-change-driven verbose log. Emits <paramref name="message"/> only when
        /// <paramref name="stateKey"/> differs from the last emitted state for the
        /// given <paramref name="identity"/>. Stable per-frame repeats with the same
        /// <paramref name="stateKey"/> are coalesced into a suppressed counter that
        /// is surfaced as <c>| suppressed=N</c> on the next change emission.
        /// </summary>
        /// <remarks>
        /// Use when the line should fire on every decision flip (None to Segment, etc.)
        /// but stay completely silent across stable per-frame repeats — the time-based
        /// re-emission of <see cref="VerboseRateLimited"/> would still spam the log
        /// for long-stable states (e.g., a recording stuck in pending for the entire
        /// session). The <paramref name="identity"/> is the stable scope to track
        /// (typically "<![CDATA[<subsystem>|<recId>]]>") and <paramref name="stateKey"/>
        /// encodes the decision tuple whose changes you care about.
        /// </remarks>
        public static void VerboseOnChange(
            string subsystem,
            string identity,
            string stateKey,
            string message)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (string.IsNullOrEmpty(identity))
            {
                Verbose(subsystem, message);
                return;
            }

            VerboseOnChangeBuilt(subsystem, new StateKey(subsystem, identity), stateKey, message);
        }

        private static void VerboseOnChangeBuilt(
            string subsystem,
            StateKey identity,
            string stateKey,
            string message)
        {
            string normalizedKey = stateKey ?? string.Empty;
            if (!onChangeStateByIdentity.TryGetValue(identity, out OnChangeState state))
            {
                StoreFirstChange(identity, normalizedKey);
                Verbose(subsystem, message);
            }
            else if (state.LastKey != normalizedKey)
            {
                int suppressed = state.SuppressedCount;
                state.LastKey = normalizedKey;
                state.SuppressedCount = 0;
                Verbose(subsystem, WithSuppressedSuffix(message, suppressed));
            }
            else
            {
                state.SuppressedCount++;
            }
        }

        // Stores the whole-text form of the identity (see TryClaimSlot).
        private static void StoreFirstChange(StateKey identity, string stateKey)
        {
            onChangeStateByIdentity[identity.IsWhole ? identity : new StateKey(identity.ToString())] =
                new OnChangeState { LastKey = stateKey };
        }

        /// <summary>
        /// Lazy <see cref="VerboseOnChange(string,string,string,string)"/>: the message is built only when
        /// the state actually changes (or first-seen), so a per-frame caller pays only the cheap
        /// <paramref name="stateKey"/> on stable frames - no per-frame string/collection allocation for a
        /// line that almost never emits. Use when the message is expensive to format but the change key is
        /// cheap.
        /// </summary>
        public static void VerboseOnChange(
            string subsystem,
            string identity,
            string stateKey,
            Func<string> messageFactory)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (messageFactory == null)
                return;

            if (string.IsNullOrEmpty(identity))
            {
                Verbose(subsystem, messageFactory());
                return;
            }

            VerboseOnChangeCore(subsystem, new StateKey(ComposeKey(subsystem, identity)), stateKey, messageFactory, InvokeFactory);
        }

        /// <summary>
        /// Lazy <see cref="VerboseOnChange(string,string,string,string)"/> for a caller that asks
        /// per frame about many identities it holds as plain ids: the identity needs no composing
        /// and the message is built from <paramref name="messageState"/> by a lambda that captures
        /// nothing, so a stable frame allocates nothing at all.
        /// </summary>
        internal static void VerboseOnChange<TState>(
            string subsystem,
            string identity,
            string stateKey,
            TState messageState,
            Func<TState, string> messageFactory)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (messageFactory == null)
                return;

            if (string.IsNullOrEmpty(identity))
            {
                Verbose(subsystem, messageFactory(messageState));
                return;
            }

            VerboseOnChangeCore(subsystem, new StateKey(subsystem, identity), stateKey, messageState, messageFactory);
        }

        /// <summary>
        /// Lazy <see cref="VerboseOnChange(string,string,string,Func{string})"/> with the
        /// identity already composed by <see cref="ComposeKey"/> and the
        /// message built from <paramref name="messageState"/> by a lambda that captures nothing,
        /// so a stable frame allocates nothing at all.
        /// </summary>
        internal static void VerboseOnChangeComposed<TState>(
            string subsystem,
            string compositeIdentity,
            string stateKey,
            TState messageState,
            Func<TState, string> messageFactory)
        {
            if (SuppressLogging)
                return;

            if (!IsVerboseEnabled)
                return;

            if (messageFactory == null)
                return;

            if (string.IsNullOrEmpty(compositeIdentity))
            {
                Verbose(subsystem, messageFactory(messageState));
                return;
            }

            VerboseOnChangeCore(subsystem, new StateKey(compositeIdentity), stateKey, messageState, messageFactory);
        }

        /// <summary>
        /// Whether Verbose lines are being written and
        /// <see cref="VerboseOnChange(string,string,string,string)"/> was never called for this
        /// identity, so the next call prints.
        /// </summary>
        internal static bool IsFirstState(string subsystem, string identity)
            => IsKeyedVerboseOn && !string.IsNullOrEmpty(identity)
                && !onChangeStateByIdentity.ContainsKey(new StateKey(subsystem, identity));

        /// <summary>
        /// Stores the state of an <see cref="IsFirstState"/> identity and prints nothing: for a
        /// pass that meets hundreds of identities at once and says so in one line. A later
        /// change still prints.
        /// </summary>
        internal static void NoteState(string subsystem, string identity, string stateKey)
            => StoreFirstChange(new StateKey(subsystem, identity), stateKey ?? string.Empty);

        /// <summary>
        /// The state of an identity composed by <see cref="ComposeKey"/>, or null when nothing was
        /// printed under it. For a caller that repeats the same state for many identities every
        /// frame: it holds this and counts the repeat with <see cref="CountOnChangeRepeat"/>, which
        /// hashes no text.
        /// </summary>
        internal static OnChangeState FindOnChangeState(string compositeIdentity)
        {
            return !string.IsNullOrEmpty(compositeIdentity)
                && onChangeStateByIdentity.TryGetValue(new StateKey(compositeIdentity), out OnChangeState state)
                ? state : null;
        }

        /// <summary>
        /// What <see cref="VerboseOnChangeComposed"/> does for a state it printed last: counts one
        /// more repeat and prints nothing. False, with nothing done, when <paramref name="held"/> is
        /// not that state any more; the caller then makes the full call. The caller has checked
        /// that Verbose lines are being written.
        /// </summary>
        internal static bool CountOnChangeRepeat(OnChangeState held, string stateKey)
        {
            if (held == null || held.Forgotten || held.LastKey != stateKey)
                return false;
            held.SuppressedCount++;
            return true;
        }

        private static void VerboseOnChangeCore<TState>(
            string subsystem,
            StateKey identity,
            string stateKey,
            TState messageState,
            Func<TState, string> messageFactory)
        {
            string normalizedKey = stateKey ?? string.Empty;
            if (!onChangeStateByIdentity.TryGetValue(identity, out OnChangeState state))
            {
                StoreFirstChange(identity, normalizedKey);
                Verbose(subsystem, messageFactory(messageState));
            }
            else if (state.LastKey != normalizedKey)
            {
                // Built before the state moves: a factory that throws leaves it as it was.
                string message = messageFactory(messageState);
                VerboseOnChangeBuilt(subsystem, identity, normalizedKey, message);
            }
            else
            {
                state.SuppressedCount++;
            }
        }

        /// <summary>
        /// Drops every rate-limit key and on-change identity that names one of
        /// <paramref name="numbers"/> as a whole decimal token (a run of digits with no digit
        /// on either side), across all subsystems. For an identity that dies with an object
        /// (a ghost map vessel's fresh pid): its keys would otherwise stay for the rest of the
        /// process. Returns the number of entries removed. A key that shares the digits only
        /// by accident loses its throttle state and prints once more, nothing worse.
        /// </summary>
        internal static int ForgetKeysNamingNumbers(ICollection<uint> numbers)
        {
            if (numbers == null || numbers.Count == 0)
                return 0;

            var tokens = new HashSet<string>(StringComparer.Ordinal);
            foreach (uint n in numbers)
                tokens.Add(n.ToString(System.Globalization.CultureInfo.InvariantCulture));

            int removed = 0;
            if (t_rateLimitStateByKey != null)
                removed += RemoveKeysNamingTokens(t_rateLimitStateByKey, tokens);
            if (t_onChangeStateByIdentity != null)
                removed += RemoveKeysNamingTokens(t_onChangeStateByIdentity, tokens);
            return removed;
        }

        private static int RemoveKeysNamingTokens<TValue>(
            Dictionary<StateKey, TValue> table, HashSet<string> tokens)
        {
            List<StateKey> keysToRemove = null;
            foreach (StateKey key in table.Keys)
            {
                if (!KeyNamesAnyToken(key.ToString(), tokens))
                    continue;
                if (keysToRemove == null)
                    keysToRemove = new List<StateKey>();
                keysToRemove.Add(key);
            }

            if (keysToRemove == null)
                return 0;
            for (int i = 0; i < keysToRemove.Count; i++)
            {
                if (table[keysToRemove[i]] is OnChangeState state)
                    state.Forgotten = true;
                table.Remove(keysToRemove[i]);
            }
            return keysToRemove.Count;
        }

        /// <summary>True when a maximal digit run of <paramref name="key"/> is one of the tokens. Pure.</summary>
        internal static bool KeyNamesAnyToken(string key, HashSet<string> tokens)
        {
            if (string.IsNullOrEmpty(key))
                return false;
            int i = 0;
            while (i < key.Length)
            {
                if (key[i] < '0' || key[i] > '9')
                {
                    i++;
                    continue;
                }
                int start = i;
                while (i < key.Length && key[i] >= '0' && key[i] <= '9')
                    i++;
                if (tokens.Contains(key.Substring(start, i - start)))
                    return true;
            }
            return false;
        }

        internal static int ClearVerboseOnChangeIdentitiesWithPrefix(
            string subsystem,
            string identityPrefix)
        {
            if (string.IsNullOrEmpty(subsystem) || string.IsNullOrEmpty(identityPrefix))
                return 0;

            string compositePrefix = $"{subsystem}|{identityPrefix}";
            List<StateKey> keysToRemove = null;
            foreach (StateKey key in onChangeStateByIdentity.Keys)
            {
                if (key.ToString().StartsWith(compositePrefix, StringComparison.Ordinal))
                {
                    if (keysToRemove == null)
                        keysToRemove = new List<StateKey>();
                    keysToRemove.Add(key);
                }
            }

            if (keysToRemove == null)
                return 0;

            for (int i = 0; i < keysToRemove.Count; i++)
            {
                onChangeStateByIdentity[keysToRemove[i]].Forgotten = true;
                onChangeStateByIdentity.Remove(keysToRemove[i]);
            }

            return keysToRemove.Count;
        }

        /// <summary>
        /// Rate-limited warning. Same throttling as VerboseRateLimited but emits at WARN level
        /// unconditionally (not gated on IsVerboseEnabled). Used for budget threshold warnings
        /// that should be visible even when verbose logging is disabled.
        /// </summary>
        public static void WarnRateLimited(
            string subsystem,
            string key,
            string message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
        {
            if (SuppressLogging)
                return;

            if (string.IsNullOrEmpty(key))
            {
                Warn(subsystem, message);
                return;
            }

            var slot = new StateKey($"W|{subsystem}|{key}");
            if (TryClaimSlot(slot, GetLogClockSeconds(), minIntervalSeconds, out bool firstEmit, out int suppressed))
                Warn(subsystem, firstEmit ? message : WithSuppressedSuffix(message, suppressed));
        }

        /// <summary>
        /// Rate-limited info. Same throttling as <see cref="WarnRateLimited"/> but
        /// emits at INFO level, and like it is NOT gated on IsVerboseEnabled. For a
        /// STANDING condition a player needs to see in the log but whose producer
        /// runs on a poll - the route-analysis refusal reasons are the case it was
        /// added for: the Logistics window re-analyses at about 1 Hz while it is
        /// open, so an unthrottled Info would bury the log, and a Warn would put an
        /// ordinary designed refusal on the WRN surface the log validator reads.
        /// </summary>
        public static void InfoRateLimited(
            string subsystem,
            string key,
            string message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
        {
            if (SuppressLogging)
                return;

            if (string.IsNullOrEmpty(key))
            {
                Info(subsystem, message);
                return;
            }

            var slot = new StateKey($"I|{subsystem}|{key}");
            if (TryClaimSlot(slot, GetLogClockSeconds(), minIntervalSeconds, out bool firstEmit, out int suppressed))
                Info(subsystem, firstEmit ? message : WithSuppressedSuffix(message, suppressed));
        }

        /// <summary>
        /// Shared rate-limit gate for satellite log helpers (RecorderStateLog) that
        /// must throttle against the SAME per-session dictionary as the loggers here -
        /// a second dictionary would let two helpers using one key both emit.
        /// Returns true when the caller may emit now, with
        /// <paramref name="suppressedCount"/> carrying the emissions swallowed since
        /// the last one (0 on the first claim for a key) so the caller can render the
        /// usual "| suppressed=N" suffix. Returns false when still inside the interval,
        /// having bumped that count. While <see cref="SuppressLogging"/> is set it returns
        /// false and touches nothing, so the hidden call neither claims the slot nor counts.
        /// </summary>
        /// <param name="compositeKey">
        /// Already-composed key including the caller's own prefix, so satellite keys
        /// cannot collide with the "W|" / "I|" spaces used above.
        /// </param>
        internal static bool TryClaimRateLimitSlot(
            string compositeKey,
            double minIntervalSeconds,
            out int suppressedCount)
        {
            suppressedCount = 0;
            if (SuppressLogging)
                return false;

            return TryClaimSlot(
                new StateKey(compositeKey), GetLogClockSeconds(), minIntervalSeconds, out _, out suppressedCount);
        }

        /// <summary>The clock the rate limiters read, for a caller keeping its own log floor.</summary>
        internal static double LogClockSeconds() => GetLogClockSeconds();

        private static double GetLogClockSeconds()
        {
            if (ClockOverrideForTesting != null)
                return ClockOverrideForTesting();

            return DateTime.UtcNow.Subtract(UnixEpochUtc).TotalSeconds;
        }

        // internal (not private) so satellite log helpers render through the one
        // "[Parsek][LEVEL][Subsystem]" formatter and honour the same sink / suppress
        // seams instead of writing their own Debug.Log line.
        internal static void Write(string level, string subsystem, string message)
        {
            if (SuppressLogging)
                return;

            string safeSubsystem = string.IsNullOrEmpty(subsystem) ? "General" : subsystem;
            string safeMessage = (string.IsNullOrEmpty(message) ? "(empty)" : message) + t_lane?.Suffix;
            List<CapturedLine> capture = t_captureLines;
            if (capture != null)
            {
                capture.Add(new CapturedLine(level, safeSubsystem, safeMessage));
                return;
            }
            string line = $"[Parsek][{level}][{safeSubsystem}] {safeMessage}";
            TestObserverForTesting?.Invoke(line);
            var sink = TestSinkForTesting;
            if (sink != null)
            {
                sink(line);
                return;
            }

            try
            {
                long writeStart = System.Diagnostics.Stopwatch.GetTimestamp();
                int gcBeforeWrite = GC.CollectionCount(0);
                Debug.Log(line);
                NoteUnityLogWrite(writeStart, gcBeforeWrite, level, safeSubsystem);
            }
            catch (System.Security.SecurityException)
            {
                // Unit-test runtime can throw when Unity internals are unavailable.
            }
            catch (MethodAccessException)
            {
                // Same fallback for some non-Unity execution environments.
            }
            catch (MissingMethodException)
            {
                // Mono (Linux test runs) surfaces Unity's unresolvable Internal_Log
                // native call as MissingMethodException instead of the above two.
            }
        }

        /// <summary>A single Unity log write longer than this is reported (todos
        /// PLAYBACK-FLAGS-STALL-UNTIMED, REWATCH-SPAWN-CHECK-ONE-SECOND-STALL).</summary>
        internal const double LogWriteStallThresholdSeconds = 0.1;

        // KSP.log stamps a line when its handler receives it, inside Debug.Log; a write that then
        // blocks (the file write, a log handler, a garbage collection one of them triggers) puts
        // the whole stall after that stamp and before the next line, where it reads like a stall
        // in the code that logged. One extra line, written right after, names it.
        private static void NoteUnityLogWrite(long writeStart, int gcBeforeWrite, string level, string subsystem)
        {
            double seconds = (System.Diagnostics.Stopwatch.GetTimestamp() - writeStart)
                / (double)System.Diagnostics.Stopwatch.Frequency;
            if (!IsLogWriteStall(seconds))
                return;
            Debug.Log(FormatLogWriteStall(seconds, GC.CollectionCount(0) - gcBeforeWrite, level, subsystem));
        }

        /// <summary>Whether one Unity log write took long enough to report. Pure.</summary>
        internal static bool IsLogWriteStall(double seconds) =>
            !double.IsNaN(seconds) && seconds > LogWriteStallThresholdSeconds;

        /// <summary>
        /// The whole Warn line for a stalled log write (written straight to Unity, not through
        /// <see cref="Write"/>, so it never times itself). Pure; invariant culture.
        /// </summary>
        internal static string FormatLogWriteStall(double seconds, int gcDelta, string level, string subsystem)
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[Parsek][WARN][Diagnostics] Log write stalled: {0:F2}s writing the line above ([{1}][{2}]) " +
                "gc=+{3} - the game was blocked inside that write (gc=+0: the log file or a log handler; " +
                "gc=+1 or more: a garbage collection ran in it), not in the code that logged it",
                seconds, level ?? "?", subsystem ?? "?", gcDelta);
        }

        public static void ScreenMessage(string message, float duration)
        {
            TryScreenMessage(message, duration);
        }

        /// <summary>
        /// <see cref="ScreenMessage"/> that takes the place of <paramref name="previous"/> (a
        /// message this method returned earlier, removed first) and returns the new one, so a
        /// changing text (a countdown) is one message on screen. Null when stock dropped it or
        /// a test sink took it.
        /// </summary>
        internal static ScreenMessage ReplaceScreenMessage(ScreenMessage previous, string message, float duration)
        {
            var sink = ScreenMessageSinkForTesting;
            if (sink != null)
            {
                sink(message ?? string.Empty, duration);
                return null;
            }
            try
            {
                if (previous != null)
                    ScreenMessages.RemoveMessage(previous);
                return ScreenMessages.PostScreenMessage(
                    "[Parsek] " + StockFontText.ForStockUi(message),
                    duration,
                    ScreenMessageStyle.UPPER_CENTER);
            }
            catch (System.Security.SecurityException)
            {
            }
            catch (MethodAccessException)
            {
            }
            catch (MissingMethodException)
            {
            }
            return null;
        }

        /// <summary>
        /// <see cref="ScreenMessage"/> that reports whether stock accepted the message.
        /// Stock drops it (returns null) while a scene load is in progress, from the load
        /// REQUEST until <c>onLevelWasLoaded</c>, and when no ScreenMessages instance exists.
        /// </summary>
        internal static bool TryScreenMessage(string message, float duration)
        {
            var sink = ScreenMessageSinkForTesting;
            if (sink != null)
            {
                sink(message ?? string.Empty, duration);
                return true;
            }
            // Same ECall guards as Write's Debug.Log: callers now include the
            // orchestrator's background route tick, which must never be unwound
            // by an unresolvable Unity ScreenMessages call (headless / mono / a
            // test that reached a toast path without installing the sink).
            try
            {
                return ScreenMessages.PostScreenMessage(
                    "[Parsek] " + StockFontText.ForStockUi(message),
                    duration,
                    ScreenMessageStyle.UPPER_CENTER) != null;
            }
            catch (System.Security.SecurityException)
            {
                // Unit-test runtime can throw when Unity internals are unavailable.
            }
            catch (MethodAccessException)
            {
                // Same fallback for some non-Unity execution environments.
            }
            catch (MissingMethodException)
            {
                // Mono (Linux test runs) surfaces unresolvable Unity native
                // calls as MissingMethodException instead of the above two.
            }
            return false;
        }
    }
}
