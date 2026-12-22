using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The suit of a look. A list of its own: the headless race core cannot name the stock
    /// suit enum (<c>ProtoCrewMember.KerbalSuit</c>), whose numbers differ.
    /// </summary>
    internal enum RaceSuitStyle
    {
        Base,
        Slim,
        Vintage,
        Future,
    }

    /// <summary>The expansion whose install a suit's own kerbal parts need.</summary>
    internal enum RaceSuitExpansion
    {
        None,
        MakingHistory,
        BreakingGround,
    }

    /// <summary>One race look: a suit and the one color its player is drawn in (design 7.4).</summary>
    internal sealed class RaceLook
    {
        internal readonly int Index;
        internal readonly RaceSuitStyle Suit;
        internal readonly RaceSuitExpansion Needs;
        internal readonly string MaleEvaPart;
        internal readonly string FemaleEvaPart;

        /// <summary>The Parsek suit set worn where <see cref="Needs"/> is not installed; null
        /// for a look every install has.</summary>
        internal readonly string ReplacementSetId;

        /// <summary>The player's color, 0xRRGGBB.</summary>
        internal readonly int UiRgb;

        internal RaceLook(int index, RaceSuitStyle suit, RaceSuitExpansion needs,
            string maleEvaPart, string femaleEvaPart, string replacementSetId, int uiRgb)
        {
            Index = index;
            Suit = suit;
            Needs = needs;
            MaleEvaPart = maleEvaPart;
            FemaleEvaPart = femaleEvaPart;
            ReplacementSetId = replacementSetId;
            UiRgb = uiRgb;
        }
    }

    /// <summary>
    /// The visual half of the look table (design 7.4): four looks, one per player. The kerbal
    /// part names are the ones stock's <c>ProtoCrewMember.GetKerbalEVAPartName()</c> returns
    /// (decompiled, KSP 1.12.5); the in-game cell <c>RaceLookPartsMatchStock</c> compares them.
    /// </summary>
    internal static class RaceLookTable
    {
        private const string Tag = "RaceLooks";
        private const string EvaPartPrefix = "kerbalEVA";

        // PLACEHOLDERS until spike S3: S3a picks the four colors in game from the suits, S3b says
        // which base-game suit a replacement set is built on. Nothing else here waits for S3.
        private const int PlaceholderBaseRgb = 0xE8842C;
        private const int PlaceholderSlimRgb = 0x4FA3E0;
        private const int PlaceholderVintageRgb = 0xD8D8D8;
        private const int PlaceholderFutureRgb = 0x8CCB3F;
        private const RaceSuitStyle PlaceholderReplacementBase = RaceSuitStyle.Base;

        private static readonly RaceLook[] Looks =
        {
            new RaceLook(0, RaceSuitStyle.Base, RaceSuitExpansion.None,
                "kerbalEVA", "kerbalEVAfemale", null, PlaceholderBaseRgb),
            new RaceLook(1, RaceSuitStyle.Slim, RaceSuitExpansion.None,
                "kerbalEVASlimSuit", "kerbalEVASlimSuitFemale", null, PlaceholderSlimRgb),
            new RaceLook(2, RaceSuitStyle.Vintage, RaceSuitExpansion.MakingHistory,
                "kerbalEVAVintage", "kerbalEVAfemaleVintage", "vintage", PlaceholderVintageRgb),
            new RaceLook(3, RaceSuitStyle.Future, RaceSuitExpansion.BreakingGround,
                "kerbalEVAFuture", "kerbalEVAfemaleFuture", "future", PlaceholderFutureRgb),
        };

        internal const int LookCount = 4;

        /// <summary>The look at <paramref name="look"/>. A number outside the table (a damaged or
        /// newer file) reads as look 0, with a warning.</summary>
        internal static RaceLook LookAt(int look)
        {
            if (look >= 0 && look < LookCount)
                return Looks[look];

            string number = look.ToString(CultureInfo.InvariantCulture);
            ParsekLog.WarnRateLimited(Tag, "look-out-of-range-" + number,
                "Look out of range: look=" + number + " used=0");
            return Looks[0];
        }

        /// <summary>The kerbal part that wears the look's own suit.</summary>
        internal static string EvaPartFor(int look, bool female)
        {
            RaceLook row = LookAt(look);
            return female ? row.FemaleEvaPart : row.MaleEvaPart;
        }

        /// <summary>The base-game kerbal part to draw a suit on where its expansion is missing:
        /// the suit's own part when the base game has it.</summary>
        internal static string BasePartFor(RaceSuitStyle style, bool female)
        {
            RaceLook row = Looks[(int)style];
            if (row.Needs != RaceSuitExpansion.None)
                row = Looks[(int)PlaceholderReplacementBase];
            return female ? row.FemaleEvaPart : row.MaleEvaPart;
        }

        /// <summary>True for any kerbal-on-EVA part, also one of a suit this table does not
        /// know, by the name prefix all of stock's share.</summary>
        internal static bool IsKerbalEvaPartName(string partName)
        {
            return partName != null && partName.StartsWith(EvaPartPrefix, StringComparison.Ordinal);
        }

        /// <summary>True for a female kerbal's EVA part. Stock writes the word in either case
        /// (<c>kerbalEVAfemale</c>, <c>kerbalEVASlimSuitFemale</c>).</summary>
        internal static bool IsFemaleEvaPartName(string partName)
        {
            return IsKerbalEvaPartName(partName)
                && partName.IndexOf("female", EvaPartPrefix.Length, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
