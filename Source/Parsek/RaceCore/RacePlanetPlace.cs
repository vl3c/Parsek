using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Where a planet is and what its ground is made of, beside its <see cref="RaceWorldValues.PlanetValues"/>: two
    /// planets of one size on one orbit are still others when one is a quarter of the way ahead (design 7.2, R7-17).
    /// </summary>
    internal sealed class RacePlanetPlace
    {
        /// <summary>The world every game keeps as KSP has it (<see cref="KerbinFingerprint"/>).</summary>
        internal const string Home = "Kerbin";

        /// <summary>The ground of a planet that no mod reshaped.</summary>
        internal const string StockGround = "stock";
        /// <summary>A planet that nothing can stand on, such as a gas giant.</summary>
        internal const string NoGround = "none";

        private const double AngleToleranceDegrees = 0.1;
        private const double EpochToleranceSeconds = 1.0;
        private const int Cells = 7;

        /// <summary>The body it goes around; empty for the sun.</summary>
        internal string Parent = "";
        /// <summary>The numbers of its config, as KSP holds them: degrees, but for the mean anomaly, which is in radians.</summary>
        internal double Lan, ArgumentOfPeriapsis, MeanAnomaly, Epoch, StartRotation;
        /// <summary><see cref="StockGround"/>, <see cref="NoGround"/> or a hash of what shapes it (<see cref="PlanetGround"/>).</summary>
        internal string Terrain = StockGround;

        internal bool HasGround => Terrain != NoGround;

        private static RacePlanetPlace At(string parent, double lan, double argumentOfPeriapsis, double meanAnomaly, double startRotation,
            string ground = StockGround)
        {
            return new RacePlanetPlace
            {
                Parent = parent, Lan = lan, ArgumentOfPeriapsis = argumentOfPeriapsis, MeanAnomaly = meanAnomaly, StartRotation = startRotation,
                Terrain = ground,
            };
        }

        /// <summary>
        /// KSP 1.12.5's own planets: what a table that says nothing of a planet's place means. The in-game check of
        /// lane RACE-9 (<c>ContentProbeMatchesRnD</c>) holds them to a running stock game.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, RacePlanetPlace> Stock = new Dictionary<string, RacePlanetPlace>(StringComparer.Ordinal)
        {
            { "Sun", At("", 0, 0, 0, 0, NoGround) },
            { "Moho", At("Sun", 70, 15, 3.14, 190) },
            { "Eve", At("Sun", 15, 0, 3.14, 0) },
            { "Gilly", At("Eve", 80, 10, 0.9, 5) },
            { "Kerbin", At("Sun", 0, 0, 3.14, 90) },
            { "Mun", At("Kerbin", 0, 0, 1.7, 230) },
            { "Minmus", At("Kerbin", 78, 38, 0.9, 230) },
            { "Duna", At("Sun", 135.5, 0, 3.14, 90) },
            { "Ike", At("Duna", 0, 0, 1.7, 0) },
            { "Dres", At("Sun", 280, 90, 3.14, 25) },
            { "Jool", At("Sun", 52, 0, 0.1, 0, NoGround) },
            { "Laythe", At("Jool", 0, 0, 3.14, 90) },
            { "Vall", At("Jool", 0, 0, 0.9, 0) },
            { "Tylo", At("Jool", 0, 0, 3.14, 0) },
            { "Bop", At("Jool", 10, 25, 0.9, 230) },
            { "Pol", At("Jool", 2, 15, 0.9, 25) },
            { "Eeloo", At("Sun", 50, 260, 3.14, 25) },
        };

        /// <summary>A line of a game's table, behind the planet's name.</summary>
        internal string AsLine()
        {
            return string.Join("|", Parent, RaceWorldValues.LineOf(new[] { Lan, ArgumentOfPeriapsis, MeanAnomaly }),
                // Seven digits, enough for the others, are minutes off where a pack starts years after KSP does.
                Epoch.ToString("R", CultureInfo.InvariantCulture), RaceWorldValues.LineOf(new[] { StartRotation }), Terrain);
        }

        internal static bool TryRead(string[] cells, out RacePlanetPlace place)
        {
            place = null;
            double[] values;
            if (cells.Length != Cells || cells[Cells - 1].Length == 0 || !RaceWorldValues.TryReadLine(cells.Skip(1).Take(Cells - 2), Cells - 2, out values))
                return false;
            place = At(cells[0], values[0], values[1], values[2], values[4], cells[Cells - 1]);
            place.Epoch = values[3];
            return true;
        }

        internal bool IsWhole => new[] { Lan, ArgumentOfPeriapsis, MeanAnomaly, Epoch, StartRotation }.All(v => !double.IsNaN(v) && !double.IsInfinity(v));

        /// <summary>What is another one here, each with its value here and in the game, as a player reads them.</summary>
        internal static IEnumerable<string[]> Differences(RacePlanetPlace here, RacePlanetPlace inGame)
        {
            if (here.Parent != inGame.Parent)
                yield return new[] { "parent", Named(here.Parent), Named(inGame.Parent) };
            foreach (object[] angle in new[]
            {
                new object[] { "ascending node", here.Lan, inGame.Lan },
                new object[] { "argument of periapsis", here.ArgumentOfPeriapsis, inGame.ArgumentOfPeriapsis },
                new object[] { "place on its orbit", Degrees(here.MeanAnomaly), Degrees(inGame.MeanAnomaly) },
                new object[] { "first rotation", here.StartRotation, inGame.StartRotation },
            })
            {
                double a = (double)angle[1], b = (double)angle[2];
                if (!(Math.Abs(Math.IEEERemainder(a - b, 360)) <= AngleToleranceDegrees))
                    yield return new[] { (string)angle[0], RaceSetupText.Value(a), RaceSetupText.Value(b) };
            }
            if (!(Math.Abs(here.Epoch - inGame.Epoch) <= EpochToleranceSeconds))
                yield return new[] { "epoch", RaceSetupText.Value(here.Epoch), RaceSetupText.Value(inGame.Epoch) };
            if (here.Terrain != inGame.Terrain)
                yield return new[] { "ground", GroundWords(here), here.IsReshaped && inGame.IsReshaped ? "changed another way" : GroundWords(inGame) };
        }

        private bool IsReshaped => Terrain != StockGround && HasGround;

        private static string GroundWords(RacePlanetPlace place)
        {
            return place.IsReshaped ? "changed by a mod" : place.HasGround ? "KSP's own" : "none";
        }

        private static string Named(string parent) => parent.Length == 0 ? "none" : RaceText.CleanTitle(parent);

        private static double Degrees(double radians) => radians * 180 / Math.PI;
    }
}
