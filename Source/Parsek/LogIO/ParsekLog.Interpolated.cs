using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace System.Runtime.CompilerServices
{
    // The C# compiler looks these two attributes up by name to lower an interpolated string
    // into handler calls. net472 does not carry them, so the assembly declares its own.

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    internal sealed class InterpolatedStringHandlerAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    internal sealed class InterpolatedStringHandlerArgumentAttribute : Attribute
    {
        public InterpolatedStringHandlerArgumentAttribute(string argument)
        {
            Arguments = new[] { argument };
        }

        public InterpolatedStringHandlerArgumentAttribute(params string[] arguments)
        {
            Arguments = arguments;
        }

        public string[] Arguments { get; }
    }
}

namespace Parsek
{
    /// <summary>
    /// The overloads of <see cref="ParsekLog"/>'s rate-limited and on-change helpers that take an
    /// interpolated string unbuilt. A call written <c>ParsekLog.VerboseRateLimited(tag, $"k-{id}",
    /// $"text {x}")</c> binds to them by itself; when the line is not printed, nothing in the
    /// message is evaluated and neither the message nor the key becomes a string.
    ///
    /// <para><b>The holes of a dropped message do not run.</b> A hole must only read; work that has
    /// to happen goes before the call.</para>
    ///
    /// <para>A message formats exactly as the same <c>$"..."</c> does as a string
    /// (<c>string.Format</c> under the thread's culture). For an invariant line pass
    /// <c>CultureInfo.InvariantCulture</c> before the message: the text is then that of
    /// <c>string.Format(CultureInfo.InvariantCulture, ...)</c>.</para>
    ///
    /// <para>The compiler picks them only when every operand of the message is an interpolated
    /// string: <c>"a " + $"{x}"</c> is a plain string and is built on every call;
    /// <c>$"a " + $"{x}"</c> is not.</para>
    /// </summary>
    public static partial class ParsekLog
    {
        private static bool IsKeyedVerboseOn => !SuppressLogging && IsVerboseEnabled;

        // ------------------------------------------------------------------
        // Overloads
        // ------------------------------------------------------------------

        internal static void VerboseRateLimited(
            string subsystem,
            string key,
            [InterpolatedStringHandlerArgument("subsystem", "key")] ref RateLimitedMessage message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
            => message.Complete(subsystem, minIntervalSeconds);

        internal static void VerboseRateLimited(
            string subsystem,
            KeyText key,
            [InterpolatedStringHandlerArgument("subsystem", "key")] ref RateLimitedMessage message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
            => message.Complete(subsystem, minIntervalSeconds);

        internal static void VerboseRateLimited(
            string subsystem,
            string key,
            CultureInfo culture,
            [InterpolatedStringHandlerArgument("subsystem", "key", "culture")] ref RateLimitedMessage message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
            => message.Complete(subsystem, minIntervalSeconds);

        internal static void VerboseRateLimited(
            string subsystem,
            KeyText key,
            CultureInfo culture,
            [InterpolatedStringHandlerArgument("subsystem", "key", "culture")] ref RateLimitedMessage message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
            => message.Complete(subsystem, minIntervalSeconds);

        /// <summary>An interpolated key with a message that is already a string.</summary>
        internal static void VerboseRateLimited(
            string subsystem,
            KeyText key,
            string message,
            double minIntervalSeconds = DefaultRateLimitSeconds)
        {
            if (!key.IsOff && IsKeyedVerboseOn)
            {
                if (key.IsEmpty)
                    Verbose(subsystem, message);
                else
                    VerboseRateLimitedBuilt(
                        subsystem, key.Probe(subsystem), message, GetLogClockSeconds(), minIntervalSeconds);
            }
            key.Release();
        }

        internal static void VerboseOnChange(
            string subsystem,
            string identity,
            string stateKey,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        internal static void VerboseOnChange(
            string subsystem,
            KeyText identity,
            string stateKey,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        internal static void VerboseOnChange(
            string subsystem,
            string identity,
            KeyText stateKey,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        internal static void VerboseOnChange(
            string subsystem,
            KeyText identity,
            KeyText stateKey,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        internal static void VerboseOnChange(
            string subsystem,
            string identity,
            string stateKey,
            CultureInfo culture,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey", "culture")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        internal static void VerboseOnChange(
            string subsystem,
            KeyText identity,
            string stateKey,
            CultureInfo culture,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey", "culture")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        internal static void VerboseOnChange(
            string subsystem,
            string identity,
            KeyText stateKey,
            CultureInfo culture,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey", "culture")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        internal static void VerboseOnChange(
            string subsystem,
            KeyText identity,
            KeyText stateKey,
            CultureInfo culture,
            [InterpolatedStringHandlerArgument("subsystem", "identity", "stateKey", "culture")] ref OnChangeMessage message)
            => message.Complete(subsystem);

        // ------------------------------------------------------------------
        // Handlers (the compiler constructs them; no other code should)
        // ------------------------------------------------------------------

        // What a message's constructor decided before any of its holes ran.
        private enum KeyedOutcome
        {
            Off = 0,     // verbose logging is off or suppressed: no state touched
            Dropped,     // already counted in the key's suppressed total
            Unkeyed,     // an empty key is never throttled
            Keyed,       // built; the call decides with its own arguments
        }

        /// <summary>
        /// The message of a rate-limited line. The interval comes after the message in the call,
        /// so the constructor does not know it: it drops the line only when the line is too early
        /// for the SHORTEST interval the key was ever used with, and otherwise the message is
        /// built and <see cref="Complete"/> decides with the call's own interval. The one line
        /// this can hold back is the first call that uses a key with a shorter interval than
        /// every call before it.
        /// </summary>
        [InterpolatedStringHandler]
        internal struct RateLimitedMessage
        {
            private MessageText text;
            private KeyedOutcome outcome;
            private RateLimitState droppedState;
            private string compositeKey;
            private double now;

            internal RateLimitedMessage(
                int literalLength, int formattedCount, string subsystem, string key, out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, KeyText.Of(key), null, out shouldAppend)
            {
            }

            internal RateLimitedMessage(
                int literalLength, int formattedCount, string subsystem, string key, CultureInfo culture,
                out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, KeyText.Of(key), culture, out shouldAppend)
            {
            }

            internal RateLimitedMessage(
                int literalLength, int formattedCount, string subsystem, KeyText key, out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, key, null, out shouldAppend)
            {
            }

            internal RateLimitedMessage(
                int literalLength, int formattedCount, string subsystem, KeyText key, CultureInfo culture,
                out bool shouldAppend)
            {
                text = default;
                outcome = KeyedOutcome.Off;
                droppedState = null;
                compositeKey = null;
                now = 0.0;

                if (!key.IsOff && IsKeyedVerboseOn)
                {
                    if (key.IsEmpty)
                    {
                        outcome = KeyedOutcome.Unkeyed;
                    }
                    else
                    {
                        now = GetLogClockSeconds();
                        StateKey probe = key.Probe(subsystem);
                        if (rateLimitStateByKey.TryGetValue(probe, out RateLimitState state)
                            && (now - state.LastEmitSeconds) < state.ShortestIntervalSeconds)
                        {
                            state.SuppressedCount++;
                            droppedState = state;
                            outcome = KeyedOutcome.Dropped;
                        }
                        else
                        {
                            compositeKey = probe.ToString();
                            outcome = KeyedOutcome.Keyed;
                        }
                    }
                }
                key.Release();

                shouldAppend = outcome == KeyedOutcome.Unkeyed || outcome == KeyedOutcome.Keyed;
                if (shouldAppend)
                    text = new MessageText(literalLength, formattedCount, culture);
            }

            public void AppendLiteral(string value) => text.Append(value);
            public void AppendFormatted(string value) => text.Append(value);
            public void AppendFormatted<T>(T value) => text.AppendValue(value, 0, null);
            public void AppendFormatted<T>(T value, string format) => text.AppendValue(value, 0, format);
            public void AppendFormatted<T>(T value, int alignment) => text.AppendValue(value, alignment, null);
            public void AppendFormatted<T>(T value, int alignment, string format) => text.AppendValue(value, alignment, format);

            internal void Complete(string subsystem, double minIntervalSeconds)
            {
                if (outcome == KeyedOutcome.Off)
                    return;

                if (outcome == KeyedOutcome.Dropped)
                {
                    droppedState.NoteInterval(minIntervalSeconds);
                    return;
                }

                // Checked again because a hole may have changed it.
                string message = text.ToString();
                if (!IsKeyedVerboseOn)
                    return;

                if (outcome == KeyedOutcome.Unkeyed)
                    Verbose(subsystem, message);
                else
                    VerboseRateLimitedBuilt(
                        subsystem, new StateKey(compositeKey), message, now, minIntervalSeconds);
            }
        }

        /// <summary>The message of an on-change line: dropped when the state key is the one the
        /// identity printed last.</summary>
        [InterpolatedStringHandler]
        internal struct OnChangeMessage
        {
            private MessageText text;
            private KeyedOutcome outcome;
            private string compositeIdentity;
            private string newStateKey;

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, string identity, string stateKey,
                out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, KeyText.Of(identity), KeyText.Of(stateKey), null,
                    out shouldAppend)
            {
            }

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, KeyText identity, string stateKey,
                out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, identity, KeyText.Of(stateKey), null,
                    out shouldAppend)
            {
            }

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, string identity, KeyText stateKey,
                out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, KeyText.Of(identity), stateKey, null,
                    out shouldAppend)
            {
            }

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, KeyText identity, KeyText stateKey,
                out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, identity, stateKey, null, out shouldAppend)
            {
            }

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, string identity, string stateKey,
                CultureInfo culture, out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, KeyText.Of(identity), KeyText.Of(stateKey), culture,
                    out shouldAppend)
            {
            }

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, KeyText identity, string stateKey,
                CultureInfo culture, out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, identity, KeyText.Of(stateKey), culture,
                    out shouldAppend)
            {
            }

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, string identity, KeyText stateKey,
                CultureInfo culture, out bool shouldAppend)
                : this(literalLength, formattedCount, subsystem, KeyText.Of(identity), stateKey, culture,
                    out shouldAppend)
            {
            }

            internal OnChangeMessage(
                int literalLength, int formattedCount, string subsystem, KeyText identity, KeyText stateKey,
                CultureInfo culture, out bool shouldAppend)
            {
                text = default;
                outcome = KeyedOutcome.Off;
                compositeIdentity = null;
                newStateKey = null;

                if (!identity.IsOff && !stateKey.IsOff && IsKeyedVerboseOn)
                {
                    if (identity.IsEmpty)
                    {
                        outcome = KeyedOutcome.Unkeyed;
                    }
                    else
                    {
                        StateKey probe = identity.Probe(subsystem);
                        if (onChangeStateByIdentity.TryGetValue(probe, out OnChangeState state)
                            && stateKey.Matches(state.LastKey))
                        {
                            state.SuppressedCount++;
                            outcome = KeyedOutcome.Dropped;
                        }
                        else
                        {
                            compositeIdentity = probe.ToString();
                            newStateKey = stateKey.ToString();
                            outcome = KeyedOutcome.Keyed;
                        }
                    }
                }
                identity.Release();
                stateKey.Release();

                shouldAppend = outcome == KeyedOutcome.Unkeyed || outcome == KeyedOutcome.Keyed;
                if (shouldAppend)
                    text = new MessageText(literalLength, formattedCount, culture);
            }

            public void AppendLiteral(string value) => text.Append(value);
            public void AppendFormatted(string value) => text.Append(value);
            public void AppendFormatted<T>(T value) => text.AppendValue(value, 0, null);
            public void AppendFormatted<T>(T value, string format) => text.AppendValue(value, 0, format);
            public void AppendFormatted<T>(T value, int alignment) => text.AppendValue(value, alignment, null);
            public void AppendFormatted<T>(T value, int alignment, string format) => text.AppendValue(value, alignment, format);

            internal void Complete(string subsystem)
            {
                if (outcome == KeyedOutcome.Off || outcome == KeyedOutcome.Dropped)
                    return;

                // Checked again because a hole may have changed it.
                string message = text.ToString();
                if (!IsKeyedVerboseOn)
                    return;

                if (outcome == KeyedOutcome.Unkeyed)
                    Verbose(subsystem, message);
                else
                    VerboseOnChangeBuilt(subsystem, new StateKey(compositeIdentity), newStateKey, message);
            }
        }

        /// <summary>
        /// A key (or on-change state key) written as an interpolated string, held in a borrowed
        /// buffer so a dropped line never makes a string of it. It reads as the text the same
        /// <c>$"..."</c> gives. The buffer leaves the pool while the key is in use, so a log call
        /// made from inside another call's key or message gets its own.
        /// </summary>
        [InterpolatedStringHandler]
        internal struct KeyText
        {
            private char[] buffer;
            private int length;
            private string ready;

            internal KeyText(int literalLength, int formattedCount, out bool shouldAppend)
            {
                shouldAppend = IsKeyedVerboseOn;
                IsOff = !shouldAppend;
                length = 0;
                ready = null;
                buffer = shouldAppend ? RentKeyBuffer(literalLength + formattedCount * 16) : null;
            }

            /// <summary>A key that already is a string; null reads as empty.</summary>
            internal static KeyText Of(string key) => new KeyText { ready = key ?? string.Empty };

            /// <summary>Verbose logging was off when the key was reached: its holes did not run.</summary>
            internal bool IsOff { get; private set; }

            internal bool IsEmpty => ready != null ? ready.Length == 0 : length == 0;

            public void AppendLiteral(string value) => AppendText(value);
            public void AppendFormatted(string value) => AppendText(value);

            // Hole types that are common in keys and need no string of their own.
            public void AppendFormatted(char value)
            {
                EnsureRoom(1);
                buffer[length++] = value;
            }

            public void AppendFormatted(bool value) => AppendText(value ? bool.TrueString : bool.FalseString);
            public void AppendFormatted(uint value) => AppendDigits(value);
            public void AppendFormatted(ulong value) => AppendDigits(value);

            public void AppendFormatted(int value)
            {
                // The negative sign belongs to the culture.
                if (value >= 0)
                    AppendDigits((ulong)value);
                else
                    AppendText(value.ToString(CultureInfo.CurrentCulture));
            }

            public void AppendFormatted(long value)
            {
                if (value >= 0)
                    AppendDigits((ulong)value);
                else
                    AppendText(value.ToString(CultureInfo.CurrentCulture));
            }

            public void AppendFormatted<T>(T value) => AppendText(TextOf(value, null, null));
            public void AppendFormatted<T>(T value, string format) => AppendText(TextOf(value, format, null));
            public void AppendFormatted<T>(T value, int alignment) => AppendText(Pad(TextOf(value, null, null), alignment));
            public void AppendFormatted<T>(T value, int alignment, string format)
                => AppendText(Pad(TextOf(value, format, null), alignment));

            /// <summary>The table key for this text under a subsystem. Valid until
            /// <see cref="Release"/>.</summary>
            internal StateKey Probe(string subsystem)
                => ready != null ? new StateKey(subsystem, ready) : new StateKey(subsystem, buffer, length);

            internal bool Matches(string other)
            {
                if (ready != null)
                    return string.Equals(ready, other, StringComparison.Ordinal);
                return other != null && other.Length == length && SameChars(other, 0, buffer, length);
            }

            public override string ToString()
                => ready ?? (length == 0 ? string.Empty : new string(buffer, 0, length));

            /// <summary>Gives the buffer back. The key must not be read afterwards.</summary>
            internal void Release()
            {
                char[] borrowed = buffer;
                buffer = null;
                if (borrowed != null)
                    ReturnKeyBuffer(borrowed);
            }

            private void AppendText(string value)
            {
                if (string.IsNullOrEmpty(value))
                    return;
                EnsureRoom(value.Length);
                value.CopyTo(0, buffer, length, value.Length);
                length += value.Length;
            }

            private void AppendDigits(ulong value)
            {
                int digits = 1;
                for (ulong rest = value / 10; rest != 0; rest /= 10)
                    digits++;
                EnsureRoom(digits);
                for (int i = length + digits - 1; i >= length; i--)
                {
                    buffer[i] = (char)('0' + (int)(value % 10));
                    value /= 10;
                }
                length += digits;
            }

            private void EnsureRoom(int extra)
            {
                if (length + extra > buffer.Length)
                    Array.Resize(ref buffer, Math.Max(buffer.Length * 2, length + extra));
            }
        }

        // ------------------------------------------------------------------
        // Key buffers
        // ------------------------------------------------------------------

        private const int KeyBufferChars = 256;
        private const int MaxPooledKeyBufferChars = 1024;
        private const int MaxPooledKeyBuffers = 4;

        // Free buffers of the calling thread. A buffer whose key threw in a hole is never
        // returned; the next call makes a new one.
        [ThreadStatic]
        private static Stack<char[]> t_freeKeyBuffers;

        private static char[] RentKeyBuffer(int minimumChars)
        {
            Stack<char[]> free = t_freeKeyBuffers;
            if (free != null && free.Count > 0 && minimumChars <= KeyBufferChars)
                return free.Pop();
            return new char[Math.Max(minimumChars, KeyBufferChars)];
        }

        private static void ReturnKeyBuffer(char[] buffer)
        {
            if (buffer.Length > MaxPooledKeyBufferChars)
                return;
            Stack<char[]> free = t_freeKeyBuffers
                ?? (t_freeKeyBuffers = new Stack<char[]>(MaxPooledKeyBuffers));
            if (free.Count < MaxPooledKeyBuffers)
                free.Push(buffer);
        }

        // ------------------------------------------------------------------
        // Text
        // ------------------------------------------------------------------

        /// <summary>The text of a message being printed, formatted as <c>string.Format</c> does
        /// under <paramref name="culture"/> (null: the thread's culture).</summary>
        private struct MessageText
        {
            private readonly StringBuilder builder;
            private readonly CultureInfo culture;

            internal MessageText(int literalLength, int formattedCount, CultureInfo culture)
            {
                builder = new StringBuilder(literalLength + formattedCount * 8);
                this.culture = culture;
            }

            internal void Append(string value) => builder.Append(value);

            internal void AppendValue<T>(T value, int alignment, string format)
                => builder.Append(Pad(TextOf(value, format, culture), alignment));

            public override string ToString() => builder.ToString();
        }

        // string.Format's rule for one argument.
        private static string TextOf<T>(T value, string format, CultureInfo culture)
        {
            object boxed = value;
            if (boxed == null)
                return string.Empty;
            string text = boxed is IFormattable formattable
                ? formattable.ToString(format, culture)
                : boxed.ToString();
            return text ?? string.Empty;
        }

        // string.Format's alignment: positive pads on the left, negative on the right.
        private static string Pad(string text, int alignment)
            => alignment >= 0 ? text.PadLeft(alignment) : text.PadRight(-alignment);

        // ------------------------------------------------------------------
        // Table keys
        // ------------------------------------------------------------------

        /// <summary>
        /// The key of the rate-limit and on-change tables: the text <see cref="ComposeKey"/>
        /// gives, held whole or as subsystem + key so a lookup builds no string. Two keys are
        /// equal exactly when their composed texts are. A table stores only the whole form.
        /// </summary>
        internal readonly struct StateKey
        {
            private readonly string prefix;    // null: the rest is the whole text
            private readonly string rest;      // null: the rest is in chars
            private readonly char[] chars;
            private readonly int restLength;

            internal StateKey(string composed)
            {
                prefix = null;
                rest = composed ?? string.Empty;
                chars = null;
                restLength = rest.Length;
            }

            internal StateKey(string subsystem, string key)
            {
                prefix = subsystem ?? string.Empty;
                rest = key ?? string.Empty;
                chars = null;
                restLength = rest.Length;
            }

            internal StateKey(string subsystem, char[] keyChars, int keyLength)
            {
                prefix = subsystem ?? string.Empty;
                rest = null;
                chars = keyChars;
                restLength = keyLength;
            }

            internal bool IsWhole => prefix == null && rest != null;

            private int Length => prefix == null ? restLength : prefix.Length + 1 + restLength;

            public override string ToString()
            {
                string key = rest ?? (chars == null ? string.Empty : new string(chars, 0, restLength));
                return prefix == null ? key : ComposeKey(prefix, key);
            }

            internal bool SameTextAs(StateKey other)
            {
                if (Length != other.Length)
                    return false;
                if (other.IsWhole)
                    return ReadsAs(other.rest);
                if (IsWhole)
                    return other.ReadsAs(rest);
                return ReadsAs(other.ToString());
            }

            // Caller checked the lengths are equal.
            private bool ReadsAs(string whole)
            {
                int start = 0;
                if (prefix != null)
                {
                    if (whole[prefix.Length] != '|'
                        || string.CompareOrdinal(whole, 0, prefix, 0, prefix.Length) != 0)
                        return false;
                    start = prefix.Length + 1;
                }
                return rest != null
                    ? string.CompareOrdinal(whole, start, rest, 0, restLength) == 0
                    : SameChars(whole, start, chars, restLength);
            }

            // FNV-1a over the composed text, so every form of one key hashes alike.
            internal int HashText()
            {
                unchecked
                {
                    uint hash = 2166136261;
                    if (prefix != null)
                    {
                        for (int i = 0; i < prefix.Length; i++)
                            hash = (hash ^ prefix[i]) * 16777619;
                        hash = (hash ^ '|') * 16777619;
                    }
                    if (rest != null)
                    {
                        for (int i = 0; i < rest.Length; i++)
                            hash = (hash ^ rest[i]) * 16777619;
                    }
                    else
                    {
                        for (int i = 0; i < restLength; i++)
                            hash = (hash ^ chars[i]) * 16777619;
                    }
                    return (int)hash;
                }
            }
        }

        private static bool SameChars(string text, int start, char[] chars, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (text[start + i] != chars[i])
                    return false;
            }
            return true;
        }

        private sealed class StateKeyComparer : IEqualityComparer<StateKey>
        {
            internal static readonly StateKeyComparer Instance = new StateKeyComparer();

            public bool Equals(StateKey x, StateKey y) => x.SameTextAs(y);

            public int GetHashCode(StateKey key) => key.HashText();
        }
    }
}
