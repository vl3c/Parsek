using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Parsek
{
    /// <summary>Whose progress a new part is (<see cref="IModProgressAdapter.Owner"/>).</summary>
    internal enum ModProgressOwner
    {
        /// <summary>No flight made it (a satellite scanning on its own, monthly research): an
        /// untagged row, written at once.</summary>
        NoFlight,

        /// <summary>The flight being recorded made it: tagged to it, so a Re-Fly that replaces
        /// the flight takes it back. With no flight being recorded it is untagged.</summary>
        LiveFlight,
    }

    /// <summary>
    /// Reads and writes the progress ONE other mod keeps in its own save data, for
    /// <see cref="ModProgressKeeper"/> (todo MOD-PROGRESS-RETURNS-ON-ITS-DATE). The state of a
    /// subject (a body) is an object only the adapter reads. It is always absolute: a set of
    /// things found, or the highest level reached, never an increment, so merging it twice
    /// changes nothing.
    /// </summary>
    internal interface IModProgressAdapter
    {
        /// <summary>Written on every row; never renamed. No '/'.</summary>
        string ModId { get; }

        /// <summary>
        /// The mod's live state per subject. False while the mod is not installed, not loaded in
        /// this scene, or still reading its save. The values may be the mod's own live objects:
        /// the keeper never keeps or changes one.
        /// </summary>
        bool TryReadLive(out Dictionary<string, object> state);

        /// <summary>
        /// What <paramref name="live"/> has over <paramref name="known"/> (null: nothing known),
        /// as a new object, or null for nothing. With <paramref name="everything"/> false a
        /// growth too small for a row of its own is null too; it stays in the difference and is
        /// asked for again.
        /// </summary>
        object Diff(string subject, object known, object live, bool everything);

        /// <summary>True when the player reset the subject: <paramref name="live"/> (null: the
        /// subject is gone) lost something of <paramref name="known"/>.</summary>
        bool IsCleared(string subject, object known, object live);

        /// <summary>Everything in either; a new object that shares nothing with them. Either
        /// may be null, not both.</summary>
        object Merge(object a, object b);

        /// <summary>The row text of a state. No ';', no '//', no braces, no line break
        /// (<see cref="ModProgressRows.IsSafeText"/>); <see cref="ModProgressRows.PackBytes"/> is safe.</summary>
        string Encode(object state);

        bool TryDecode(string text, out object state);

        /// <summary>Adds the states to the mod's live data, never removing anything. Returns how
        /// many subjects changed.</summary>
        int MergeIntoLive(IDictionary<string, object> states);

        ModProgressOwner Owner(string subject, object delta);

        /// <summary>The Timeline text, or null for a row the Timeline does not list.</summary>
        string Label(string subject, object delta);
    }

    /// <summary>
    /// An adapter whose state can also go down: what a later flight on the timeline uses up is
    /// held back before that flight has it (game actions design 3.16, ScrapYard).
    /// </summary>
    internal interface IModTimelineAdapter : IModProgressAdapter
    {
        /// <summary>Called before every step with the clock; <paramref name="first"/>: the first
        /// look after a load.</summary>
        void Begin(double clockUT, bool first);

        /// <summary>
        /// What the rows after the clock add up to, per subject, on their own. Called at the
        /// first look and whenever the rows changed, before the due rows are merged. Holds back
        /// at once what they use up, and <see cref="IModProgressAdapter.MergeIntoLive"/> does the
        /// same later. Returns how much it took out of the mod.
        /// </summary>
        int SetAhead(IDictionary<string, object> states);
    }

    /// <summary>The pure half of the mod progress rows: text safety, packing, folding.</summary>
    internal static class ModProgressRows
    {
        internal const string Tag = "ModProgress";

        /// <summary>A packed payload longer than this when unpacked is refused as damaged.</summary>
        internal const int MaxUnpackedBytes = 4 * 1024 * 1024;

        /// <summary>
        /// Pure: true for a text a ConfigNode value and an event detail field both keep as it
        /// is. ConfigNode cuts a value at "//", reads a brace as a node and trims the ends; the
        /// event detail splits at ';'.
        /// </summary>
        internal static bool IsSafeText(string text)
        {
            if (string.IsNullOrEmpty(text)
                || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[text.Length - 1]))
                return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == ';' || c == '{' || c == '}' || char.IsControl(c)
                    || (c == '/' && i + 1 < text.Length && text[i + 1] == '/'))
                    return false;
            }
            return true;
        }

        /// <summary>Deflates <paramref name="bytes"/> into url-safe base64 with no padding.</summary>
        internal static string PackBytes(byte[] bytes)
        {
            using (var stream = new MemoryStream())
            {
                using (var deflater = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true))
                    deflater.Write(bytes, 0, bytes.Length);
                return new StringBuilder(Convert.ToBase64String(stream.ToArray()))
                    .Replace('+', '-').Replace('/', '_').Replace("=", "").ToString();
            }
        }

        /// <summary>The reverse of <see cref="PackBytes"/>; false for a damaged text.</summary>
        internal static bool TryUnpackBytes(string text, out byte[] bytes)
        {
            bytes = null;
            if (string.IsNullOrEmpty(text))
                return false;
            try
            {
                string b64 = text.Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight((b64.Length + 3) / 4 * 4, '=');
                using (var input = new MemoryStream(Convert.FromBase64String(b64)))
                using (var inflater = new DeflateStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[8192];
                    int read;
                    while ((read = inflater.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (output.Length + read > MaxUnpackedBytes)
                            return false;
                        output.Write(buffer, 0, read);
                    }
                    bytes = output.ToArray();
                    return true;
                }
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidDataException || ex is IOException)
            {
                return false;
            }
        }

        /// <summary>Pure: a row the keeper can read.</summary>
        internal static bool IsModProgressRow(GameAction a)
        {
            return a != null && a.Type == GameActionType.ModProgress
                && !string.IsNullOrEmpty(a.ModId) && !string.IsNullOrEmpty(a.ModSubject)
                && !string.IsNullOrEmpty(a.ModPayload);
        }

        /// <summary>
        /// Pure: the rows of <paramref name="modId"/> dated after <paramref name="afterUT"/> and
        /// at or before <paramref name="clockUT"/>, in date order (then the order they were
        /// made). A row of a recording in <paramref name="suppressed"/> (the flight a running
        /// Re-Fly replaces) is left out.
        /// </summary>
        internal static List<GameAction> CollectRows(IEnumerable<GameAction> actions, string modId,
            double afterUT, double clockUT, ICollection<string> suppressed)
        {
            var rows = new List<GameAction>();
            if (actions == null)
                return rows;
            foreach (GameAction a in actions)
            {
                if (!IsModProgressRow(a) || !string.Equals(a.ModId, modId, StringComparison.Ordinal))
                    continue;
                if (!(a.UT > afterUT) || !(a.UT <= clockUT))
                    continue;
                if (suppressed != null && !string.IsNullOrEmpty(a.RecordingId) && suppressed.Contains(a.RecordingId))
                    continue;
                rows.Add(a);
            }
            rows.Sort((x, y) =>
            {
                int c = x.UT.CompareTo(y.UT);
                return c != 0 ? c : x.CaptureSequence.CompareTo(y.CaptureSequence);
            });
            return rows;
        }

        /// <summary>
        /// Pure: the state <paramref name="rows"/> (in order) add up to, per subject. A reset
        /// row ends the older rows of its subject. A payload the adapter cannot read is counted
        /// in <paramref name="unreadable"/> and skipped.
        /// </summary>
        internal static Dictionary<string, object> Fold(
            IModProgressAdapter adapter, IReadOnlyList<GameAction> rows, out int unreadable)
        {
            unreadable = 0;
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++)
            {
                GameAction row = rows[i];
                object part;
                if (!adapter.TryDecode(row.ModPayload, out part) || part == null)
                {
                    unreadable++;
                    continue;
                }
                object have;
                result[row.ModSubject] = !row.ModProgressClear && result.TryGetValue(row.ModSubject, out have)
                    ? adapter.Merge(have, part)
                    : part;
            }
            return result;
        }

        /// <summary>Pure: the earliest row of <paramref name="modId"/> after <paramref name="afterUT"/>;
        /// +infinity for none.</summary>
        internal static double NextRowUTAfter(IEnumerable<GameAction> actions, string modId, double afterUT)
        {
            double next = double.PositiveInfinity;
            if (actions == null)
                return next;
            foreach (GameAction a in actions)
            {
                if (IsModProgressRow(a) && a.UT > afterUT && a.UT < next
                    && string.Equals(a.ModId, modId, StringComparison.Ordinal))
                    next = a.UT;
            }
            return next;
        }
    }

    /// <summary>
    /// What the rewind paths tell <see cref="ModProgressKeeper"/>. A seam of its own, so that the
    /// rewind code does not reference the keeper, which reads the effective ledger (the residue
    /// ratchet of scripts/arch/test_semantic.py).
    /// </summary>
    internal static class ModProgressHooks
    {
        /// <summary>A rewind or a Re-Fly is about to capture the ledger; the argument says which.</summary>
        internal static event Action<string> LedgerLeaving;

        /// <summary>
        /// A Re-Fly attempt is undone and a load of an earlier save follows (a retry, the Esc-menu
        /// discard, a plain rewind): its session id, and why. Not raised by the discard at a scene
        /// exit, which goes on in the attempt's world: the mod keeps what it got there.
        /// </summary>
        internal static event Action<string, string> ReFlyAttemptUndone;

        internal static void RaiseLedgerLeaving(string why) => LedgerLeaving?.Invoke(why);

        internal static void RaiseReFlyAttemptUndone(string sessionId, string why)
            => ReFlyAttemptUndone?.Invoke(sessionId, why);
    }
}
