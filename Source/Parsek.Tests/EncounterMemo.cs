using System;
using System.Collections.Generic;
using HarmonyLib;

namespace Parsek.Tests
{
    /// <summary>
    /// Remembers what <see cref="SplitRuleV4.TryEncounter"/> answered, for the sweep cells that
    /// judge the same fixture lines again and again (six configurations, with and without fences,
    /// three row shapes, a line per fence run).
    ///
    /// The encounter test is a pure function of its three inputs (the conic, the start UT and the
    /// excluded body) and the frozen ephemeris constants, and it propagates 4,001 steps against
    /// every child of the body: it was nearly all of a judgment's time. While a memo is open the
    /// production method still runs for every distinct input of the process; only a repeat is
    /// answered from the map. An input is compared bit for bit, so a value that differs in its last
    /// bit is a new input, and a call that throws is not kept.
    ///
    /// A cell that measures the judgment's time, or that proves two judgments agree, runs its own
    /// judgment outside the memo (<see cref="Bypass"/>): that is also the standing proof that a
    /// remembered answer equals the computed one.
    /// </summary>
    internal sealed class EncounterMemo : IDisposable
    {
        private const string HarmonyId = "parsek.tests.encounter-memo";

        private struct Key : IEquatable<Key>
        {
            internal long Sma, Ecc, Inc, Lan, ArgPe, Mean, Epoch, From;
            internal string Body, Exclude;

            public bool Equals(Key o)
                => Sma == o.Sma && Ecc == o.Ecc && Inc == o.Inc && Lan == o.Lan && ArgPe == o.ArgPe
                && Mean == o.Mean && Epoch == o.Epoch && From == o.From
                && string.Equals(Body, o.Body, StringComparison.Ordinal)
                && string.Equals(Exclude, o.Exclude, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is Key k && Equals(k);

            public override int GetHashCode()
            {
                unchecked
                {
                    long h = Sma;
                    h = h * 31 + Mean;
                    h = h * 31 + Epoch;
                    h = h * 31 + From;
                    h = h * 31 + Ecc;
                    return (int)(h ^ (h >> 32)) ^ (Exclude == null ? 0 : Exclude.GetHashCode());
                }
            }
        }

        private struct Answer
        {
            internal bool Result;
            internal string Met;
            internal double MetUT;
        }

        private static readonly Dictionary<Key, Answer> Answers = new Dictionary<Key, Answer>();
        private static int bypass;

        private readonly Harmony harmony = new Harmony(HarmonyId);

        internal EncounterMemo()
        {
            harmony.Patch(AccessTools.Method(typeof(SplitRuleV4), nameof(SplitRuleV4.TryEncounter)),
                prefix: new HarmonyMethod(typeof(EncounterMemo), nameof(Prefix)),
                postfix: new HarmonyMethod(typeof(EncounterMemo), nameof(Postfix)));
        }

        public void Dispose() => harmony.UnpatchAll(HarmonyId);

        /// <summary>Runs <paramref name="body"/> with every encounter computed by the production
        /// method, whether the map holds it or not.</summary>
        internal static T Bypass<T>(Func<T> body)
        {
            bypass++;
            try { return body(); }
            finally { bypass--; }
        }

        private static Key KeyOf(SplitRuleV4.Conic c, double fromUT, string exclude) => new Key
        {
            Sma = BitConverter.DoubleToInt64Bits(c.Sma), Ecc = BitConverter.DoubleToInt64Bits(c.Ecc),
            Inc = BitConverter.DoubleToInt64Bits(c.Inc), Lan = BitConverter.DoubleToInt64Bits(c.Lan),
            ArgPe = BitConverter.DoubleToInt64Bits(c.ArgPe), Mean = BitConverter.DoubleToInt64Bits(c.MeanAnomalyAtEpoch),
            Epoch = BitConverter.DoubleToInt64Bits(c.Epoch), From = BitConverter.DoubleToInt64Bits(fromUT),
            Body = c.Body, Exclude = exclude,
        };

        private static bool Prefix(SplitRuleV4.Conic c, double fromUT, string exclude,
            ref string met, ref double metUT, ref bool __result, out bool __state)
        {
            __state = false;
            if (bypass > 0) return true;
            if (Answers.TryGetValue(KeyOf(c, fromUT, exclude), out Answer a))
            {
                __result = a.Result;
                met = a.Met;
                metUT = a.MetUT;
                return false;
            }
            __state = true;
            return true;
        }

        private static void Postfix(SplitRuleV4.Conic c, double fromUT, string exclude,
            ref string met, ref double metUT, ref bool __result, bool __state)
        {
            if (__state) Answers[KeyOf(c, fromUT, exclude)] = new Answer { Result = __result, Met = met, MetUT = metUT };
        }
    }
}
