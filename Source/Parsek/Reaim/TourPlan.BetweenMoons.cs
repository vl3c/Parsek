using System.Collections.Generic;

namespace Parsek.Reaim
{
    // The way from a stop at one moon to one at another moon of the same planet (TourMoonToMoon).
    internal sealed partial class TourPlan
    {
        /// <summary>Set on a way from one moon to another; null on every other plan.</summary>
        internal TourMoonToMoon MoonToMoon { get; private set; }

        // Such a way has every dock on it read, also the one at the moon it is aimed at, which is none of its piece's ties.
        private bool ReadBetweenMoons(in TourTie dock) => MoonToMoon != null && dock.RecordedUT >= Pieces[0].FromUT && dock.RecordedUT <= Pieces[0].UntilUT;

        /// <summary>
        /// The part of <paramref name="whole"/> from the stop <paramref name="before"/> up to <paramref name="untilUT"/>, which leads to
        /// <paramref name="to"/>, as a plan of its own: <paramref name="flown"/> are its orbits. Null when more than one thing has to be in place at either moon,
        /// or something at the planet. Pure.
        /// </summary>
        internal static TourPlan BetweenTwoMoons(TourPlan flight, TourPiece whole, List<OrbitSegment> flown, double untilUT, TourWayThere before, string to,
            IReadOnlyList<KeyValuePair<string, double>> groundTouches, IReadOnlyList<KeyValuePair<string, double>> moonsMetByOthers, IReadOnlyList<TourTie> stations, ITourBodies bodies)
        {
            string from = before.Moon;
            int leaves = flown.FindIndex(s => s.bodyName != from), comes = flown.FindIndex(s => s.bodyName == to);
            if (leaves < 1 || comes <= leaves || flown.FindIndex(leaves, s => s.bodyName != whole.Planet) != comes || flown.FindIndex(comes, s => s.bodyName != to) >= 0
                || bodies.Find(from) == null || bodies.Find(to) == null)
                return null;
            var piece = new TourPiece { Planet = whole.Planet, FromUT = before.Stay.AtUT, UntilUT = untilUT, CountedFromUT = untilUT };
            TourTie? atFrom = null, atTo = null;
            bool Takes(TourTie tie)
            {
                TourTie? known = tie.Body == from ? atFrom : atTo;
                if (tie.Body != from && tie.Body != to || known.HasValue && known.Value.Station?.Pid != tie.Station?.Pid)
                    return false;
                if (tie.Body == from)
                    atFrom = tie;
                else
                    atTo = known ?? tie;
                return true;
            }
            for (int i = 0; groundTouches != null && i < groundTouches.Count; i++)
                if (groundTouches[i].Value >= piece.FromUT && groundTouches[i].Value <= untilUT && !Takes(GroundTie(groundTouches[i])))
                    return null;
            for (int i = 0; stations != null && i < stations.Count; i++)
                if (stations[i].RecordedUT >= piece.FromUT && stations[i].RecordedUT <= untilUT && !Takes(stations[i]))
                    return null;
            for (int i = 0; moonsMetByOthers != null && i < moonsMetByOthers.Count; i++)
                if (moonsMetByOthers[i].Value >= piece.FromUT && moonsMetByOthers[i].Value <= untilUT)
                    return null;
            // The path is turned to the moon a turn has in place, so that the burns on the way are for the other one alone.
            bool turnsWithTo = bodies.Find(to).StraysBy < bodies.Find(from).StraysBy;
            string turner = turnsWithTo ? to : from, aimed = turnsWithTo ? from : to;
            TourTie? atTurner = turnsWithTo ? atTo : atFrom, atAimed = turnsWithTo ? atFrom : atTo;
            piece.Ties.Add(MoonTie(turner));
            piece.Ties.Add(MoonTie(aimed));
            // Its ground comes along with a moon that keeps one side to the planet.
            if (atTurner.HasValue && !(atTurner.Value.Ground && TourWayThere.KeepsItsSide(bodies.Find(turner))))
                piece.Ties.Add(atTurner.Value);
            if (atTurner?.Station != null)
            {
                piece.MoonAxis = AxisOf(atTurner.Value);
                piece.MoonOfTheAxis = turner;
            }
            return new TourPlan
            {
                LeftOut = new List<string>(), Limits = flight.Limits, Root = flight.Root, RootMu = flight.RootMu, StartUT = piece.FromUT, EndUT = untilUT, WayThere = before,
                WaitsBetweenStations = true, TurnsFreelyAtItsMoon = flight.TurnsFreelyAtItsMoon, lapsAsFlown = flight.lapsAsFlown, Recorded = Between(flown, piece), Pieces = new[] { piece }, Arcs = new TourArc[0],
                FreeStart = new List<OrbitSegment>(), FreeEnd = new List<OrbitSegment>(), moonAims = new TourMoonAim[1], PassesAMoonAtHome = true,
                MoonToMoon = new TourMoonToMoon
                {
                    Turner = turner, Aimed = aimed, AtTheAimed = atAimed, AimedAxis = atAimed?.Station != null ? AxisOf(atAimed.Value) : null,
                    HalfWayUT = 0.5 * (flown[leaves].startUT + flown[comes].startUT), LeavesTheAimed = turnsWithTo,
                },
            };

            TourTie MoonTie(string moon) => new TourTie { Body = moon, RecordedUT = moon == from ? flown[leaves].startUT : flown[comes].startUT };

            // One the pole carries is timed about the pole, also where it goes round against the turn.
            Vector3d? AxisOf(in TourTie tie)
                => tie.Station.NormalOf(bodies.Find(tie.Body).Mu) is Vector3d axis ? !tie.Station.Axis.HasValue && axis.z < 0.0 ? -axis : axis : (Vector3d?)null;
        }
    }
}
