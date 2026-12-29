using System;
using System.Collections.Generic;

namespace Parsek.Display
{
    /// <summary>
    /// The conics that stand in one member's window for what was recorded there: those about the body its
    /// transfer is re-aimed round, and the coasts between a moon and its planet that its ship is aimed on
    /// again. The orbits beside those coasts are only turned, so what was recorded between them stays.
    /// </summary>
    internal struct ReaimedLegFilter
    {
        internal List<OrbitSegment> Transfer;
        internal string TransferBody;
        internal List<OrbitSegment> Coasts;
        // The launch's own path between the planets of a tour, and whose it is.
        internal ILaunchPath Path;
        internal string RecordingId;

        internal bool Any => Transfer != null || Coasts != null || Path != null;

        /// <summary>True when one of them flies the leg (<see cref="IsLegSupersededByReaimedConic"/>), or the launch is
        /// on its own way between two planets there (<see cref="ILaunchPath.FliesAnArcAt"/>): a burn at a planet the
        /// launch no longer passes by was recorded far from the ship, whatever body it was recorded at. Pure.</summary>
        internal bool Supersedes(
            List<OrbitSegment> recorded, string legBodyName, double legStartUT, double legEndUT)
            => IsLegSupersededByReaimedConic(
                    Transfer, recorded, TransferBody, legBodyName, legStartUT, legEndUT)
                || (Coasts != null && IsLegSupersededByReaimedConic(
                    Coasts, recorded, legBodyName, legBodyName, legStartUT, legEndUT))
                || (Path != null && Path.FliesAnArcAt(RecordingId, 0.5 * (legStartUT + legEndUT)));

        /// <summary>
        /// PURE (todo LOOP-SUN-LEG-DRAWN-OFF-PATH): is this recorded non-orbital leg replaced by a
        /// RE-AIMED conic? A re-aim loop unit swaps the recorded heliocentric stretch (its coasts AND
        /// the course-correction burns between them) for one synthesized transfer segment aimed at the
        /// target's current position. The burn legs inside that stretch are recorded geometry of the
        /// replaced transfer: drawn, they land where the RECORDED transfer went (the Duna supply ship's
        /// two Sun legs, 12.4 Gm off its icon), and anchored they meet only the recorded conics. True
        /// when <paramref name="effective"/> is a re-aimed list (not the recorded list by reference),
        /// the leg is on the re-aimed body <paramref name="reaimedBodyName"/>, and same-body effective
        /// segments that touch end to start span the whole leg (a folded transfer is two of them, and
        /// its fold may lie inside a recorded burn). A gap of any length between them is not spanned.
        /// Reads the list in its start order. A faithful member (effective == recorded by reference)
        /// and a leg on any other body answer false, so their drawing is unchanged. xUnit-testable.
        /// </summary>
        internal static bool IsLegSupersededByReaimedConic(
            List<OrbitSegment> effective, List<OrbitSegment> recorded, string reaimedBodyName,
            string legBodyName, double legStartUT, double legEndUT)
        {
            if (effective == null || ReferenceEquals(effective, recorded))
                return false;
            if (string.IsNullOrEmpty(reaimedBodyName)
                || !string.Equals(legBodyName, reaimedBodyName, StringComparison.Ordinal))
                return false;
            if (double.IsNaN(legStartUT) || double.IsNaN(legEndUT) || legEndUT < legStartUT)
                return false;
            double coveredToUT = legStartUT;
            for (int i = 0; i < effective.Count; i++)
            {
                OrbitSegment s = effective[i];
                if (s.endUT <= s.startUT) continue;
                if (!string.Equals(s.bodyName, reaimedBodyName, StringComparison.Ordinal)) continue;
                if (s.startUT > coveredToUT || s.endUT < coveredToUT) continue;
                coveredToUT = s.endUT;
                if (coveredToUT >= legEndUT)
                    return true;
            }
            return false;
        }
    }
}
