using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Who covers a held kerbal, and from when to when (design 9.4.1): a stand-in is given to a
    // kerbal who is at home and booked for a later saved flight, and stays until that kerbal is
    // real again. Nobody is given for a kerbal who is away.
    internal partial class KerbalsModule : IResourceModule
    {
        /// <summary>One saved flight of a kerbal as this walk resolved it: the time it keeps him
        /// from home.</summary>
        internal struct FlightSpan
        {
            public double StartUT;
            /// <summary>When the flight lets him go: its own end, or what ended the hold (a
            /// recovery, a split, a respawn); +inf for a ship he is still aboard.</summary>
            public double AwayUntilUT;
            /// <summary>The recorded end of the flight itself.</summary>
            public double FlightEndUT;
        }

        /// <summary>Where a kerbal is at one moment, as far as a stand-in is concerned.</summary>
        internal enum CrewWhereabouts
        {
            /// <summary>No saved flight holds him.</summary>
            Free,
            /// <summary>At the Space Center, with a saved flight still ahead: he gets a stand-in.</summary>
            HomeBooked,
            /// <summary>On one of his saved flights, or aboard a real ship with another one ahead.</summary>
            Away,
            /// <summary>His saved flights are over and the ship he is aboard has not appeared.</summary>
            Waiting,
            /// <summary>His saved flights are over and he is aboard his real ship.</summary>
            AboardShip,
            /// <summary>His saved flights are over and he died on them.</summary>
            Lost
        }

        /// <summary>When a stand-in was given and when his part ended. A chain name with no entry
        /// was given by an older build and keeps that build's rule (design 9.4.1 rule 6).</summary>
        internal sealed class StandInMark
        {
            public double GivenUT = double.NaN;
            public double EndedUT = double.NaN;
        }

        /// <summary>Two flights of a kerbal closer than this are one absence: the parts of one
        /// flight can start a moment after the part before them ended.</summary>
        internal const double HomeGapToleranceSeconds = 5.0;

        /// <summary>Test seam for the kerbals aboard a real ship under way. Null in production
        /// (<c>KspStatePatcher.ReadCrewUnderWay</c>).</summary>
        internal static Func<HashSet<string>> CrewUnderWayProviderForTesting;

        /// <summary>Whether a Warp to time jump is still to come (<c>WarpToTimeConsumer</c>, handed in
        /// by the ledger). Null: none.</summary>
        internal Func<bool> WarpPending;

        /// <summary>The kerbals aboard a real ship a rewind or a Re-Fly holds back for a saved flight
        /// that has not reached it at the given time (<c>ParsekScenario.ReadCrewOfHeldShips</c>,
        /// handed in by the ledger). Null: none.</summary>
        internal Func<double, HashSet<string>> CrewOfHeldShips;

        private bool IsWarpPending()
        {
            return WarpPending != null && WarpPending();
        }

        private readonly Dictionary<string, List<FlightSpan>> flightSpans =
            new Dictionary<string, List<FlightSpan>>(StringComparer.Ordinal);

        // Read at most once per walk, and only when somebody's place hangs on it.
        private HashSet<string> crewUnderWay;
        private HashSet<string> crewOfHeldShips;

        // The next check recalculates although no hold ends: a crewed ship has just appeared, or a
        // stand-in waits for a pending warp to end.
        private bool coverRecheckDue;

        private void ClearCoverWalkState()
        {
            flightSpans.Clear();
            crewUnderWay = null;
            crewOfHeldShips = null;
        }

        private void NoteFlightSpan(string name, RecordingMeta meta, bool permanent, double endUT)
        {
            List<FlightSpan> spans;
            if (!flightSpans.TryGetValue(name, out spans))
                flightSpans[name] = spans = new List<FlightSpan>();
            spans.Add(new FlightSpan
            {
                StartUT = meta.StartUT,
                AwayUntilUT = permanent ? double.PositiveInfinity : endUT,
                FlightEndUT = meta.EndUT
            });
        }

        private bool IsAboardShipUnderWay(string kerbalName)
        {
            if (crewUnderWay == null)
                crewUnderWay = (CrewUnderWayProviderForTesting != null
                    ? CrewUnderWayProviderForTesting()
                    : KspStatePatcher.ReadCrewUnderWay()) ?? new HashSet<string>(StringComparer.Ordinal);
            return crewUnderWay.Contains(kerbalName);
        }

        private bool IsAboardHeldShip(string kerbalName)
        {
            if (crewOfHeldShips == null)
                crewOfHeldShips = CrewOfHeldShips?.Invoke(walkClockUT) ?? new HashSet<string>(StringComparer.Ordinal);
            return crewOfHeldShips.Contains(kerbalName);
        }

        /// <summary>
        /// Adds who sits in the held-back ship <paramref name="snapshot"/> until its first saved
        /// use at <paramref name="firstClaimUT"/>; from then on the saved flights say where they
        /// are. A ship on the pad has not left home. Pure.
        /// </summary>
        internal static void AddCrewOfHeldShip(HashSet<string> names, ConfigNode snapshot,
            double firstClaimUT, double nowUT)
        {
            if (snapshot == null || !(nowUT < firstClaimUT) || snapshot.GetValue("sit") == "PRELAUNCH") return;
            List<string> aboard = VesselSnapshotOps.ExtractCrewNamesFromSnapshot(snapshot);
            // A snapshot Parsek took names the owner in a seat his stand-in sits in.
            foreach (KeyValuePair<string, string> seat in StandInSeatRecord.Read(snapshot))
            {
                int at = aboard.IndexOf(seat.Key);
                if (at >= 0) aboard[at] = seat.Value;
            }
            names.UnionWith(aboard);
        }

        /// <summary>
        /// Where a held kerbal is at <paramref name="nowUT"/> (design 9.4.1): at home is every moment
        /// outside his flights while another one is ahead. With no readable clock he counts as away,
        /// so nobody new is given. A real ship that is held back is not there, but he is aboard it:
        /// away, never home. Pure.
        /// </summary>
        internal static CrewWhereabouts JudgeWhereabouts(KerbalReservation hold,
            IReadOnlyList<FlightSpan> spans, double nowUT, Func<bool> aboardShipUnderWay,
            Func<bool> aboardHeldShip = null)
        {
            if (hold == null) return CrewWhereabouts.Free;
            bool known = !double.IsNaN(nowUT);
            double lastEndUT = LastFlightEndUT(spans);
            if (IsLossHoldAt(hold, nowUT) && (!known || double.IsNaN(lastEndUT) || nowUT >= lastEndUT))
                return CrewWhereabouts.Lost;
            if (!known || double.IsNaN(lastEndUT)) return CrewWhereabouts.Away;
            if (nowUT >= lastEndUT)
                return aboardShipUnderWay() ? CrewWhereabouts.AboardShip : CrewWhereabouts.Waiting;

            bool ahead = false;
            for (int i = 0; i < spans.Count; i++)
            {
                if (nowUT < spans[i].StartUT) { ahead = true; continue; }
                if (nowUT < spans[i].AwayUntilUT || GapIsClosed(spans, spans[i].AwayUntilUT, nowUT))
                    return CrewWhereabouts.Away;
            }
            if (!ahead) return CrewWhereabouts.Waiting;
            return aboardShipUnderWay() || (aboardHeldShip != null && aboardHeldShip())
                ? CrewWhereabouts.Away : CrewWhereabouts.HomeBooked;
        }

        private static double LastFlightEndUT(IReadOnlyList<FlightSpan> spans)
        {
            double last = double.NaN;
            for (int i = 0; spans != null && i < spans.Count; i++)
                if (IsFiniteUT(spans[i].FlightEndUT) && !(spans[i].FlightEndUT <= last))
                    last = spans[i].FlightEndUT;
            return last;
        }

        /// <summary>Whether the gap that opened at <paramref name="openUT"/>, before
        /// <paramref name="nowUT"/>, is too short to be a stay at home.</summary>
        private static bool GapIsClosed(IReadOnlyList<FlightSpan> spans, double openUT, double nowUT)
        {
            if (nowUT > openUT + HomeGapToleranceSeconds) return false;
            for (int i = 0; i < spans.Count; i++)
                if (spans[i].StartUT > nowUT && spans[i].StartUT <= openUT + HomeGapToleranceSeconds)
                    return true;
            return false;
        }

        private CrewWhereabouts WhereaboutsOf(string kerbalName)
        {
            KerbalReservation hold;
            if (!reservations.TryGetValue(kerbalName, out hold)
                || !IsHoldInForce(kerbalName, hold, walkClockUT))
                return CrewWhereabouts.Free;
            List<FlightSpan> spans;
            flightSpans.TryGetValue(kerbalName, out spans);
            return JudgeWhereabouts(hold, spans, walkClockUT, () => IsAboardShipUnderWay(kerbalName),
                () => IsAboardHeldShip(kerbalName));
        }

        /// <summary>Whether a saved flight has the kerbal away now, the ships that are there left
        /// out: an old copy of him a rewind brought back is no proof that he is real.</summary>
        private bool IsOnSavedFlight(string kerbalName)
        {
            KerbalReservation hold;
            List<FlightSpan> spans;
            return !double.IsNaN(walkClockUT) && IsReservedNow(kerbalName)
                && reservations.TryGetValue(kerbalName, out hold)
                && flightSpans.TryGetValue(kerbalName, out spans)
                && JudgeWhereabouts(hold, spans, walkClockUT, () => false) == CrewWhereabouts.Away;
        }

        /// <summary>
        /// Whether a chain name covers somebody who is at <paramref name="covered"/> at
        /// <paramref name="nowUT"/>. A stand-in an older build gave (<paramref name="mark"/> null)
        /// covers his kerbal until that one is home, also aboard his real ship. Pure.
        /// </summary>
        internal static bool IsMarkInForce(StandInMark mark, CrewWhereabouts covered, double nowUT)
        {
            if (covered == CrewWhereabouts.Free || covered == CrewWhereabouts.Lost) return false;
            if (mark != null && nowUT > mark.EndedUT) return false;
            if (mark == null || double.IsNaN(mark.GivenUT)) return true;
            return covered != CrewWhereabouts.AboardShip && !(nowUT < mark.GivenUT);
        }

        /// <summary>
        /// Decides who covers the seat of <paramref name="slot"/> at the walk's clock: the owner,
        /// then whoever stands in for him, then whoever stands in for that stand-in, as long as
        /// each is held. <paramref name="mayGive"/>: a kerbal at home with a flight ahead and
        /// nobody in his place gets somebody.
        /// </summary>
        private void ResolveCover(KerbalSlot slot, bool mayGive, bool warpPending)
        {
            var path = new List<string>();
            string covered = slot.OwnerName;
            int active;
            while (true)
            {
                CrewWhereabouts at = WhereaboutsOf(covered);
                if (at == CrewWhereabouts.Free)
                {
                    active = path.Count == 0 ? ActiveOwnerIndex : slot.Chain.IndexOf(covered);
                    break;
                }
                int next = slot.Chain.FindIndex(name => !path.Contains(name) && !HasLeftChain(name)
                    && IsMarkInForce(slot.MarkOf(name), at, walkClockUT));
                if (next < 0 && at == CrewWhereabouts.HomeBooked && mayGive)
                {
                    if (warpPending)
                    {
                        // The day the player ends on decides (design 9.4.1), not one passed on the way.
                        coverRecheckDue = true;
                        ParsekLog.Verbose(Tag, $"Stand-in for '{covered}' waits for the pending warp to end");
                    }
                    else
                    {
                        next = GiveStandIn(slot, covered, path);
                    }
                }
                if (next < 0)
                {
                    active = NoActiveChainOccupant;
                    break;
                }
                covered = slot.Chain[next];
                path.Add(covered);
                if (covered == null)
                {
                    active = next;
                    break;
                }
            }
            slot.CoverPath = path;
            slot.CoverActiveIndex = active;
            EndCovers(slot, path);
        }

        /// <summary>
        /// Gives <paramref name="covered"/> a stand-in from now on: the first of the chain who is at
        /// home, so a rewind meets the same names, else a new one <see cref="ApplyToRoster(IKerbalRosterFacade)"/>
        /// makes. Returns his chain index.
        /// </summary>
        private int GiveStandIn(KerbalSlot slot, string covered, List<string> path)
        {
            int index = slot.Chain.FindIndex(name => name != null && !path.Contains(name) && !HasLeftChain(name)
                && IsAtHome(WhereaboutsOf(name)) && !IsAboardShipUnderWay(name)
                && !IsAboardHeldShip(name));
            if (index < 0)
            {
                index = slot.Chain.Count;
                slot.Chain.Add(null);
                KerbalLoadRepairDiagnostics.RecordChainExtension(slot.OwnerName, index);
                ParsekLog.Verbose(Tag,
                    $"Chain depth {index} needed for slot '{slot.OwnerName}' -- pending generation");
            }
            slot.SetMark(slot.Chain[index], new StandInMark { GivenUT = walkClockUT });
            ParsekLog.Info(Tag,
                $"Stand-in given: '{slot.Chain[index] ?? "<new>"}' for '{covered}' (slot '{slot.OwnerName}') " +
                $"at home and booked, givenUT={FormatClockUT(walkClockUT)}");
            return index;
        }

        private static bool IsAtHome(CrewWhereabouts at)
        {
            return at == CrewWhereabouts.Free || at == CrewWhereabouts.HomeBooked;
        }

        /// <summary>
        /// Dates the end of every stand-in who was given by now and covers nobody any more, so he
        /// does not come back when his kerbal flies again. One who is given only later on the
        /// timeline, or who covers his kerbal again after a rewind, has no end yet.
        /// </summary>
        private void EndCovers(KerbalSlot slot, List<string> path)
        {
            // A ledger that cannot be read names no flights: nobody's part ends on that.
            if (double.IsNaN(walkClockUT) || Ledger.IsHeldUnreadable) return;
            for (int i = slot.Chain.Count - 1; i >= 0; i--)
            {
                string name = slot.Chain[i];
                StandInMark mark = slot.MarkOf(name);
                if (path.Contains(name))
                {
                    if (mark != null) mark.EndedUT = double.NaN;
                    continue;
                }
                if (name == null)
                {
                    // Never made: his kerbal is not at home any more.
                    slot.Chain.RemoveAt(i);
                    slot.SetMark(null, null);
                    continue;
                }
                if (mark != null && (walkClockUT < mark.GivenUT || mark.EndedUT <= walkClockUT)) continue;
                if (mark == null) slot.SetMark(name, mark = new StandInMark());
                mark.EndedUT = walkClockUT;
                ParsekLog.Info(Tag,
                    $"Stand-in part over: '{name}' of slot '{slot.OwnerName}' " +
                    $"(givenUT={FormatClockUT(mark.GivenUT)} endedUT={FormatClockUT(walkClockUT)})");
            }
        }

        /// <summary>
        /// The slots after the reservations are known. <paramref name="mayGet"/> are the held
        /// kerbals who may be covered: a slot is made for one only when he gets somebody.
        /// Returns the slots made.
        /// </summary>
        private int ResolveCovers(HashSet<string> mayGet)
        {
            int created = 0;
            bool warpPending = IsWarpPending();
            foreach (string owner in mayGet)
            {
                if (slots.ContainsKey(owner) || WhereaboutsOf(owner) != CrewWhereabouts.HomeBooked) continue;
                if (warpPending)
                {
                    coverRecheckDue = true;
                    continue;
                }
                var slot = new KerbalSlot { OwnerName = owner, OwnerTrait = FindTraitForKerbal(owner) };
                slots[owner] = slot;
                created++;
                ParsekLog.Verbose(Tag, $"Created slot for '{owner}' (trait={slot.OwnerTrait})");
            }
            foreach (var slot in slots.Values)
            {
                if (slot.OwnerNotOnCrewYet)
                {
                    slot.CoverPath = new List<string>();
                    slot.CoverActiveIndex = NoActiveChainOccupant;
                    continue;
                }
                ResolveCover(slot, mayGet.Contains(slot.OwnerName), warpPending);
            }
            return created;
        }

        /// <summary>
        /// The next instant at which time alone changes who is covered, besides the end of a hold
        /// (<see cref="ComputeNextReleaseUT"/>): a kerbal comes home with another flight ahead, and
        /// the end of the last flight of one who is covered.
        /// </summary>
        private double NextCoverChangeUT()
        {
            double next = double.PositiveInfinity;
            if (double.IsNaN(walkClockUT)) return next;
            foreach (var kvp in flightSpans)
            {
                if (!IsReservedNow(kvp.Key)) continue;
                double lastEndUT = LastFlightEndUT(kvp.Value);
                foreach (FlightSpan span in kvp.Value)
                    if (span.AwayUntilUT > walkClockUT && span.AwayUntilUT < next
                        && JudgeWhereabouts(reservations[kvp.Key], kvp.Value, span.AwayUntilUT, () => false)
                            == CrewWhereabouts.HomeBooked)
                        next = span.AwayUntilUT;
                if (lastEndUT > walkClockUT && lastEndUT < next && IsCovered(kvp.Key))
                    next = lastEndUT;
            }
            return next;
        }

        /// <summary>Whether somebody stands in for the kerbal now, himself held or not.</summary>
        private bool IsCovered(string kerbalName)
        {
            foreach (var slot in slots.Values)
            {
                if (slot.CoverPath == null) continue;
                int at = string.Equals(slot.OwnerName, kerbalName, StringComparison.Ordinal)
                    ? -1 : slot.CoverPath.IndexOf(kerbalName);
                if ((at >= 0 || slot.OwnerName == kerbalName) && at + 1 < slot.CoverPath.Count) return true;
            }
            return false;
        }

        /// <summary>
        /// A ship carrying <paramref name="kerbalName"/> is about to appear. True when his stand-in
        /// stays all the same: he has another saved flight ahead, or an older build gave the
        /// stand-in. The seats are judged again once the ship is there.
        /// </summary>
        internal bool KeepsStandInWhenShipAppears(string kerbalName)
        {
            KerbalSlot slot;
            if (string.IsNullOrEmpty(kerbalName) || !IsCovered(kerbalName)) return false;
            coverRecheckDue = true;
            if (!slots.TryGetValue(kerbalName, out slot) || slot.CoverPath == null || slot.CoverPath.Count == 0)
                return false;
            StandInMark mark = slot.MarkOf(slot.CoverPath[0]);
            if (mark == null || double.IsNaN(mark.GivenUT)) return true;
            List<FlightSpan> spans;
            if (!flightSpans.TryGetValue(kerbalName, out spans)) return false;
            double nowUT = ReadLiveClockUT();
            return !double.IsNaN(nowUT) && nowUT < LastFlightEndUT(spans);
        }

        /// <summary>Whether a check must recalculate the seats now (<see cref="coverRecheckDue"/>).
        /// Not while a warp to a date is pending: its end recalculates.</summary>
        internal bool IsCoverRecheckDue()
        {
            return coverRecheckDue && !IsWarpPending();
        }

        internal void ClearCoverRecheck()
        {
            coverRecheckDue = false;
        }

        /// <summary>
        /// Whom the chain member at <paramref name="chainIndex"/> replaces: the kerbal before him on
        /// the path this walk resolved, else (no walk has run yet) the one before him in the chain.
        /// </summary>
        private static string CoveredBy(KerbalSlot slot, int chainIndex)
        {
            int at = slot.CoverPath != null ? slot.CoverPath.IndexOf(slot.Chain[chainIndex]) : -1;
            if (at == 0 || chainIndex == 0) return slot.OwnerName;
            return at > 0 ? slot.CoverPath[at - 1] : slot.Chain[chainIndex - 1];
        }

        /// <summary>The slots as they stand, for a load that keeps them (a Re-Fly start and its
        /// discard: the rewind point's save does not know who was given since).</summary>
        internal List<KerbalSlot> CaptureSlots()
        {
            return new List<KerbalSlot>(slots.Values);
        }

        internal void RestoreSlots(List<KerbalSlot> captured)
        {
            if (captured == null) return;
            slots.Clear();
            foreach (KerbalSlot slot in captured)
                slots[slot.OwnerName] = slot;
            ParsekLog.Info(Tag,
                $"Kept {slots.Count.ToString(CultureInfo.InvariantCulture)} kerbal slot(s) from memory over the loaded save's");
        }
    }
}
