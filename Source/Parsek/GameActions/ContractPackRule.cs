using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A contract pack's own offer limits, counted over the committed timeline (todo
    /// STRATEGIA-SUPPORT). Game rule: a contract the committed future accepts already takes its
    /// place in the pack's limits. Contract Configurator offers a contract while its type (and
    /// its groups) hold fewer than <c>maxSimultaneous</c> open contracts and fewer than
    /// <c>maxCompletions</c> open or completed ones, and while no other contract of the type
    /// (or group) has the same value for a key marked unique. It reads the contracts of the
    /// loaded game alone, so after a rewind it offers, or accepts on its own, a second copy of a
    /// contract the timeline accepts later: the advance would be paid twice, and the committed
    /// contract could end when its date comes because the limit is already taken.
    ///
    /// <para>Pure. Contracts that Contract Configurator allows are judged again with the committed future
    /// accepts counted in; nothing is ever allowed that it refused. With no committed future
    /// accept of the type or group (a career that never rewinds) the answer never changes.</para>
    /// </summary>
    internal static class ContractPackRule
    {
        internal const string Tag = "ContractPack";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One contract the limits count: open now, or accepted by the committed future.</summary>
        internal sealed class Holder
        {
            internal string Guid;
            /// <summary>Contract Configurator's contract type name (the saved <c>subtype</c>).</summary>
            internal string TypeName;
            internal string Title;
            /// <summary>When it opens; at or before now for a contract that is open.</summary>
            internal double StartUT;
            /// <summary>When the committed timeline or its deadline ends it; +infinity for neither.</summary>
            internal double EndUT = double.PositiveInfinity;
            /// <summary>True when the row at <see cref="EndUT"/> completes it.</summary>
            internal bool EndsCompleted;
            /// <summary>The saved <c>UNIQUE_DATA</c> values, as text; null for none.</summary>
            internal Dictionary<string, string> UniqueData;
        }

        /// <summary>One pair of limits: the contract type's own, or one of its groups'.</summary>
        internal sealed class Limit
        {
            internal string Label;
            /// <summary>True for a contract type name the limit counts.</summary>
            internal Func<string, bool> Covers;
            /// <summary>0 for no limit, as in the pack's file.</summary>
            internal int MaxSimultaneous;
            /// <summary>0 for no limit, as in the pack's file.</summary>
            internal int MaxCompletions;
            /// <summary>Contracts it covers that are completed in the loaded game.</summary>
            internal int Completed;
        }

        /// <summary>
        /// Pure: the committed accepts the loaded game does not show. Those after
        /// <paramref name="nowUT"/>, and, with <paramref name="liveGuids"/> (null when the
        /// contract patch has nothing waiting), the reached ones whose guid the game has not held
        /// since the last patch and that are open now or were completed.
        /// </summary>
        internal static List<Holder> SelectNotInTheGame(IList<Holder> accepts, double nowUT, ICollection<string> liveGuids)
        {
            var result = new List<Holder>();
            for (int i = 0; accepts != null && i < accepts.Count; i++)
            {
                Holder a = accepts[i];
                bool waiting = liveGuids != null && (a.EndUT > nowUT || a.EndsCompleted) && !liveGuids.Contains(a.Guid);
                if (a.StartUT > nowUT || waiting)
                    result.Add(a);
            }
            return result;
        }

        /// <summary>
        /// Pure: the committed future accept that leaves no place for one more contract under
        /// <paramref name="limit"/>, or null when there is a place. <paramref name="open"/> are
        /// the contracts open now other than the judged one; <paramref name="future"/> the
        /// committed accepts the game does not show yet (<see cref="SelectNotInTheGame"/>). A contract in both lists (offered
        /// now, accepted later) counts from its accept. The judged contract needs its place until
        /// <paramref name="releaseUT"/>, when its deadline would end it if it were accepted now
        /// (+infinity for none), as a Mission Control slot does (design 8.2).
        /// </summary>
        internal static Holder FindLimitHolder(Limit limit, IList<Holder> open, IList<Holder> future, double nowUT,
            double releaseUT, out string reason)
        {
            reason = null;
            if (limit == null || limit.Covers == null || future == null || future.Count == 0
                || (limit.MaxSimultaneous <= 0 && limit.MaxCompletions <= 0))
                return null;

            var held = new List<Holder>();
            for (int i = 0; open != null && i < open.Count; i++)
                if (limit.Covers(open[i].TypeName) && !IsCommittedFutureAccept(future, open[i].Guid))
                    held.Add(open[i]);
            Holder firstFuture = null;
            for (int i = 0; i < future.Count; i++)
            {
                Holder f = future[i];
                if (!limit.Covers(f.TypeName))
                    continue;
                if (firstFuture == null || f.StartUT < firstFuture.StartUT)
                    firstFuture = f;
                held.Add(f);
            }
            if (firstFuture == null)
                return null;

            if (limit.MaxCompletions > 0 && limit.Completed + held.Count >= limit.MaxCompletions)
            {
                reason = $"{limit.Label} maxCompletions={limit.MaxCompletions.ToString(IC)} " +
                    $"completed={limit.Completed.ToString(IC)} open+committed={held.Count.ToString(IC)}";
                return firstFuture;
            }
            if (limit.MaxSimultaneous > 0)
            {
                double peakUT;
                int peak = PeakOpen(held, nowUT, releaseUT, out peakUT);
                if (peak >= limit.MaxSimultaneous)
                {
                    reason = $"{limit.Label} maxSimultaneous={limit.MaxSimultaneous.ToString(IC)} " +
                        $"open={peak.ToString(IC)} at ut={peakUT.ToString("R", IC)}";
                    return firstFuture;
                }
            }
            return null;
        }

        /// <summary>Pure: the most contracts open at one moment from <paramref name="nowUT"/> to
        /// before <paramref name="untilUT"/>, and the first such moment. A contract ending at the moment another starts gives it its
        /// place.</summary>
        internal static int PeakOpen(IList<Holder> contracts, double nowUT, double untilUT, out double peakUT)
        {
            peakUT = nowUT;
            int peak = 0;
            if (contracts == null)
                return 0;
            for (int i = 0; i < contracts.Count; i++)
            {
                // The count only rises at a start, so the peak is at one of them.
                double at = Math.Max(nowUT, contracts[i].StartUT);
                if (at >= untilUT)
                    continue;
                int open = 0;
                for (int j = 0; j < contracts.Count; j++)
                    if (Math.Max(nowUT, contracts[j].StartUT) <= at && contracts[j].EndUT > at)
                        open++;
                if (open > peak || (open == peak && at < peakUT))
                {
                    peak = open;
                    peakUT = at;
                }
            }
            return peak;
        }

        /// <summary>One key the pack marks unique (a <c>uniquenessCheck</c>).</summary>
        internal sealed class UniqueKey
        {
            /// <summary>True for a contract type name it is compared with.</summary>
            internal Func<string, bool> Covers;
            /// <summary>True when only open contracts count (<c>CONTRACT_ACTIVE</c>,
            /// <c>GROUP_ACTIVE</c>), false when finished ones do too (<c>_ALL</c>).</summary>
            internal bool OnlyWhileOpen;
        }

        /// <summary>
        /// Pure: the committed future accept that holds a value the pack allows once, or null.
        /// <paramref name="values"/> are the judged contract's values as text. A key that is
        /// unique among open contracts only is held by an accept that would be open together with
        /// the judged contract, which stays open from <paramref name="nowUT"/> to
        /// <paramref name="releaseUT"/> as in <see cref="FindLimitHolder"/>.
        /// </summary>
        internal static Holder FindUniqueHolder(IDictionary<string, UniqueKey> uniqueKeys,
            IDictionary<string, string> values, IList<Holder> future, double nowUT, double releaseUT, out string reason)
        {
            reason = null;
            if (uniqueKeys == null || values == null || future == null)
                return null;
            for (int i = 0; i < future.Count; i++)
            {
                Holder f = future[i];
                if (f.UniqueData == null)
                    continue;
                bool openTogether = f.StartUT < releaseUT && f.EndUT > nowUT;
                foreach (KeyValuePair<string, UniqueKey> key in uniqueKeys)
                {
                    string mine;
                    string theirs;
                    if (!values.TryGetValue(key.Key, out mine) || string.IsNullOrEmpty(mine)
                        || !f.UniqueData.TryGetValue(key.Key, out theirs)
                        || !string.Equals(mine.Trim(), theirs, StringComparison.Ordinal)
                        || !key.Value.Covers(f.TypeName)
                        || (key.Value.OnlyWhileOpen && !openTogether))
                        continue;
                    reason = "unique " + key.Key + "=" + theirs + (key.Value.OnlyWhileOpen ? " among open contracts" : "");
                    return f;
                }
            }
            return null;
        }

        /// <summary>Pure: true when the contract is itself a committed future accept, so the
        /// timeline's own offer is never refused for the place it takes.</summary>
        internal static bool IsCommittedFutureAccept(IList<Holder> future, string guid)
        {
            if (future == null || string.IsNullOrEmpty(guid))
                return false;
            for (int i = 0; i < future.Count; i++)
                if (string.Equals(future[i].Guid, guid, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>Pure: a contract pack's contract as its accept snapshot saves it, or null for
        /// any other contract.</summary>
        internal static Holder FromSnapshot(string guid, ConfigNode snapshot)
        {
            if (snapshot == null
                || !string.Equals(snapshot.GetValue("type"), PackContractType, StringComparison.Ordinal))
                return null;
            string typeName = snapshot.GetValue("subtype");
            if (string.IsNullOrEmpty(typeName))
                return null;
            return new Holder
            {
                Guid = guid,
                TypeName = typeName.Trim(),
                Title = snapshot.GetValue("title"),
                UniqueData = ReadValues(snapshot.GetNode("UNIQUE_DATA"))
            };
        }

        /// <summary>The class name Contract Configurator saves as <c>type</c> on every pack contract.</summary>
        internal const string PackContractType = "ConfiguredContract";

        /// <summary>Pure: a node's values as trimmed text; null for none.</summary>
        internal static Dictionary<string, string> ReadValues(ConfigNode node)
        {
            if (node == null || node.values == null || node.values.Count == 0)
                return null;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < node.values.Count; i++)
                values[node.values[i].name] = (node.values[i].value ?? "").Trim();
            return values;
        }
    }
}
