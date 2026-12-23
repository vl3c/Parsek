using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Pure decision for the kerbal-death reputation penalty row (design
    /// docs/parsek-rewind-to-separation-design.md section 7.16).
    ///
    /// <para>
    /// Stock charges reputation once per KILLED KERBAL (decompiled KSP 1.12.5
    /// <c>Reputation.OnCrewKilled</c>, reason <c>TransactionReasons.VesselLoss</c>), and
    /// <c>GameStateRecorder.OnReputationChanged</c> captures each hit as a
    /// recording-scoped <see cref="GameStateEventType.ReputationChanged"/> event. Hits
    /// within the store's 0.1 s resource window are one event holding their sum (one
    /// explosion kills everybody aboard at once); kerbals who die further apart leave one
    /// event each. This class turns "the recording's crew end states + the recording's
    /// captured reputation events" into "emit one
    /// <see cref="GameActionType.ReputationPenalty"/> row per captured loss, of this
    /// magnitude, at this UT - or emit nothing, for this named reason".
    /// </para>
    ///
    /// <para>
    /// THE MAGNITUDE IS NEVER FABRICATED. It is only ever the magnitude stock already
    /// took off the pool (<c>valueBefore - valueAfter</c>), which is why
    /// <c>ReputationModule.ProcessRepPenalty</c> treats this source as PRE-CURVED. A
    /// recording with dead crew but no captured event (an injected fixture, a
    /// suppressed event, a sub-threshold penalty) yields NO row: a synthesized -10
    /// would be a guess at a number the curve makes install-state-dependent.
    /// </para>
    ///
    /// Pure - no KSP state access, no logging. The caller logs.
    /// </summary>
    internal static class KerbalDeathRepPenalty
    {
        /// <summary>
        /// The <see cref="GameStateEvent.key"/> a crew-death reputation hit carries.
        /// It is <c>TransactionReasons.VesselLoss.ToString()</c>: stock has no
        /// "CrewKilled" transaction reason at all (the only such symbol in
        /// Assembly-CSharp is <c>GameEvents.onCrewKilled</c>), and both CL-1-pod-impact
        /// flights measured <c>Added -9.999828 (-10) reputation: 'VesselLoss'</c>.
        /// <c>PostWalkActionReconciler</c> maps the row back to this same key.
        /// </summary>
        internal const string VesselLossEventKey = "VesselLoss";

        /// <summary>
        /// The <see cref="GameStateEvent.detail"/> field that counts the hits one VesselLoss
        /// event holds. Written only when the store merges a second hit into the event, so an
        /// absent field reads as one hit (every event an older build captured included).
        /// </summary>
        internal const string HitCountDetailField = "hits";

        /// <summary>
        /// The <see cref="GameStateEvent.detail"/> field that names the kerbals a VesselLoss
        /// event was charged for, separated by <see cref="KilledCrewSeparator"/>. The event's tag
        /// is the recording that was being FLOWN; the name is what finds the ship he died on.
        /// Absent on events an older build captured.
        /// </summary>
        internal const string KilledCrewDetailField = "crew";

        internal const char KilledCrewSeparator = '|';

        /// <summary>Reason text when the recording carries no <see cref="KerbalEndState.Dead"/> crew.</summary>
        internal const string ReasonNoDeadCrew = "no dead crew";

        /// <summary>Reason text when dead crew exist but no captured VesselLoss event does.</summary>
        internal const string ReasonNoVesselLossEvent = "no captured VesselLoss event";

        /// <summary>One captured loss a row is filed for.</summary>
        internal struct Loss
        {
            /// <summary>Positive applied magnitude, i.e. <c>valueBefore - valueAfter</c>.</summary>
            public float Magnitude;

            public double UT;

            /// <summary>The event's capture order (<see cref="CaptureSequence"/>), carried
            /// onto the row so it keeps the time stock applied the loss, not the merge's.</summary>
            public long CaptureSequence;
        }

        /// <summary>
        /// Outcome of <see cref="Decide"/>. <see cref="Emit"/> false means no row;
        /// <see cref="Reason"/> then names why, for the caller's one Info line.
        /// </summary>
        internal struct Decision
        {
            /// <summary>True when the caller must emit one ReputationPenalty row per entry of
            /// <see cref="Losses"/>.</summary>
            public bool Emit;

            /// <summary>The captured losses to file, in time order. Null when
            /// <see cref="Emit"/> is false.</summary>
            public List<Loss> Losses;

            /// <summary>How many crew members ended <see cref="KerbalEndState.Dead"/>.</summary>
            public int DeadCount;

            /// <summary>
            /// How many recording-scoped VesselLoss candidates were found. More than
            /// <see cref="Losses"/> holds means some were left out: the ones nearest the death
            /// reference UT already account for every dead kerbal.
            /// </summary>
            public int CandidateCount;

            /// <summary>Named refusal reason, or null when <see cref="Emit"/> is true.</summary>
            public string Reason;
        }

        /// <summary>True iff <paramref name="evt"/> is a reputation loss keyed
        /// <see cref="VesselLossEventKey"/>, whatever its tag.</summary>
        internal static bool IsVesselLoss(GameStateEvent evt)
        {
            return evt.eventType == GameStateEventType.ReputationChanged
                && string.Equals(evt.key, VesselLossEventKey, StringComparison.Ordinal)
                && (evt.valueBefore - evt.valueAfter) > 0.0;
        }

        /// <summary>How many of stock's per-kerbal hits a VesselLoss event holds, at least 1.</summary>
        internal static int HitCount(GameStateEvent evt)
        {
            int hits;
            return int.TryParse(GameStateEventDisplay.ExtractDetailField(evt.detail, HitCountDetailField),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out hits) && hits > 1
                ? hits : 1;
        }

        /// <summary>The detail text of a VesselLoss event once the store merged
        /// <paramref name="incoming"/>'s hit into <paramref name="existing"/>. It names kerbals only
        /// while every hit in it does: a hit nobody is known for may be another ship's.</summary>
        internal static string DetailWithOneMoreHit(GameStateEvent existing, GameStateEvent incoming)
        {
            string hits = HitCountDetailField + "="
                + (HitCount(existing) + 1).ToString(CultureInfo.InvariantCulture);
            var names = new List<string>(KilledCrew(existing));
            string[] more = KilledCrew(incoming);
            if (names.Count == 0 || more.Length == 0) return hits;
            foreach (string name in more)
            {
                if (!names.Contains(name)) names.Add(name);
            }
            return hits + ";" + KilledCrewDetailField + "="
                + string.Join(KilledCrewSeparator.ToString(), names.ToArray());
        }

        /// <summary>The detail text of one captured hit: the kerbal stock charged it for, or null
        /// when he is not known or his name would break the field.</summary>
        internal static string DetailForKilledKerbal(string kerbalName)
        {
            return string.IsNullOrEmpty(kerbalName)
                    || kerbalName.IndexOfAny(new[] { ';', KilledCrewSeparator }) >= 0
                ? null
                : KilledCrewDetailField + "=" + kerbalName;
        }

        /// <summary>The kerbals a VesselLoss event names, empty when it names none.</summary>
        internal static string[] KilledCrew(GameStateEvent evt)
        {
            string names = GameStateEventDisplay.ExtractDetailField(evt.detail, KilledCrewDetailField);
            return string.IsNullOrEmpty(names)
                ? new string[0]
                : names.Split(new[] { KilledCrewSeparator }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>
        /// How many dead kerbals the losses taken so far account for once this one is taken. A loss
        /// that names its kerbals counts those not counted yet, not its hits: stock reports a kerbal
        /// twice when it removes his ship on rails (decompiled KSP 1.12.5 <c>Vessel.CheckKill</c>:
        /// <c>MurderCrew</c>, then <c>Die</c>, which murders the crew again) and charges both. One
        /// that names nobody counts its hits. A loss names kerbals only while every hit in it does
        /// (<see cref="DetailWithOneMoreHit"/>).
        /// </summary>
        private static int CountNewlyAccounted(GameStateEvent evt, HashSet<string> accountedNames)
        {
            string[] killed = KilledCrew(evt);
            if (killed.Length == 0) return HitCount(evt);
            int added = 0;
            for (int i = 0; i < killed.Length; i++)
            {
                if (accountedNames.Add(killed[i])) added++;
            }
            return added;
        }

        /// <summary>
        /// How far a recording's recorded end may lie from a captured loss that is its own, in
        /// seconds of game time. Stock kills the crew and removes the ship in one call
        /// (decompiled KSP 1.12.5 <c>Vessel.CheckKill</c>: <c>MurderCrew</c>, then <c>Die</c>), and
        /// the background recorder closes the recording in that call, so under warp the two times
        /// are equal whatever one frame spans. Only a crash in physics spreads them: the crewed
        /// part can break some frames before the last part of the ship. A kerbal needs far longer
        /// than this to respawn and die again.
        /// </summary>
        internal const double DeathToEndToleranceSeconds = 5.0;

        /// <summary>One recording of the committing flight, as <see cref="FindShipOfTheDead"/>
        /// reads it.</summary>
        internal struct ShipCrewDeaths
        {
            public string RecordingId;
            public double StartUT;

            /// <summary>Where its recorded part ends, not the end of a predicted fall: a ship stock
            /// removes in the air keeps a tail that runs on past its crew's death.</summary>
            public double RecordedEndUT;

            public ICollection<string> DeadCrew;

            /// <summary>An earlier commit filed its crew: its deaths are paired already.</summary>
            public bool FiledBefore;
        }

        /// <summary>
        /// The recording a captured loss belongs to when it is not the one its tag names: the ship
        /// every kerbal the loss names died on, new in this commit, whose recorded part ends when
        /// stock charged the loss (<see cref="DeathToEndToleranceSeconds"/>); of several (attempts
        /// that ended close together) the nearest. Null leaves the tag: no name, the tagged
        /// recording lost one of the named kerbals itself, the named kerbals died on more than one
        /// ship (one row cannot be given back for only one of them), or no new recording of the
        /// flight lost them then (a ship outside it, a later death of a kerbal who died on a
        /// committed one).
        /// </summary>
        internal static string FindShipOfTheDead(GameStateEvent evt, IReadOnlyList<ShipCrewDeaths> ships)
        {
            string[] killed = KilledCrew(evt);
            if (killed.Length == 0 || ships == null || !IsVesselLoss(evt)) return null;
            string owner = null;
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < ships.Count; i++)
            {
                ShipCrewDeaths ship = ships[i];
                int lost = 0;
                for (int k = 0; k < killed.Length; k++)
                {
                    if (ship.DeadCrew != null && ship.DeadCrew.Contains(killed[k])) lost++;
                }
                if (lost == 0) continue;
                if (string.Equals(ship.RecordingId, evt.recordingId, StringComparison.Ordinal))
                    return null;
                if (lost < killed.Length || ship.FiledBefore || ship.StartUT > evt.ut) continue;
                double distance = Math.Abs(ship.RecordedEndUT - evt.ut);
                if (distance <= DeathToEndToleranceSeconds && distance < nearest)
                {
                    nearest = distance;
                    owner = ship.RecordingId;
                }
            }
            return owner;
        }

        /// <summary>
        /// Counts crew members whose end state is <see cref="KerbalEndState.Dead"/>.
        /// A null list counts zero.
        /// </summary>
        internal static int CountDeadCrew(IReadOnlyList<KerbalEndState> crewEndStates)
        {
            if (crewEndStates == null) return 0;
            int dead = 0;
            for (int i = 0; i < crewEndStates.Count; i++)
            {
                if (crewEndStates[i] == KerbalEndState.Dead)
                    dead++;
            }
            return dead;
        }

        /// <summary>
        /// True iff <paramref name="evt"/> is a reputation LOSS keyed
        /// <see cref="VesselLossEventKey"/> and tagged to <paramref name="recordingId"/>.
        ///
        /// <para>
        /// The tag must match EXACTLY and both sides must be non-empty. An untagged
        /// VesselLoss event is a career-level capture with no owning flight, and
        /// attributing one to a recording would let an unrelated loss pay for this
        /// recording's death. A non-loss (zero or positive) delta under the same key is
        /// not a penalty and is skipped rather than emitted as a negative magnitude.
        /// </para>
        /// </summary>
        internal static bool IsRecordingScopedVesselLoss(GameStateEvent evt, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return false;
            if (!string.Equals(evt.recordingId ?? "", recordingId, StringComparison.Ordinal)) return false;
            return IsVesselLoss(evt);
        }

        /// <summary>
        /// Decides which kerbal-death reputation penalty rows
        /// <paramref name="recordingId"/> gets: one per captured loss.
        ///
        /// <para>
        /// NO LOSS PAST THE LAST DEAD KERBAL. An event is tagged with the recording that was
        /// ACTIVE when it fired; the commit moves one whose named kerbals all died on another new
        /// ship of the flight to that ship (<see cref="FindShipOfTheDead"/>), but one that names
        /// nobody (an older build's) or kerbals of several ships can still be another ship's. The
        /// losses are taken nearest
        /// <paramref name="deathReferenceUT"/> first - the recording's end - ties going to the
        /// earlier entry in <paramref name="events"/>, until they
        /// account for every dead kerbal (<see cref="CountNewlyAccounted"/>: by the names they
        /// carry, by their hits when they carry none). So one event holding both
        /// deaths of a two-kerbal ship leaves no room for another ship's earlier loss.
        /// </para>
        /// </summary>
        /// <param name="crewEndStates">End states of the recording's crew.</param>
        /// <param name="events">Any event list; only recording-scoped VesselLoss rows are read.</param>
        /// <param name="recordingId">The recording the row would be scoped to.</param>
        /// <param name="deathReferenceUT">The recording's end UT - where a death lands.</param>
        internal static Decision Decide(
            IReadOnlyList<KerbalEndState> crewEndStates,
            IReadOnlyList<GameStateEvent> events,
            string recordingId,
            double deathReferenceUT)
        {
            var decision = new Decision();
            decision.DeadCount = CountDeadCrew(crewEndStates);

            if (decision.DeadCount == 0)
            {
                decision.Reason = ReasonNoDeadCrew;
                return decision;
            }

            var candidates = new List<int>();
            int eventCount = events == null ? 0 : events.Count;
            for (int i = 0; i < eventCount; i++)
            {
                if (IsRecordingScopedVesselLoss(events[i], recordingId))
                    candidates.Add(i);
            }

            decision.CandidateCount = candidates.Count;
            if (candidates.Count == 0)
            {
                decision.Reason = ReasonNoVesselLossEvent;
                return decision;
            }

            candidates.Sort((a, b) =>
            {
                int c = Math.Abs(events[a].ut - deathReferenceUT)
                    .CompareTo(Math.Abs(events[b].ut - deathReferenceUT));
                return c != 0 ? c : a.CompareTo(b);
            });
            int taken = 0;
            var accountedNames = new HashSet<string>(StringComparer.Ordinal);
            for (int accounted = 0; taken < candidates.Count && accounted < decision.DeadCount; taken++)
                accounted += CountNewlyAccounted(events[candidates[taken]], accountedNames);
            candidates.RemoveRange(taken, candidates.Count - taken);
            candidates.Sort((a, b) =>
            {
                int c = events[a].ut.CompareTo(events[b].ut);
                return c != 0 ? c : a.CompareTo(b);
            });

            decision.Emit = true;
            decision.Losses = new List<Loss>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                var evt = events[candidates[i]];
                decision.Losses.Add(new Loss
                {
                    Magnitude = (float)(evt.valueBefore - evt.valueAfter),
                    UT = evt.ut,
                    CaptureSequence = Parsek.CaptureSequence.FromEvent(evt.captureSequence)
                });
            }
            return decision;
        }
    }
}
