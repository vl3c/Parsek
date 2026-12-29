using System.Collections.Generic;

namespace Parsek.Tests.LoopRules
{
    using Piece = FlightForge.Piece;
    using PieceKind = FlightForge.PieceKind;

    /// <summary>
    /// A flight the player saves in the middle of: the ship is left where it stands or circles, and flown on later. The recorder writes
    /// two recordings with nothing between them, joined by the switch to the ship (<c>SwitchSegmentBuilder</c>).
    /// </summary>
    internal sealed partial class ForgeWriter
    {
        /// <summary>What is recorded of such a wait before the player leaves and after he is back.</summary>
        internal const double AtASaveSeconds = 60.0;

        private readonly HashSet<Piece> unrecorded = new HashSet<Piece>();

        private List<Piece> CutAtSaves(List<Piece> pieces)
        {
            if (!(SavesInWaitsOver > 0.0)) return pieces;
            var cut = new List<Piece>();
            foreach (Piece p in pieces)
            {
                if (p.Kind != PieceKind.Ground && p.Kind != PieceKind.Coast || !(p.EndUT - p.StartUT > SavesInWaitsOver))
                {
                    cut.Add(p);
                    continue;
                }
                double leaves = p.StartUT + AtASaveSeconds, back = p.EndUT - AtASaveSeconds;
                Piece away = Part(p, leaves, back);
                unrecorded.Add(away);
                Piece first = Part(p, p.StartUT, leaves);
                first.BurnAtStart = p.BurnAtStart;
                cut.AddRange(new[] { first, away, Part(p, back, p.EndUT) });
            }
            return cut;
        }

        private static Piece Part(Piece of, double from, double until)
        {
            Piece part = of.Copy();
            part.StartUT = from;
            part.EndUT = until;
            part.BurnAtStart = 0.0;
            return part;
        }

        // Left as "away" begins; gives the row it is flown on in.
        private Recording FlownOn(Recording ship, Piece away)
        {
            if (away.Kind == PieceKind.Ground) EndOnGround(ship, away, away.StartUT);
            else EndInOrbit(ship, away);
            Recording next = Row(ship.VesselName, ship.VesselPersistentId, ship.RecordedVesselGuid, away);
            if (away.Kind == PieceKind.Ground) next.StartSituation = "Landed";
            Join(Branch(BranchPointType.VesselSwitchContinuation, away.EndUT), ship, next);
            return next;
        }
    }
}
