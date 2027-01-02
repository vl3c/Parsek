using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What a shared flight's files may hold. The one who writes them and the one who reads a rival's
    /// go by the same numbers, so a flight that leaves this PC is one that another PC takes.
    /// </summary>
    internal static class RacePayloadLimits
    {
        /// <summary>Why a file past one of these is not shared.</summary>
        internal const string ReasonTooLarge = "too-large";
        /// <summary>The largest trajectory file taken from a rival, the most that its reader unpacks.</summary>
        internal const int MaxTrajectoryFileBytes = 32 * 1024 * 1024;
        /// <summary>The same for a ghost snapshot.</summary>
        internal const int MaxGhostFileBytes = 16 * 1024 * 1024;
        /// <summary>
        /// Largest value a file may hold. Vectors are floats once they are placed, so a finite number
        /// whose square is not a finite float becomes an infinite length there.
        /// </summary>
        internal const double MaxAbsNumber = 1e18;
        /// <summary>
        /// The same for what a procedural part is shaped by, metres or a booster's kilonewtons. Procedural
        /// Parts 2.8.0 gives a hollow tank one collider per side, and more sides the wider it is.
        /// </summary>
        internal const double MaxShapeNumber = 100000;
        /// <summary>
        /// The most pieces such a part is made of. The mods use their editor's limits (12 segments of a cone)
        /// on the slider only and build whatever number is saved, in one call.
        /// </summary>
        internal const double MaxShapeCount = 100;
        /// <summary>Most track sections and orbit segments together. Playback walks the lists of a flight
        /// in every frame it is drawn; the largest recording of the committed fixture saves holds 376.</summary>
        internal const int MaxSpans = 5000;
        /// <summary>Most flights of one mission.</summary>
        internal const int MaxTreeFlights = 2000;
        /// <summary>
        /// The most that loading one flight may cost its reader, about a third of a second at the worst. A
        /// unit is one visit of a section, a segment, a sample or a time span, up to about a hundred
        /// nanoseconds.
        /// </summary>
        internal const long MaxLoadWork = 3L * 1000 * 1000;
        /// <summary>Of that, asking the reader's install for one part it may lack: the name is compared
        /// with every part there is.</summary>
        internal const long PartLookupWork = 10000;
        /// <summary>
        /// Most different parts in one craft. Trajectory and ghost are two files written at different
        /// times, so each keeps to its own share of <see cref="MaxLoadWork"/>.
        /// </summary>
        internal const int MaxPartNames = 150;
        internal const long MaxTrajectoryWork = MaxLoadWork - MaxPartNames * PartLookupWork;

        /// <summary>
        /// Steps of a halving search over the samples of a section that one unit pays for: each copies one
        /// sample. A flight of an hour and a half beside a station looks for a hundred thousand points
        /// among six thousand.
        /// </summary>
        internal const int SearchStepsPerUnit = 4;

        /// <summary>True for a number no file may hold; NaN is one.</summary>
        internal static bool IsBad(double value)
        {
            return !(Math.Abs(value) <= MaxAbsNumber);
        }

        /// <summary>
        /// Whether a snapshot's value, one number or a comma separated vector of them, holds one that
        /// no file may hold. Text that is no number does not.
        /// </summary>
        internal static bool HoldsBadNumber(string text)
        {
            return HoldsBadNumber(text, 0, MaxAbsNumber);
        }

        /// <summary>The same for a value of any other node, by its key: a size has the limit of every size.</summary>
        internal static bool HoldsBadNumber(string key, string text)
        {
            switch (key)
            {
                // An NRAP test weight's, and a KerBalloon's in thick and in thin air.
                case "baseDiameter":
                case "height":
                case "minScale":
                case "maxScale":
                case "minAtmoPressure":
                // The gas bubble of a Sunk Works supercavitator.
                case "cavitatorRadius":
                case "maximumCavityRadius":
                case "cavityOpacity":
                    return HoldsBadNumber(text, 0, MaxShapeNumber);
                // The balloon's size is divided by its square.
                case "maxAtmoPressure":
                    return HoldsBadNumber(text, 0.01, MaxShapeNumber);
                default:
                    return HoldsBadNumber(text);
            }
        }

        /// <summary>The same for a value of a module <see cref="IsProceduralShapeModule"/> names.</summary>
        internal static bool HoldsBadShapeNumber(string key, string text)
        {
            switch (key)
            {
                // Procedural Fairings' side, then the polygon and the truss of Procedural Parts.
                case "numSegs":
                case "numSideParts":
                case "baseConeSegments":
                case "noseConeSegments":
                case "cornerCount":
                case "nbRods":
                // Decoupler Shroud 0.9.2: shells, their sides, and the rings of points on each. The rings are
                // not saved by the mod, but stock loads any field of a module that a file names.
                case "segments":
                case "nSides":
                case "collPerSegment":
                case "outerEdgeLoops":
                case "topEdgeLoops":
                    return HoldsBadNumber(text, 1, MaxShapeCount);
                // The mod divides the size of its own decoupler by it. Not saved either.
                case "modelSize":
                    return HoldsBadNumber(text, 0.01, MaxShapeNumber);
                // Of a tiled heat shield: which of its tiles are lost, a number below a million.
                case "seed":
                    return HoldsBadNumber(text, 0, MaxAbsNumber);
                default:
                    return HoldsBadNumber(text, 0, MaxShapeNumber);
            }
        }

        /// <summary>Sunk Works Maritime's boat hull (1.4.4).</summary>
        internal const string HullModuleName = "WBIModuleProceduralHull";

        /// <summary>
        /// Every number the mod saves of a hull's shape, with the most its editor offers or its own limits allow;
        /// it has no upper limit of its own for the width and the depth. Stock loads any field of a module that a
        /// file names, the limits themselves too, so nothing else of it is taken from a shared file.
        /// </summary>
        private static readonly Dictionary<string, double> HullNumbers = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            { "hullLength", 120 }, { "beam", 24 }, { "hullDepth", 8 }, { "chineRadius", 12 }, { "lowerSideHeight", 8 },
            { "sideFlare", 90 }, { "bowLength", 60 }, { "bowFullness", 1 }, { "bowRake", 60 }, { "sternTaperLength", 60 },
            { "sternBeamRatio", 1 }, { "sternFullness", 1 }, { "aftRunLength", 72 }, { "aftRise", 8 },
            { "longitudinalSections", 64 }, { "chineSegments", 12 }, { "railingHeight", 1 }, { "railingThickness", 1 },
        };

        private static readonly HashSet<string> HullSwitches = new HashSet<string>(StringComparer.Ordinal)
        {
            "roundedBow", "railingsEnabled", "bowRailings", "sternRailings", "transomRailing", "portRailings", "starboardRailings",
        };

        /// <summary>Whether a saved value of <see cref="HullModuleName"/> may shape a rival's hull.</summary>
        internal static bool MayShapeHull(string key, string text)
        {
            double most;
            return HullNumbers.TryGetValue(key, out most) ? !string.IsNullOrEmpty(text) && !HoldsBadNumber(text, 0, most)
                : HullSwitches.Contains(key) && (text == "True" || text == "False");
        }

        private static bool HoldsBadNumber(string text, double min, double max)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            foreach (string token in text.Split(','))
            {
                string number = token.Trim();
                // NaN and Infinity are the only numbers that begin with a letter.
                if (number.Length == 0 || char.IsLetter(number[0]) && "NnIi".IndexOf(number[0]) < 0)
                    continue;
                double value;
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                        ? !(Math.Abs(value) >= min && Math.Abs(value) <= max)
                        : IsOverflow(number))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a mod builds the part's look from the numbers this module saves: Procedural Parts,
        /// Procedural Fairings, B9 Procedural Wings, Procedural Tiled Heatshield (which stops at 60000
        /// tiles by itself), Conformal Decals, Decoupler Shroud and Sunk Works Maritime's boat hull. The names of <c>ProceduralPartShape</c>,
        /// <c>GhostTilePlan</c> and <c>GhostDecalPlan</c>, which the module that shares a craft may not call.
        /// </summary>
        internal static bool IsProceduralShapeModule(string moduleName)
        {
            switch (moduleName)
            {
                case "ProceduralPart":
                case "ProceduralSRB":
                case "ProceduralHeatshield":
                case "ProceduralFairingBase":
                case "ProceduralFairingSide":
                case "WingProcedural":
                case "ModuleAblativeDecal":
                case "ModuleAblativeDecalFinish":
                case "ModuleConformalDecal":
                case "ModuleConformalFlag":
                case "ModuleConformalText":
                case "ModuleDecouplerShroud":
                case "ModuleDecouplerScaler":
                case HullModuleName:
                    return true;
                default:
                    return moduleName != null && moduleName.StartsWith("ProceduralShape", StringComparison.Ordinal);
            }
        }

        // The Windows runtime refuses a number past the double range where mono reads infinity.
        private static bool IsOverflow(string number)
        {
            int exponent = number.IndexOfAny(new[] { 'e', 'E' });
            if (exponent <= 0 || exponent == number.Length - 1
                || !double.TryParse(number.Substring(0, exponent), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                return false;
            int from = number[exponent + 1] == '+' ? exponent + 2 : exponent + 1;
            for (int i = from; i < number.Length; i++)
            {
                if (number[i] < '0' || number[i] > '9')
                    return false;
            }
            return from < number.Length;
        }
    }
}
