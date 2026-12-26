using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek.Reaim
{
    /// <summary>What a turned arrival's later pieces would be used for (W1 step D, todo
    /// REAIM-LATER-PIECE-TURN).</summary>
    internal enum LaterPieceUse
    {
        /// <summary>No later piece of the transfer member's vessel line.</summary>
        None = 0,
        /// <summary>The line ends Landed or Splashed on the target: the pieces of the same landing
        /// flight (a deorbit row, an atmosphere row, a surface row); or it ends in orbit there after an air
        /// pass (<see cref="OrbitArrivalTurn.LineEndsInOrbitAfterAirPass"/>). The landing turn's clock waits
        /// psi / 360 of a target day, so body-fixed data needs no turn; only inertial data does.</summary>
        Landing = 1,
        /// <summary>The line stays in orbit at the target: a ship parked there and flown again
        /// (a switch back to it). No clock wait, so body-fixed data turns by psi too.</summary>
        ParkedRefly = 2,
        /// <summary>The launch end's own set (<see cref="ReaimMissionPlan.LaunchPieces"/>,
        /// <see cref="OrbitDepartureTurn.IdentifyLaunchPieces"/>): every other recording of the unit
        /// with orbits about the launch planet. They turn by the departure's psiD, and the clock
        /// launches psiD / 360 of a launch-planet day early, so body-fixed data needs no turn.</summary>
        Launch = 3,
    }

    /// <summary>
    /// One step forward along the transfer member's vessel line: the id of the next leg of the
    /// SAME vessel (a sequence link, or the vessel's own switch continuation), or null where the
    /// line ends or a fence stops it (<paramref name="fence"/> names it: a separation that leaves
    /// another controlled vessel, a dock, an undock, an EVA). The builder supplies it from the
    /// tree's mission structure.
    /// </summary>
    internal delegate string LaterPieceForwardStep(string legId, out string fence);

    /// <summary>
    /// The later pieces of a re-aim unit's vessel line at the target, or its launch pieces
    /// (<see cref="LaterPieceUse.Launch"/>), identified once per unit build from stored data (<see cref="OrbitArrivalTurn.IdentifyLaterPieces"/>), and whether the
    /// switch of their use is on. Immutable; runtime only (never persisted, not in the window
    /// digest: with the switch off it moves no clock and no solve).
    /// </summary>
    internal sealed class LaterPieceSet
    {
        internal static readonly LaterPieceSet None = new LaterPieceSet(
            LaterPieceUse.None, null, null, null, null, null, null, null, null, double.NaN, false, null);

        internal LaterPieceSet(LaterPieceUse use, int[] lineIndices, string[] acceptedIds, int[] acceptedIndices,
            string[] turnedIds, int[] turnedIndices, Recording[] turnedRecordings, string decline,
            string declinedPieceId, double targetRotationPeriodSeconds, bool switchOn, ulong[] turnedDigests)
        {
            TurnedRecordings = turnedRecordings ?? Array.Empty<Recording>();
            Use = use;
            LineIndices = lineIndices ?? Array.Empty<int>();
            AcceptedIds = acceptedIds ?? Array.Empty<string>();
            AcceptedIndices = acceptedIndices ?? Array.Empty<int>();
            TurnedIds = turnedIds ?? Array.Empty<string>();
            TurnedIndices = turnedIndices ?? Array.Empty<int>();
            Decline = decline;
            DeclinedPieceId = declinedPieceId;
            TargetRotationPeriodSeconds = targetRotationPeriodSeconds;
            SwitchOn = switchOn;
            TurnedDigests = turnedDigests;
        }

        internal LaterPieceUse Use { get; }

        /// <summary>Every candidate piece of the line (committed indices, start order), accepted
        /// or not.</summary>
        internal int[] LineIndices { get; }

        /// <summary>Every accepted piece (committed ids / indices, in start order).</summary>
        internal string[] AcceptedIds { get; }
        internal int[] AcceptedIndices { get; }

        /// <summary>The accepted pieces whose surface a turned window changes: every piece of a
        /// parked-ship re-fly, and the pieces of a landing that hold inertial data at the target.
        /// A body-fixed landing piece rides the held clock unchanged and is not listed.</summary>
        internal string[] TurnedIds { get; }
        internal int[] TurnedIndices { get; }

        /// <summary>The turned pieces' recordings (same order as <see cref="TurnedIds"/>), so a
        /// reader holding only an id (the map orbit path) turns the same piece.</summary>
        internal Recording[] TurnedRecordings { get; }

        /// <summary>Null when the whole line was accepted, else the first failing test of the
        /// first failing piece (the chain is turned whole or not at all).</summary>
        internal string Decline { get; }
        internal string DeclinedPieceId { get; }

        /// <summary>The sidereal day of the body the pieces turn about (a landing's hold period, a
        /// launch's advance period).</summary>
        internal double TargetRotationPeriodSeconds { get; }

        /// <summary>True when the use's switch is on AND the unit's turn takes the pieces (the
        /// arrival turn of the use is eligible with them). Only then is any piece substituted.</summary>
        internal bool SwitchOn { get; }

        /// <summary>The window-cache digest of each turned piece (same order as
        /// <see cref="TurnedIds"/>); null unless <see cref="SwitchOn"/>.</summary>
        internal ulong[] TurnedDigests { get; }

        internal bool Accepted => Use != LaterPieceUse.None && Decline == null;

        /// <summary>True when <paramref name="recordingId"/> is a turned piece substituted on this
        /// unit (switch on), with its cache digest.</summary>
        internal bool TryGetSubstitutedPiece(string recordingId, out ulong digest)
            => TryGetSubstitutedPiece(recordingId, out digest, out Recording _);

        /// <summary><see cref="TryGetSubstitutedPiece(string, out ulong)"/>, also handing out the
        /// piece's recording.</summary>
        internal bool TryGetSubstitutedPiece(string recordingId, out ulong digest, out Recording piece)
        {
            digest = 0UL;
            piece = null;
            if (!SwitchOn || recordingId == null || TurnedDigests == null)
                return false;
            for (int k = 0; k < TurnedIds.Length; k++)
            {
                if (string.Equals(TurnedIds[k], recordingId, StringComparison.Ordinal))
                {
                    digest = k < TurnedDigests.Length ? TurnedDigests[k] : 0UL;
                    piece = k < TurnedRecordings.Length ? TurnedRecordings[k] : null;
                    return true;
                }
            }
            return false;
        }

        /// <summary>The turned pieces of this set that <paramref name="keep"/> accepts; <see cref="None"/> for none.
        /// Pure.</summary>
        internal LaterPieceSet Where(Func<Recording, bool> keep)
        {
            var kept = new List<int>();
            for (int k = 0; k < TurnedRecordings.Length; k++)
                if (keep(TurnedRecordings[k]))
                    kept.Add(k);
            if (kept.Count == 0)
                return None;
            string[] ids = kept.ConvertAll(k => TurnedIds[k]).ToArray();
            int[] indices = kept.ConvertAll(k => TurnedIndices[k]).ToArray();
            return new LaterPieceSet(Use, indices, ids, indices, ids, indices, kept.ConvertAll(k => TurnedRecordings[k]).ToArray(),
                Decline, DeclinedPieceId, TargetRotationPeriodSeconds, SwitchOn,
                TurnedDigests == null ? null : kept.ConvertAll(k => TurnedDigests[k]).ToArray());
        }

        internal LaterPieceSet WithSwitch(bool switchOn, ulong[] turnedDigests)
            => new LaterPieceSet(Use, LineIndices, AcceptedIds, AcceptedIndices, TurnedIds, TurnedIndices,
                TurnedRecordings, Decline,
                DeclinedPieceId, TargetRotationPeriodSeconds, switchOn, switchOn ? turnedDigests : null);
    }

    /// <summary>
    /// W1 step D, the later-piece turn (todo REAIM-LATER-PIECE-TURN, chain-pieces proposal
    /// section 4 with the landing difference of the landings design note section 6). A ship's
    /// flight at the target can be stored as several recordings of the same vessel line (version
    /// 4 rows: a deorbit, an atmosphere and a surface row; or a parked ship flown again after a
    /// switch back). The arrival turn reaches only the transfer member, so a later piece holding
    /// inertial data at the target would replay unturned against the turned arrival. This file
    /// identifies those pieces (stored data only, once per unit build) and turns one piece for one
    /// window by the transfer's psi (a launch piece by its psiD): inertial data (target orbit segments, predicted ones included,
    /// section checkpoints, the terminal orbit LAN) gets LAN + psi; body-fixed data turns by
    /// <c>psi - 360 * (W' - W) / T_rot</c>, which is 0 mod 360 for a landing (its clock waits the
    /// turn) and psi for a parked-ship re-fly (no wait). Each use has its own
    /// switch. Pure.
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        // ---- the two switches (a use that is off plays as before) ----

        /// <summary>W1 step E2: landing pieces with a target conic (a deorbit row, a coast or a
        /// short park before the descent) turn with the landing. On: the turned conics meet the
        /// recorded body-fixed samples at the held clock (<c>LaterPieceTurnTests</c>, recorded
        /// fixture <c>moho2-landing-stock</c>).</summary>
        internal const bool LandingPieceSwitch = true;

        /// <summary>A ship parked at the target and flown again (owner ruling Q5: built, off
        /// until a recorded flight needs it). Recordings of orbits alone turn without it
        /// (<see cref="IsPieceSwitchOn(LaterPieceSet)"/>).</summary>
        internal const bool ParkedReflyPieceSwitch = false;

        /// <summary>Test-only: turns the landing piece switch on.</summary>
        internal static bool LandingPieceSwitchOnForTesting;

        /// <summary>Test-only: turns the landing piece switch off (the shipped switch is on); wins
        /// over <see cref="LandingPieceSwitchOnForTesting"/>.</summary>
        internal static bool LandingPieceSwitchOffForTesting;

        /// <summary>Test-only: turns the parked-ship re-fly piece switch on.</summary>
        internal static bool ParkedReflyPieceSwitchOnForTesting;

        /// <summary>The switch of an ARRIVAL piece use. Launch pieces carry the departure's own switch
        /// (<c>OrbitDepartureTurn.IsSwitchOn</c>) on their set.</summary>
        internal static bool IsPieceSwitchOn(LaterPieceUse use)
        {
            switch (use)
            {
                case LaterPieceUse.Landing:
                    return !LandingPieceSwitchOffForTesting && (LandingPieceSwitch || LandingPieceSwitchOnForTesting);
                case LaterPieceUse.ParkedRefly: return ParkedReflyPieceSwitch || ParkedReflyPieceSwitchOnForTesting;
                default: return false;
            }
        }

        /// <summary>
        /// The switch of an arrival set. A ship that stays in orbit and whose later recordings hold orbits alone turns
        /// whatever <see cref="ParkedReflyPieceSwitch"/> says: that switch waits for a recorded flight to show how turned
        /// samples look, and there are none. The last orbit of a flight that burned round the Sun is such a recording.
        /// Pure.
        /// </summary>
        internal static bool IsPieceSwitchOn(LaterPieceSet set)
            => set != null && (IsPieceSwitchOn(set.Use)
                || (set.Use == LaterPieceUse.ParkedRefly && set.Accepted
                    && Array.TrueForAll(set.TurnedRecordings, HoldsOrbitsAlone)));

        /// <summary>True when <paramref name="r"/> has no sample of its own: every section is an orbit on rails. Pure.</summary>
        internal static bool HoldsOrbitsAlone(Recording r)
            => r != null && r.OrbitSegments != null && r.OrbitSegments.Count > 0
                && (r.Points == null || r.Points.Count == 0)
                && (r.TrackSections == null
                    || r.TrackSections.TrueForAll(s => s.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                        && (s.frames == null || s.frames.Count == 0)));

        internal static string PieceUseToken(LaterPieceUse use)
            => use == LaterPieceUse.Landing ? "landing" : use == LaterPieceUse.ParkedRefly ? "parked-refly"
                : use == LaterPieceUse.Launch ? "launch" : "none";

        /// <summary>True when the unit's clock moves by the use's own turn (a landing waits it at the
        /// SOI edge, a launch leaves it early), so the planet carries body-fixed data. Pure.</summary>
        internal static bool ClockCarriesTurn(LaterPieceUse use)
            => use == LaterPieceUse.Landing || use == LaterPieceUse.Launch;

        // ---- piece decline reasons (IdentifyLaterPieces, fixed order per piece) ----
        /// <summary>The orbit turn's reason, with the re-fly switch on, when the only thing of
        /// the unit at the target is a same-line piece that failed identification.</summary>
        internal const string ReasonPieceNotTurnable = "piece-not-turnable";
        internal const string ReasonPieceNotLater = "piece-not-later";
        internal const string ReasonPieceUnlinked = "piece-unlinked";
        internal const string ReasonPieceFence = "piece-fence";
        /// <summary>A piece holds an unrecorded coast (a hole between two in-space sections with
        /// nothing recorded in it), which playback bridges with a conic from the recorded samples. A
        /// substituted piece does not carry that bridge (a chord across the hole), and a body-fixed
        /// piece would draw it unturned while the clock's wait moves the samples at both ends.</summary>
        internal const string ReasonPieceCoastHole = "piece-coast-hole";

        /// <summary>A body-fixed turn closer to 0 than this (degrees) is 0: the landing's
        /// <c>W' - W</c> is the turn's own wait up to floating-point noise.</summary>
        internal const double BodyFixedTurnZeroEpsilonDeg = 1e-6;

        internal struct LaterPieceInputs
        {
            public string TargetBody;
            public double RecordedArrivalUT;
            public Recording TransferMember;
            public IReadOnlyList<Recording> Committed;
            public IReadOnlyList<int> MemberIndices;
            public LaterPieceForwardStep Forward;
            public Func<string, string> ReferenceBodyOf;
            public double TargetRotationPeriodSeconds;
        }

        /// <summary>
        /// True when <paramref name="piece"/> can be a leg of <paramref name="tm"/>'s vessel: not an
        /// EVA kerbal, and the same launch (both guids known and equal; else the same in-tree
        /// launch: same pid with guids not conclusively different; else, with no guid on either
        /// side, the same chain). Never a bare pid match across launches. Pure.
        /// </summary>
        internal static bool IsSameVesselLine(Recording tm, Recording piece)
        {
            if (tm == null || piece == null || !string.IsNullOrEmpty(piece.EvaCrewName))
                return false;
            string gt = VesselLaunchIdentity.NormalizeGuid(tm.RecordedVesselGuid);
            string gp = VesselLaunchIdentity.NormalizeGuid(piece.RecordedVesselGuid);
            if (gt != null && gp != null)
                return string.Equals(gt, gp, StringComparison.OrdinalIgnoreCase);
            if (VesselLaunchIdentity.RecordingsShareLaunch(tm, piece))
                return true;
            return gt == null && gp == null && !string.IsNullOrEmpty(tm.ChainId)
                && string.Equals(tm.ChainId, piece.ChainId, StringComparison.Ordinal)
                && tm.ChainBranch == piece.ChainBranch;
        }

        /// <summary>
        /// The later pieces of the transfer member's vessel line (chain-pieces proposal 4.1 with the
        /// landing difference). Candidates are the unit's members other than the transfer member on
        /// the same vessel line (<see cref="IsSameVesselLine"/>) with data after the recorded
        /// arrival; none gives <see cref="LaterPieceSet.None"/>. The use is
        /// <see cref="LaterPieceUse.Landing"/> when the line ends Landed or Splashed on the target or in
        /// orbit there after an air pass (<see cref="LineIsTimedToTheGround"/>),
        /// else <see cref="LaterPieceUse.ParkedRefly"/>. Every candidate, in start order, must pass
        /// (the first failure declines the whole line, its reason and piece named): later (starts
        /// no earlier than 1 s before the transfer member ends); reached from the transfer member
        /// forward along the line with no fence (<see cref="LaterPieceForwardStep"/>); no data on a
        /// moon of the target; no data off the destination system; no Relative section after the
        /// arrival; no unrecorded coast; for a parked-ship re-fly, no Landed / Splashed or other non-orbit ending and no
        /// atmosphere, surface or approach section; for a landing, no ground-ending predicted tail
        /// (the playback turns that one with the planet already). Pure.
        /// </summary>
        internal static LaterPieceSet IdentifyLaterPieces(in LaterPieceInputs i)
        {
            Recording tm = i.TransferMember;
            string target = i.TargetBody;
            if (tm == null || string.IsNullOrEmpty(target) || i.Committed == null || i.MemberIndices == null)
                return LaterPieceSet.None;
            double arr = i.RecordedArrivalUT;
            var candidates = new List<int>();
            for (int m = 0; m < i.MemberIndices.Count; m++)
            {
                int idx = i.MemberIndices[m];
                if (idx < 0 || idx >= i.Committed.Count)
                    continue;
                Recording r = i.Committed[idx];
                if (r == null || ReferenceEquals(r, tm) || candidates.Contains(idx) || !IsSameVesselLine(tm, r))
                    continue;
                if (LastDataUT(r) > arr)
                    candidates.Add(idx);
            }
            if (candidates.Count == 0)
                return LaterPieceSet.None;
            IReadOnlyList<Recording> committed = i.Committed;
            candidates.Sort((a, b) =>
            {
                int c = committed[a].StartUT.CompareTo(committed[b].StartUT);
                return c != 0 ? c : string.CompareOrdinal(committed[a].RecordingId, committed[b].RecordingId);
            });
            var candidateRecs = new List<Recording>(candidates.Count);
            for (int k = 0; k < candidates.Count; k++)
                candidateRecs.Add(committed[candidates[k]]);
            LaterPieceUse use = LineIsTimedToTheGround(tm, candidateRecs, target, arr)
                ? LaterPieceUse.Landing : LaterPieceUse.ParkedRefly;

            HashSet<string> reached = WalkLineForward(tm.RecordingId, i.Forward, committed.Count, out string fence);
            var acceptedIds = new List<string>();
            var acceptedIdx = new List<int>();
            var turnedIds = new List<string>();
            var turnedIdx = new List<int>();
            var turnedRecs = new List<Recording>();
            for (int k = 0; k < candidates.Count; k++)
            {
                Recording p = candidateRecs[k];
                string reason = PieceDecline(p, tm, use, reached, fence, target, arr, i.ReferenceBodyOf);
                if (reason != null)
                    return new LaterPieceSet(use, candidates.ToArray(), null, null, null, null, null, reason, p.RecordingId,
                        i.TargetRotationPeriodSeconds, false, null);
                acceptedIds.Add(p.RecordingId);
                acceptedIdx.Add(candidates[k]);
                if (use == LaterPieceUse.ParkedRefly || HoldsInertialDataAfter(p, target, arr, i.ReferenceBodyOf))
                {
                    turnedIds.Add(p.RecordingId);
                    turnedIdx.Add(candidates[k]);
                    turnedRecs.Add(p);
                }
            }
            return new LaterPieceSet(use, candidates.ToArray(), acceptedIds.ToArray(), acceptedIdx.ToArray(), turnedIds.ToArray(),
                turnedIdx.ToArray(), turnedRecs.ToArray(), null, null, i.TargetRotationPeriodSeconds, false, null);
        }

        private static HashSet<string> WalkLineForward(string startId, LaterPieceForwardStep forward, int maxSteps,
            out string fence)
        {
            fence = null;
            var reached = new HashSet<string>(StringComparer.Ordinal);
            if (forward == null || string.IsNullOrEmpty(startId))
                return reached;
            string id = startId;
            for (int step = 0; step <= maxSteps; step++)
            {
                string next = forward(id, out string stop);
                if (next == null)
                {
                    fence = stop;
                    break;
                }
                if (string.Equals(next, startId, StringComparison.Ordinal) || !reached.Add(next))
                    break;
                id = next;
            }
            return reached;
        }

        private static string PieceDecline(Recording p, Recording tm, LaterPieceUse use, HashSet<string> reached,
            string fence, string target, double arr, Func<string, string> refOf)
        {
            if (p.StartUT < tm.EndUT - 1.0)
                return ReasonPieceNotLater;
            if (p.RecordingId == null || !reached.Contains(p.RecordingId))
                return fence != null ? ReasonPieceFence + ":" + fence : ReasonPieceUnlinked;
            if (AnyBodyAfter(p, arr, b => IsMoonOf(b, target, refOf)))
                return ReasonMoon;
            if (AnyBodyAfter(p, arr, b => !string.IsNullOrEmpty(b) && !InDestinationSystem(b, target, refOf)))
                return ReasonLeavesTarget;
            if (p.TrackSections != null)
            {
                for (int t = 0; t < p.TrackSections.Count; t++)
                {
                    if (p.TrackSections[t].endUT > arr && p.TrackSections[t].referenceFrame == ReferenceFrame.Relative)
                        return ReasonRelativeSection;
                }
            }
            if (HasUnrecordedCoastAfter(p, target, arr, refOf))
                return ReasonPieceCoastHole;
            if (use == LaterPieceUse.Landing)
                return HasGroundEndingPredictedTailAfter(p, arr) ? ReasonPredictedGroundTail : null;

            TerminalState? s = p.TerminalStateValue;
            if (s == TerminalState.Landed || s == TerminalState.Splashed)
                return ReasonLanding;
            if (s.HasValue && s.Value != TerminalState.Orbiting)
                return ReasonNotInOrbit;
            if (!string.IsNullOrEmpty(p.TerminalOrbitBody)
                && !string.Equals(p.TerminalOrbitBody, target, StringComparison.Ordinal))
                return ReasonLeavesTarget;
            if (p.TrackSections != null)
            {
                for (int t = 0; t < p.TrackSections.Count; t++)
                {
                    TrackSection sec = p.TrackSections[t];
                    if (sec.endUT > arr
                        && (sec.environment == SegmentEnvironment.Atmospheric
                            || sec.environment == SegmentEnvironment.SurfaceMobile
                            || sec.environment == SegmentEnvironment.SurfaceStationary
                            || sec.environment == SegmentEnvironment.Approach))
                        return ReasonAtmosphereOrSurface;
                }
            }
            return null;
        }

        /// <summary>True when a hole of <paramref name="p"/> in the target's system after
        /// <paramref name="arr"/> passes every stored-data check of the coast bridge. With no body constants the scan stops there
        /// (<c>body-unavailable</c>), so this may name a hole the bridge would later refuse. Pure.</summary>
        internal static bool HasUnrecordedCoastAfter(
            Recording p, string target, double arr, Func<string, string> refOf)
        {
            if (p == null)
                return false;
            List<UnrecordedCoastBridge.HoleResult> holes =
                UnrecordedCoastBridge.Scan(p.TrackSections, p.OrbitSegments, null);
            for (int h = 0; h < holes.Count; h++)
            {
                if (holes[h].EndUT > arr && InDestinationSystem(holes[h].BodyName, target, refOf)
                    && string.Equals(holes[h].DeclineReason, UnrecordedCoastBridge.DeclineBodyUnavailable, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>The pieces of <paramref name="set"/> named by <paramref name="indices"/> as
        /// recordings (null for no set), for the eligibility exemptions.</summary>
        internal static List<Recording> PieceRecordings(LaterPieceSet set, IReadOnlyList<Recording> committed, int[] indices)
        {
            if (set == null || set.Use == LaterPieceUse.None || committed == null || indices == null)
                return null;
            int[] idx = indices;
            var list = new List<Recording>(idx.Length);
            for (int k = 0; k < idx.Length; k++)
                if (idx[k] >= 0 && idx[k] < committed.Count && committed[idx[k]] != null)
                    list.Add(committed[idx[k]]);
            return list;
        }

        /// <summary>Mixes the shape of a piece's sections and points into its window-cache digest
        /// (the digest of its orbit segments): counts, section bounds and frames, checkpoint counts
        /// and point bounds, so an edited piece is a new cache key. Pure.</summary>
        internal static ulong MixPieceShape(ulong h, Recording piece)
        {
            if (piece == null)
                return h;
            h = MixULong(h, (ulong)(piece.Points != null ? piece.Points.Count : -1));
            if (piece.Points != null && piece.Points.Count > 0)
            {
                h = MixDouble(h, piece.Points[0].ut);
                h = MixDouble(h, piece.Points[piece.Points.Count - 1].ut);
            }
            int n = piece.TrackSections != null ? piece.TrackSections.Count : -1;
            h = MixULong(h, (ulong)n);
            for (int t = 0; t < n; t++)
            {
                TrackSection sec = piece.TrackSections[t];
                h = MixDouble(h, sec.startUT);
                h = MixDouble(h, sec.endUT);
                h = MixULong(h, (ulong)(int)sec.referenceFrame);
                h = MixULong(h, (ulong)(sec.frames != null ? sec.frames.Count : -1));
                h = MixULong(h, (ulong)(sec.bodyFixedFrames != null ? sec.bodyFixedFrames.Count : -1));
                h = MixULong(h, (ulong)(sec.checkpoints != null ? sec.checkpoints.Count : -1));
            }
            return MixDouble(h, piece.TerminalOrbitLAN);
        }

        private static ulong MixDouble(ulong h, double v) => MixULong(h, (ulong)BitConverter.DoubleToInt64Bits(v));

        private static ulong MixULong(ulong h, ulong v)
        {
            for (int b = 0; b < 8; b++)
            {
                h ^= (v >> (8 * b)) & 0xFFUL;
                h *= 1099511628211UL;
            }
            return h;
        }

        // ------------------------------------------------------------------ the per-window turn

        /// <summary>
        /// True when a later-piece set of <paramref name="use"/> can be turned with the target's
        /// rotation period <paramref name="rotationPeriodSeconds"/>: always for a parked-ship re-fly
        /// line (its wait is zero), and for a landing line or a launch only when the period is finite and
        /// positive. A landing piece's body-fixed data stands still only because the clock waited
        /// <c>psi / 360 * T_rot</c>; with no period that wait is unknown, so the pieces are not
        /// turned at all (fail closed) rather than turned with a zero wait, which would rotate the
        /// touchdown by psi. Pure.
        /// </summary>
        internal static bool PieceTurnHasRotationPeriod(LaterPieceUse use, double rotationPeriodSeconds)
        {
            if (!ClockCarriesTurn(use))
                return true;
            return !double.IsNaN(rotationPeriodSeconds) && !double.IsInfinity(rotationPeriodSeconds)
                && rotationPeriodSeconds > 0.0;
        }

        /// <summary>
        /// The body-fixed turn of a later piece in a window whose transfer turned by
        /// <paramref name="psiDeg"/>: <c>psi - 360 * (W' - W) / T_rot</c> wrapped to (-180, 180],
        /// where <paramref name="holdDeltaSeconds"/> is <c>W' - W</c> (the extra wait the turn put
        /// on the unit's clock at the SOI edge). A landing's wait is the turn's own
        /// (<c>GhostPlaybackLogic.ApplyArrivalTurnToHold</c>), so the result is 0 mod 360 and the
        /// planet carries its body-fixed data; an orbit arrival waits nothing, so the result is psi.
        /// A result within <see cref="BodyFixedTurnZeroEpsilonDeg"/> of 0 is 0. NaN inputs or a
        /// degenerate period with a non-zero wait give 0. Pure.
        /// </summary>
        internal static double PieceBodyFixedTurnDeg(double psiDeg, double holdDeltaSeconds, double rotationPeriodSeconds)
        {
            if (double.IsNaN(psiDeg) || double.IsInfinity(psiDeg))
                return 0.0;
            double spun = 0.0;
            if (holdDeltaSeconds != 0.0)
            {
                if (double.IsNaN(holdDeltaSeconds) || double.IsInfinity(holdDeltaSeconds)
                    || double.IsNaN(rotationPeriodSeconds) || double.IsInfinity(rotationPeriodSeconds)
                    || rotationPeriodSeconds <= 0.0)
                    return 0.0;
                spun = 360.0 * holdDeltaSeconds / rotationPeriodSeconds;
            }
            double d = Wrap180(psiDeg - spun);
            return Math.Abs(d) < BodyFixedTurnZeroEpsilonDeg || Math.Abs(Math.Abs(d) - 360.0) < BodyFixedTurnZeroEpsilonDeg
                ? 0.0 : d;
        }

        /// <summary>The turned surface of one later piece for one window.</summary>
        internal struct TurnedPieceSurface
        {
            /// <summary>The piece's orbit segments with every target-bodied one (predicted
            /// included) turned by LAN + psi; the other bodies' segments as recorded.</summary>
            public List<OrbitSegment> Segments;
            /// <summary>Null when no section changed (the wrapper delegates the piece's own list),
            /// else copies with target checkpoints turned and, for a non-zero body-fixed turn, the
            /// Absolute frames and body-fixed frames on the target shifted.</summary>
            public List<TrackSection> Sections;
            /// <summary>Null when the body-fixed turn is 0 (delegated), else the flat points on the
            /// target shifted.</summary>
            public List<TrajectoryPoint> Points;
            /// <summary>What the orbits were turned about when that is not the body's pole (a launch piece
            /// from a moon with a tilted orbit), else null.</summary>
            public LaunchTurnAxis Axis;
            /// <summary>What the orbit it ends in turns beside the window's angle: that of a stage left round
            /// the moon an aimed launch starts on (<see cref="AimedMoonExit.ExtraDegreesOn"/>).</summary>
            public double TerminalExtraDegrees;
            /// <summary>All of that orbit's turn when it goes about a tilted station's own
            /// (<see cref="AimedMoonExit.WholeTurnOn"/>), else null.</summary>
            public TrajectoryMath.AxisTurn? TerminalTurn;
        }

        /// <summary>
        /// Turns one later piece's surface for one window (chain-pieces proposal 4.2). Inertial
        /// data on <paramref name="bodies"/> (orbit segments, predicted included, and section
        /// checkpoints) gets LAN + <paramref name="psiDeg"/>
        /// (<see cref="ReaimSegmentAssembler.RotateLanForParkRephase"/>, the transfer's own
        /// helper). Body-fixed data there (flat points, Absolute section frames and
        /// body-fixed frames) turns by <paramref name="bodyFixedTurnDeg"/> about the spin axis at
        /// the same UT (<see cref="ShiftBodyFixedPoint"/>); 0 leaves it as recorded and the
        /// wrapper delegates the lists. No Relative section reaches here with a body-fixed turn
        /// (identification declines them). <paramref name="groundTailBody"/> (a launch piece,
        /// <see cref="GroundTailBody"/>) keeps the predicted path that ends on that body's ground as
        /// recorded: the playback turns it with the planet. <paramref name="launchTurnAxis"/> (a launch piece
        /// from a moon with a tilted orbit) turns the orbits about that axis instead of the pole. An orbit that starts
        /// before <paramref name="fromUT"/> stays as recorded. Pure.
        /// </summary>
        internal static TurnedPieceSurface TurnPieceSurface(
            IReadOnlyList<OrbitSegment> segments, List<TrackSection> sections, List<TrajectoryPoint> points,
            TurnedBodies bodies, double psiDeg, double bodyFixedTurnDeg, string groundTailBody = null,
            LaunchTurnAxis launchTurnAxis = null, double fromUT = double.NegativeInfinity)
        {
            launchTurnAxis = launchTurnAxis ?? bodies.Axis;
            var result = new TurnedPieceSurface { Axis = launchTurnAxis };
            var segs = new List<OrbitSegment>(segments != null ? segments.Count : 0);
            if (segments != null)
                for (int s = 0; s < segments.Count; s++)
                    segs.Add(segments[s].startUT < fromUT
                        || (groundTailBody != null && IsGroundTailSegment(segments[s], groundTailBody))
                        ? segments[s] : TurnIfTarget(segments[s], bodies, psiDeg, launchTurnAxis));
            result.Segments = TrajectoryMath.CloseEdgeHoles(segs);

            bool shift = bodyFixedTurnDeg != 0.0;
            if (sections != null && SectionsNeedTurn(sections, bodies, shift))
            {
                var turned = new List<TrackSection>(sections.Count);
                for (int t = 0; t < sections.Count; t++)
                {
                    TrackSection sec = sections[t];
                    if (sec.checkpoints != null && AnyOnBody(sec.checkpoints, bodies))
                    {
                        var cps = new List<OrbitSegment>(sec.checkpoints.Count);
                        for (int c = 0; c < sec.checkpoints.Count; c++)
                            cps.Add(sec.checkpoints[c].startUT < fromUT ? sec.checkpoints[c]
                                : TurnIfTarget(sec.checkpoints[c], bodies, psiDeg, launchTurnAxis));
                        sec = sec.WithLaunchOrbits(cps);
                    }
                    if (shift && sec.referenceFrame == ReferenceFrame.Absolute)
                        sec.frames = ShiftPointsOnBody(sec.frames, bodies, bodyFixedTurnDeg);
                    if (shift)
                        sec.bodyFixedFrames = ShiftPointsOnBody(sec.bodyFixedFrames, bodies, bodyFixedTurnDeg);
                    turned.Add(sec);
                }
                result.Sections = turned;
            }
            if (shift && points != null && AnyPointOnBody(points, bodies))
                result.Points = ShiftPointsOnBody(points, bodies, bodyFixedTurnDeg);
            return result;
        }

        private static OrbitSegment TurnIfTarget(
            OrbitSegment seg, TurnedBodies bodies, double psiDeg, LaunchTurnAxis launchTurnAxis)
            => bodies.Covers(seg.bodyName)
                ? ReaimSegmentAssembler.TurnLaunchConic(seg, bodies.DegreesOn(seg.bodyName, psiDeg), launchTurnAxis)
                : seg;

        private static bool SectionsNeedTurn(List<TrackSection> sections, TurnedBodies bodies, bool shift)
        {
            for (int t = 0; t < sections.Count; t++)
            {
                TrackSection sec = sections[t];
                if (sec.checkpoints != null && AnyOnBody(sec.checkpoints, bodies))
                    return true;
                if (shift && ((sec.referenceFrame == ReferenceFrame.Absolute && AnyPointOnBody(sec.frames, bodies))
                    || AnyPointOnBody(sec.bodyFixedFrames, bodies)))
                    return true;
            }
            return false;
        }

        private static bool AnyOnBody(List<OrbitSegment> segs, TurnedBodies bodies)
        {
            for (int s = 0; s < segs.Count; s++)
                if (bodies.Covers(segs[s].bodyName))
                    return true;
            return false;
        }

        private static bool AnyPointOnBody(List<TrajectoryPoint> pts, TurnedBodies bodies)
        {
            if (pts == null)
                return false;
            for (int p = 0; p < pts.Count; p++)
                if (bodies.Covers(pts[p].bodyName))
                    return true;
            return false;
        }

        private static List<TrajectoryPoint> ShiftPointsOnBody(List<TrajectoryPoint> pts, TurnedBodies bodies, double turnDeg)
        {
            if (pts == null || !AnyPointOnBody(pts, bodies))
                return pts;
            var shifted = new List<TrajectoryPoint>(pts.Count);
            for (int p = 0; p < pts.Count; p++)
                shifted.Add(bodies.Covers(pts[p].bodyName)
                    ? ShiftBodyFixedPoint(pts[p], turnDeg)
                    : pts[p]);
            return shifted;
        }

        /// <summary>
        /// One body-fixed sample turned by <paramref name="turnDeg"/> about its body's spin axis at
        /// its own UT: longitude + turn (the same sense as a LAN advance: at one UT an inertial
        /// turn of +D about the pole is a body-fixed longitude change of +D, because body-fixed
        /// longitude is inertial longitude less the rotation angle,
        /// <c>TrajectoryMath.BoundaryFrame</c>), and the stored <c>srfRelRotation</c>
        /// premultiplied by the same turn about the body's up axis. In the body-local frame the
        /// rotation lives in (lon 0 on +x, lon 90 on +z, north on +y; Unity's AngleAxis about +y
        /// turns +x toward -z) the position at <c>lon + D</c> is <c>AngleAxis(-D, up)</c> times the
        /// position at <c>lon</c>, so the attitude is <c>AngleAxis(-D, up) * srfRel</c> (the
        /// mirror of <c>TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation</c>). The
        /// velocity's world axes are not stored with it, so it is left as recorded. Pure.
        /// </summary>
        internal static TrajectoryPoint ShiftBodyFixedPoint(TrajectoryPoint p, double turnDeg)
        {
            if (turnDeg == 0.0 || double.IsNaN(turnDeg) || double.IsInfinity(turnDeg))
                return p;
            p.longitude = Wrap180(p.longitude + turnDeg);
            p.rotation = TrajectoryMath.PureMultiply(
                TrajectoryMath.PureAngleAxis((float)(-turnDeg % 360.0), Vector3.up), p.rotation);
            return p;
        }
    }
}
