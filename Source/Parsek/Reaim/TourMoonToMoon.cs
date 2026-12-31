using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// What a way from a stop at one moon to a stop at another moon of the same planet has besides a turn and a time
    /// (route-and-loop-rules.md section 7, "Where a wait goes"): it is turned to where <see cref="Turner"/> stands, and on its coast it is aimed at
    /// <see cref="Aimed"/>, which stands elsewhere against that one at every launch. What is flown there is turned to where its station or its ground then is.
    /// </summary>
    internal sealed class TourMoonToMoon
    {
        internal string Turner, Aimed;
        /// <summary>What has to be in place at the aimed moon; null when nothing has.</summary>
        internal TourTie? AtTheAimed;
        /// <summary>The axis that what is flown at the aimed moon is turned about, its station's; null for the pole.</summary>
        internal Vector3d? AimedAxis;
        /// <summary>The recorded middle of the coast between the two: each end of it is aimed for itself.</summary>
        internal double HalfWayUT;
        internal bool LeavesTheAimed;
        // By how much later than recorded each recorded time is flown, and by how many degrees more than the path what is flown at the moon is turned.
        private Func<Func<double, double>, double, IMoonWindowAim> coasts;

        internal bool IsAimed => coasts != null;

        internal void AimBy(Func<Func<double, double>, double, IMoonWindowAim> by) => coasts = by;

        internal IMoonWindowAim CoastsOf(TourPiece piece, TourAim aim)
            => coasts(ut => aim.AnchorUT[0] + piece.PlayedSinceAnchor(ut) - ut, TourAimer.Wrap180(aim.TurnedAtTheAimedDeg - aim.TurnDeg[0]));

        internal TrajectoryMath.AxisTurn TurnAt(TourAim aim) => TrajectoryMath.AxisTurn.About(AimedAxis ?? TourAimer.Pole, aim.TurnedAtTheAimedDeg);
    }
}
