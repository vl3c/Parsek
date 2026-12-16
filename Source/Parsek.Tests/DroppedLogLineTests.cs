using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo DROPPED-LOG-LINE-GARBAGE: a <see cref="ParsekLog.VerboseRateLimited(string,string,string,double)"/>
    /// or <see cref="ParsekLog.VerboseOnChange(string,string,string,string)"/> call written with
    /// interpolated strings builds nothing when its line is not printed, prints the text the
    /// plain string form prints when it is, and takes the same decision as the string form.
    ///
    /// Allocation is read with the runtime's per-thread allocated-bytes counter, which mono (CI)
    /// has and the Windows .NET Framework test host does not; there the allocation cells return
    /// without asserting, as in <see cref="PlaybackFlagsPassAllocationTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class DroppedLogLineTests : IDisposable
    {
        private const string Sub = "UnitTest";

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly Func<long> AllocatedBytes = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private readonly CultureInfo savedCulture = Thread.CurrentThread.CurrentCulture;
        private double now = 5000.0;
        private int holesRun;

        public DroppedLogLineTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            int testThread = Environment.CurrentManagedThreadId;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (Environment.CurrentManagedThreadId == testThread)
                    logLines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => now;
        }

        public void Dispose()
        {
            Thread.CurrentThread.CurrentCulture = savedCulture;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private int Hole(int value)
        {
            holesRun++;
            return value;
        }

        private static string Text(string line)
        {
            const string head = "[Parsek][VERBOSE][" + Sub + "] ";
            Assert.StartsWith(head, line);
            return line.Substring(head.Length);
        }

        // ================================================================
        // Bytes of a dropped call
        // ================================================================

        private int recIndex = 137;
        private uint pid = 2744161234u;
        private double ut = 123456.789;
        private string vessel = "Mun Lander";
        private bool visible = true;

        private Dictionary<string, Action> DroppedForms() => new Dictionary<string, Action>
        {
            ["rate: constant key, interpolated message"] = () =>
                ParsekLog.VerboseRateLimited(Sub, "fixed", $"ghost #{recIndex} \"{vessel}\" ut={ut:F1} visible={visible}"),
            ["rate: interpolated key, interpolated message"] = () =>
                ParsekLog.VerboseRateLimited(Sub, $"ghost-{recIndex}-{pid}", $"ghost #{recIndex} ut={ut:F1}"),
            ["rate: interpolated key, constant message"] = () =>
                ParsekLog.VerboseRateLimited(Sub, $"plain-{recIndex}", "nothing to say"),
            ["rate: constant key, constant message"] = () =>
                ParsekLog.VerboseRateLimited(Sub, "plain", "nothing to say"),
            ["rate: invariant message"] = () =>
                ParsekLog.VerboseRateLimited(Sub, $"inv-{recIndex}", CultureInfo.InvariantCulture,
                    $"ghost #{recIndex} ut={ut:F1}", 2.0),
            ["change: constant identity and state, interpolated message"] = () =>
                ParsekLog.VerboseOnChange(Sub, "id", "state", $"ghost #{recIndex} ut={ut:F1}"),
            ["change: interpolated identity and state, interpolated message"] = () =>
                ParsekLog.VerboseOnChange(Sub, $"id-{recIndex}", $"{visible}|{pid}", $"ghost #{recIndex} ut={ut:F1}"),
            ["change: constant everything"] = () =>
                ParsekLog.VerboseOnChange(Sub, "id2", "state", "nothing to say"),
            ["change: invariant message"] = () =>
                ParsekLog.VerboseOnChange(Sub, $"idinv-{recIndex}", "state", CultureInfo.InvariantCulture,
                    $"ghost #{recIndex} ut={ut:F1}"),
        };

        // catches: any form of the two calls that makes a string, a box or a key on a dropped call.
        [Fact]
        public void ADroppedCall_AllocatesNothing_InEveryForm()
        {
            var failures = new List<string>();
            foreach (KeyValuePair<string, Action> form in DroppedForms())
            {
                form.Value();
                int printed = logLines.Count;
                for (int i = 0; i < 50; i++)
                    form.Value();
                Assert.Equal(printed, logLines.Count);
                if (AllocatedBytes == null)
                    continue;

                const int calls = 1000;
                long before = AllocatedBytes();
                for (int i = 0; i < calls; i++)
                    form.Value();
                long perCall = (AllocatedBytes() - before) / calls;
                output.WriteLine($"{form.Key}: {perCall} B per dropped call");
                if (perCall != 0)
                    failures.Add($"{form.Key}: {perCall} B");
            }
            Assert.Empty(failures);
            if (AllocatedBytes == null)
                output.WriteLine("no per-thread allocation counter on this runtime; decisions checked only");
        }

        // ================================================================
        // Text
        // ================================================================

        private enum Sample { None, MunApproach }

        private sealed class NullText
        {
            public override string ToString() => null;
        }

        public static IEnumerable<object[]> Cultures()
        {
            yield return new object[] { "de-DE" };
            yield return new object[] { "ro-RO" };
            yield return new object[] { "sv-SE" };
            yield return new object[] { "en-US" };
            yield return new object[] { "" };
        }

        // catches: a hole that the handler formats differently from the same $"..." string, in a
        // culture with a decimal comma as much as in the game's own.
        [Theory]
        [MemberData(nameof(Cultures))]
        public void AnInterpolatedMessage_PrintsTheTextOfTheSameString(string culture)
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            double d = -1234567.8912;
            float f = 0.000125f;
            int negative = -42;
            long big = long.MinValue;
            double? some = 1.5;
            double? none = null;
            string missing = null;
            object nothing = null;
            var guid = new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            var when = new DateTime(2026, 12, 16, 22, 41, 5);
            var vector = new UnityEngine.Vector3(1.5f, -2.25f, 1e6f);
            var vectorD = new Vector3d(1.5, -2.25, 1e12);
            char c = 'x';

            string a = $"d={d} f1={d:F1} f3={d:F3} n0={d:N0} e={d:E3} g4={d:G4} r={d:R} p={f:P2} f={f}";
            ParsekLog.VerboseRateLimited(Sub, "a", $"d={d} f1={d:F1} f3={d:F3} n0={d:N0} e={d:E3} g4={d:G4} r={d:R} p={f:P2} f={f}");
            string b = $"i={negative} l={big} x={pid:X8} d5={recIndex:D5} b={visible} c={c} en={Sample.MunApproach} end={Sample.MunApproach:D}";
            ParsekLog.VerboseRateLimited(Sub, "b", $"i={negative} l={big} x={pid:X8} d5={recIndex:D5} b={visible} c={c} en={Sample.MunApproach} end={Sample.MunApproach:D}");
            string e = $"s={some} n={none} nf={none:F1} m={missing} o={nothing} t={new NullText()} g={guid:N} w={when} wo={when:o}";
            ParsekLog.VerboseRateLimited(Sub, "e", $"s={some} n={none} nf={none:F1} m={missing} o={nothing} t={new NullText()} g={guid:N} w={when} wo={when:o}");
            string p = $"[{negative,8}][{negative,-8}][{vessel,14}][{vessel,-14}][{vessel,3}][{d,16:F2}][{d,-16:F2}][{missing,4}]";
            ParsekLog.VerboseRateLimited(Sub, "p", $"[{negative,8}][{negative,-8}][{vessel,14}][{vessel,-14}][{vessel,3}][{d,16:F2}][{d,-16:F2}][{missing,4}]");
            string v = $"v={vector} vf={vector:F1} vd={vectorD} {{braces}} nan={double.NaN} inf={double.NegativeInfinity}";
            ParsekLog.VerboseRateLimited(Sub, "v", $"v={vector} vf={vector:F1} vd={vectorD} {{braces}} nan={double.NaN} inf={double.NegativeInfinity}");
            string j = $"joined {d:F1} " + $"and {negative}";
            ParsekLog.VerboseRateLimited(Sub, "j", $"joined {d:F1} " + $"and {negative}");
            ParsekLog.VerboseOnChange(Sub, "a", "s", $"d={d} f1={d:F1} f3={d:F3} n0={d:N0} e={d:E3} g4={d:G4} r={d:R} p={f:P2} f={f}");
            ParsekLog.VerboseOnChange(Sub, "p", "s", $"[{negative,8}][{negative,-8}][{vessel,14}][{vessel,-14}][{vessel,3}][{d,16:F2}][{d,-16:F2}][{missing,4}]");

            Assert.Equal(new[] { a, b, e, p, v, j, a, p }, logLines.ConvertAll(Text));
        }

        // catches: the culture argument not reaching a hole, or changing more than the culture.
        [Theory]
        [MemberData(nameof(Cultures))]
        public void AnInvariantMessage_PrintsTheTextOfStringFormatInvariant(string culture)
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            CultureInfo ic = CultureInfo.InvariantCulture;
            double d = -1234567.8912;
            string expected = string.Format(ic, "ut={0:F2} n={1} r={2:R} w={3,12:F1} x={4}", d, -42, d, d, d);

            ParsekLog.VerboseRateLimited(Sub, "a", ic, $"ut={d:F2} n={-42} r={d:R} w={d,12:F1} x={d}");
            ParsekLog.VerboseRateLimited(Sub, $"a-{recIndex}", ic, $"ut={d:F2} n={-42} r={d:R} w={d,12:F1} x={d}");
            ParsekLog.VerboseOnChange(Sub, "a", "s", ic, $"ut={d:F2} n={-42} r={d:R} w={d,12:F1} x={d}");
            ParsekLog.VerboseOnChange(Sub, $"a-{recIndex}", "s", ic, $"ut={d:F2} n={-42} r={d:R} w={d,12:F1} x={d}");
            ParsekLog.VerboseOnChange(Sub, "b", $"s-{recIndex}", ic, $"ut={d:F2} n={-42} r={d:R} w={d,12:F1} x={d}");
            ParsekLog.VerboseOnChange(Sub, $"b-{recIndex}", $"s-{recIndex}", ic, $"ut={d:F2} n={-42} r={d:R} w={d,12:F1} x={d}");

            Assert.Equal(6, logLines.Count);
            Assert.All(logLines, line => Assert.Equal(expected, Text(line)));
        }

        // ================================================================
        // Keys
        // ================================================================

        // catches: a key hole formatted differently from the same string, so the interpolated and
        // the string form of one key would throttle apart.
        [Theory]
        [MemberData(nameof(Cultures))]
        public void AnInterpolatedKey_IsTheSameEntryAsTheSameString(string culture)
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            double d = -1234.5;
            long minimum = long.MinValue;
            ulong maximum = ulong.MaxValue;
            string missing = null;
            char c = 'k';
            string key =
                $"k|{recIndex}|{-recIndex}|{0}|{pid}|{minimum}|{maximum}|{visible}|{c}|{missing}|{vessel}|{Sample.MunApproach}|{d:F2}|{pid:X8}|{recIndex,6}|{d,-9:F1}|";

            ParsekLog.VerboseRateLimited(Sub, key, "first");
            ParsekLog.VerboseRateLimited(Sub,
                $"k|{recIndex}|{-recIndex}|{0}|{pid}|{minimum}|{maximum}|{visible}|{c}|{missing}|{vessel}|{Sample.MunApproach}|{d:F2}|{pid:X8}|{recIndex,6}|{d,-9:F1}|",
                $"second {recIndex}");
            ParsekLog.VerboseRateLimitedComposed(Sub, ParsekLog.ComposeKey(Sub, key), () => "third");
            Assert.Equal(1, ParsekLog.RateLimitKeyCount);

            ParsekLog.VerboseOnChange(Sub, key, key, "first");
            ParsekLog.VerboseOnChange(Sub,
                $"k|{recIndex}|{-recIndex}|{0}|{pid}|{minimum}|{maximum}|{visible}|{c}|{missing}|{vessel}|{Sample.MunApproach}|{d:F2}|{pid:X8}|{recIndex,6}|{d,-9:F1}|",
                $"k|{recIndex}|{-recIndex}|{0}|{pid}|{minimum}|{maximum}|{visible}|{c}|{missing}|{vessel}|{Sample.MunApproach}|{d:F2}|{pid:X8}|{recIndex,6}|{d,-9:F1}|",
                $"second {recIndex}");
            Assert.Equal(1, ParsekLog.OnChangeKeyCount);
            Assert.Equal(2, logLines.Count);
        }

        // catches: two keys whose texts differ sharing an entry, and one text split into
        // subsystem and key at another place not sharing it, as it does today.
        [Fact]
        public void KeysAreEqual_ExactlyWhenTheirComposedTextsAre()
        {
            var texts = new[]
            {
                (sub: "A|B", key: "C"), (sub: "A", key: "B|C"), (sub: "A", key: "BC"), (sub: "AB", key: "C"),
                (sub: "", key: "A|B|C"), (sub: null, key: "A|B|C"), (sub: "A", key: "B|D"), (sub: "A", key: "B|"),
                (sub: "A|B", key: "|"), (sub: "a", key: "B|C"),
            };
            foreach (var x in texts)
            {
                foreach (var y in texts)
                {
                    string xText = ParsekLog.ComposeKey(x.sub, x.key);
                    bool same = xText == ParsekLog.ComposeKey(y.sub, y.key);
                    char[] yChars = (y.key + "junk").ToCharArray();
                    foreach (ParsekLog.StateKey left in new[]
                        { new ParsekLog.StateKey(xText), new ParsekLog.StateKey(x.sub, x.key),
                          new ParsekLog.StateKey(x.sub, x.key.ToCharArray(), x.key.Length) })
                    {
                        Assert.Equal(xText, left.ToString());
                        foreach (ParsekLog.StateKey right in new[]
                            { new ParsekLog.StateKey(y.sub, y.key),
                              new ParsekLog.StateKey(y.sub, yChars, y.key.Length) })
                        {
                            Assert.Equal(same, left.SameTextAs(right));
                            Assert.Equal(same, right.SameTextAs(left));
                            if (same)
                                Assert.Equal(left.HashText(), right.HashText());
                        }
                    }
                }
            }
        }

        // catches: a stored key that still points at the borrowed buffer (the next key would
        // overwrite it), and a table that grows with calls instead of with keys.
        [Fact]
        public void StoredKeys_KeepTheirText_AndTheTablesHoldOneEntryPerKey()
        {
            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < 100; i++)
                {
                    ParsekLog.VerboseRateLimited(Sub, $"rate-{i}", $"line {i}");
                    ParsekLog.VerboseRateLimited(Sub, $"rate-plain-{i}", "line");
                    ParsekLog.VerboseOnChange(Sub, $"change-{i}", $"state-{i}", $"line {i}");
                }
            }
            Assert.Equal(200, ParsekLog.RateLimitKeyCount);
            Assert.Equal(100, ParsekLog.OnChangeKeyCount);
            Assert.Equal(300, logLines.Count);

            Assert.Equal(3, ParsekLog.ForgetKeysNamingNumbers(new uint[] { 42 }));
            Assert.Equal(99, ParsekLog.ClearVerboseOnChangeIdentitiesWithPrefix(Sub, "change-"));
            Assert.Equal(0, ParsekLog.OnChangeKeyCount);
        }

        // catches: a key longer than the pooled buffer losing its tail.
        [Fact]
        public void ALongKey_IsKeptWhole()
        {
            string tail = new string('z', 3000);
            ParsekLog.VerboseRateLimited(Sub, $"long-{tail}-{1}", $"one {recIndex}");
            ParsekLog.VerboseRateLimited(Sub, $"long-{tail}-{2}", $"two {recIndex}");
            ParsekLog.VerboseRateLimited(Sub, $"long-{tail}-" + 1, $"one again {recIndex}");
            Assert.Equal(new[] { "one 137", "two 137" }, logLines.ConvertAll(Text));
        }

        // ================================================================
        // The decision
        // ================================================================

        // catches: a dropped line whose holes ran, and a printed one whose count is wrong.
        [Fact]
        public void RateLimited_DropsWithoutRunningTheHoles_AndCountsThem()
        {
            void Call(string word) =>
                ParsekLog.VerboseRateLimited(Sub, $"k-{recIndex}", $"{word} {Hole(1)}");

            Call("first");
            now += 1.0;
            Call("dropped");
            now += 3.9;
            Call("dropped");
            Assert.Equal(1, holesRun);
            now += 0.1;
            Call("second");
            now += 5.0;
            Call("third");

            Assert.Equal(new[] { "first 1", "second 1 | suppressed=2", "third 1" }, logLines.ConvertAll(Text));
            Assert.Equal(3, holesRun);
        }

        // catches: an on-change line dropped with a changed state, or kept with the same one.
        [Fact]
        public void OnChange_PrintsWhenTheStateKeyChanges_InEveryForm()
        {
            void Call(int state) =>
                ParsekLog.VerboseOnChange(Sub, $"id-{recIndex}", $"s{state}", $"state {Hole(state)}");

            Call(1);
            Call(1);
            ParsekLog.VerboseOnChange(Sub, $"id-{recIndex}", "s1", $"state {Hole(1)}");
            ParsekLog.VerboseOnChange(Sub, "id-137", $"s{1}", $"state {Hole(1)}");
            ParsekLog.VerboseOnChange(Sub, "id-137", "s1", $"state {Hole(1)}");
            ParsekLog.VerboseOnChange(Sub, "id-137", "s1", "state as a string");
            Assert.Equal(1, holesRun);
            Call(2);
            Call(1);

            Assert.Equal(new[] { "state 1", "state 2 | suppressed=5", "state 1" }, logLines.ConvertAll(Text));
        }

        [Fact]
        public void OnChange_ANullStateKeyReadsAsEmpty()
        {
            string none = null;
            ParsekLog.VerboseOnChange(Sub, "id", none, $"first {Hole(1)}");
            ParsekLog.VerboseOnChange(Sub, "id", "", $"second {Hole(2)}");
            ParsekLog.VerboseOnChange(Sub, "id", $"{none}", $"third {Hole(3)}");
            Assert.Equal(new[] { "first 1" }, logLines.ConvertAll(Text));
        }

        // catches: an empty key throttled (it never was).
        [Fact]
        public void AnEmptyKey_IsNeverThrottled()
        {
            string none = null;
            for (int i = 0; i < 2; i++)
            {
                ParsekLog.VerboseRateLimited(Sub, none, $"a{i}");
                ParsekLog.VerboseRateLimited(Sub, $"{none}", $"b{i}");
                ParsekLog.VerboseRateLimited(Sub, $"{none}", "c");
                ParsekLog.VerboseOnChange(Sub, $"{none}", "s", $"d{i}");
                ParsekLog.VerboseOnChange(Sub, none, "s", $"e{i}");
            }
            Assert.Equal(new[] { "a0", "b0", "c", "d0", "e0", "a1", "b1", "c", "d1", "e1" },
                logLines.ConvertAll(Text));
            Assert.Equal(0, ParsekLog.RateLimitKeyCount);
            Assert.Equal(0, ParsekLog.OnChangeKeyCount);
        }

        // catches: a hidden or verbose-off call that runs a hole, claims a slot or is counted.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ACallThatCannotPrint_RunsNoHoleAndTouchesNoState(bool hiddenByScope)
        {
            void CallAll()
            {
                ParsekLog.VerboseRateLimited(Sub, $"k-{Hole(1)}", $"hidden {Hole(1)}");
                ParsekLog.VerboseRateLimited(Sub, "k-1", $"hidden {Hole(1)}");
                ParsekLog.VerboseRateLimited(Sub, $"k-{Hole(1)}", "hidden");
                ParsekLog.VerboseOnChange(Sub, $"k-{Hole(1)}", $"s-{Hole(1)}", $"hidden {Hole(1)}");
            }

            if (hiddenByScope)
            {
                using (ParsekLog.SuppressScope())
                    CallAll();
            }
            else
            {
                ParsekLog.VerboseOverrideForTesting = false;
                CallAll();
                ParsekLog.VerboseOverrideForTesting = true;
            }
            Assert.Empty(logLines);
            Assert.Equal(0, holesRun);
            Assert.Equal(0, ParsekLog.RateLimitKeyCount);
            Assert.Equal(0, ParsekLog.OnChangeKeyCount);

            ParsekLog.VerboseRateLimited(Sub, $"k-{1}", $"visible {1}");
            Assert.Equal(new[] { "visible 1" }, logLines.ConvertAll(Text));
        }

        // catches: the first call of a key after a reset dropped.
        [Fact]
        public void AReset_FreesEveryKey()
        {
            ParsekLog.VerboseRateLimited(Sub, $"k-{1}", $"first {1}");
            ParsekLog.VerboseOnChange(Sub, $"k-{1}", "s", $"first {1}");
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.VerboseRateLimited(Sub, $"k-{1}", $"second {1}");
            ParsekLog.VerboseOnChange(Sub, $"k-{1}", "s", $"second {1}");
            Assert.Equal(4, logLines.Count);
        }

        // The message does not know the interval that follows it, so it is dropped unbuilt when
        // it is too early for the shortest interval its key was ever used with. The one line this
        // holds back is the first call with a shorter interval than every call before it: the
        // string form prints it, the interpolated form counts it, and the next due call prints.
        [Fact]
        public void AKeyFirstUsedWithAShorterInterval_DropsThatOneCallOnly()
        {
            void Run(Action<double> call)
            {
                logLines.Clear();
                ParsekLog.ResetRateLimitsForTesting();
                now = 100.0;
                call(5.0);      // prints
                now += 2.0;
                call(1.0);      // due for 1 s, early for 5 s
                now += 0.5;
                call(1.0);
                now += 0.75;
                call(1.0);
                now += 1.0;
                call(1.0);
                now += 2.0;
                call(5.0);      // early for its own interval although due for the shortest
                now += 3.0;
                call(5.0);
            }

            Run(interval => ParsekLog.VerboseRateLimited(Sub, "k", "t=" + now.ToString("F2", CultureInfo.InvariantCulture), interval));
            Assert.Equal(new[] { "t=100.00", "t=102.00", "t=103.25 | suppressed=1", "t=104.25", "t=109.25 | suppressed=1" },
                logLines.ConvertAll(Text));

            Run(interval => ParsekLog.VerboseRateLimited(Sub, "k", CultureInfo.InvariantCulture, $"t={now:F2}", interval));
            Assert.Equal(new[] { "t=100.00", "t=102.50 | suppressed=1", "t=104.25 | suppressed=1", "t=109.25 | suppressed=1" },
                logLines.ConvertAll(Text));
        }

        // catches: the interval remembered by one helper only, so a key the string form used with
        // a short interval would be dropped early by the interpolated form.
        [Fact]
        public void EveryHelperOfAKey_RemembersItsShortestInterval()
        {
            ParsekLog.VerboseRateLimited(Sub, "k", "first", 5.0);
            ParsekLog.VerboseRateLimited(Sub, "k", "early", 1.0);
            now += 1.5;
            ParsekLog.VerboseRateLimited(Sub, "k", $"due {1}", 1.0);

            ParsekLog.VerboseRateLimited(Sub, "f", "first", 5.0);
            ParsekLog.VerboseRateLimited(Sub, "f", () => "early", 1.0);
            now += 1.5;
            ParsekLog.VerboseRateLimited(Sub, "f", $"due {1}", 1.0);

            Assert.Equal(new[] { "first", "due 1 | suppressed=1", "first", "due 1 | suppressed=1" },
                logLines.ConvertAll(Text));
        }

        // ================================================================
        // Nested and failing holes
        // ================================================================

        private string LogInside(int n)
        {
            ParsekLog.VerboseRateLimited(Sub, $"inner-key-that-is-longer-{n}", $"inner {n}");
            return "outer" + n.ToString(CultureInfo.InvariantCulture);
        }

        // catches: a log call made from a hole of another call's key or message writing over the
        // key buffer the outer call still reads.
        [Fact]
        public void ALogCallInsideAHole_LeavesTheOuterKeyAlone()
        {
            ParsekLog.VerboseRateLimited(Sub, $"a-{LogInside(1)}-{LogInside(2)}", $"message {LogInside(3)}");
            ParsekLog.VerboseOnChange(Sub, $"b-{LogInside(4)}", $"s-{LogInside(5)}", $"change {LogInside(6)}");
            Assert.Equal(
                new[] { "inner 1", "inner 2", "inner 3", "message outer3", "inner 4", "inner 5", "inner 6", "change outer6" },
                logLines.ConvertAll(Text));

            logLines.Clear();
            ParsekLog.VerboseRateLimited(Sub, "a-outer1-outer2", "the same key as a string");
            ParsekLog.VerboseOnChange(Sub, "b-outer4", "s-outer5", "the same key as a string");
            Assert.Empty(logLines);
        }

        private static int Throws() => throw new InvalidOperationException("hole");

        // catches: a hole that throws leaving the key claimed, so the line is lost for good.
        [Fact]
        public void AHoleThatThrows_LeavesTheKeyFree()
        {
            Assert.Throws<InvalidOperationException>(
                () => ParsekLog.VerboseRateLimited(Sub, $"k-{1}", $"message {Throws()}"));
            Assert.Throws<InvalidOperationException>(
                () => ParsekLog.VerboseRateLimited(Sub, $"k-{Throws()}", $"message {1}"));
            Assert.Equal(0, ParsekLog.RateLimitKeyCount);
            ParsekLog.VerboseRateLimited(Sub, $"k-{1}", $"message {2}");
            Assert.Equal(new[] { "message 2" }, logLines.ConvertAll(Text));
        }
    }
}
