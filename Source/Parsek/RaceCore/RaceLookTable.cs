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

    /// <summary>
    /// One row of the table: a suit, and a color beside it (design 7.4). A player picks the two apart (owner, 2026-12-29):
    /// the row of his color says how he is drawn and what no other player has, the row of his suit what his kerbals wear.
    /// </summary>
    internal sealed class RaceLook
    {
        internal readonly int Index;
        internal readonly RaceSuitStyle Suit;
        internal readonly RaceSuitExpansion Needs;
        internal readonly string MaleEvaPart;
        internal readonly string FemaleEvaPart;

        /// <summary>Which of stock's color variants of <see cref="Suit"/> is worn.</summary>
        internal readonly string SuitVariant;

        /// <summary>Which of stock's color variants of the base suit is worn where
        /// <see cref="Needs"/> is not installed; null for a look every install has.</summary>
        internal readonly string ReplacementVariant;

        /// <summary>That variant is dyed in the row's own color, whatever the player's is; stock's blue suit is mostly white from the front.</summary>
        internal readonly bool ReplacementIsDyed;

        /// <summary>The color, 0xRRGGBB.</summary>
        internal readonly int UiRgb;
        internal readonly string ColorName;

        internal RaceLook(int index, RaceSuitStyle suit, RaceSuitExpansion needs,
            string maleEvaPart, string femaleEvaPart, string suitVariant, string replacementVariant, bool replacementIsDyed, int uiRgb, string colorName)
        {
            Index = index;
            Suit = suit;
            Needs = needs;
            MaleEvaPart = maleEvaPart;
            FemaleEvaPart = femaleEvaPart;
            SuitVariant = suitVariant;
            ReplacementVariant = replacementVariant;
            ReplacementIsDyed = replacementIsDyed;
            UiRgb = uiRgb;
            ColorName = colorName;
        }
    }

    /// <summary>
    /// The visual half of the look table (design 7.4): four colors, one per player, and four suits. The kerbal
    /// part names are the ones stock's <c>ProtoCrewMember.GetKerbalEVAPartName()</c> returns
    /// (decompiled, KSP 1.12.5); the in-game cell <c>RaceLookPartsMatchStock</c> compares them.
    /// </summary>
    internal static class RaceLookTable
    {
        private const string Tag = "RaceLooks";
        private const string EvaPartPrefix = "kerbalEVA";

        // The colors of the suits, lifted where a line on the dark map needs it: the slim suit is a dark
        // olive gray, its color a green of that family; the vintage one is orange and the future one
        // blue (owner ruling 2026-12-23). The white suit's is light purple, because white icons look like the player's own grey
        // ones (owner ruling 2026-12-23). For a red-blind player that one is near the blue; the name
        // on every label tells them apart.
        private const int LightPurpleRgb = 0xE0B0FF;
        private const int GreenRgb = 0x4FA83A;
        private const int BlueRgb = 0x3FA9F5;
        private const int OrangeRgb = 0xFC9704;

        // Stock names its suits <suit>_<gender>_<variant>. Every kerbal part comes in its suit's _2: the
        // base one white, the vintage one light blue, the future one orange. So the vintage look wears
        // the orange vintage suit and the future look the blue future one, each in the color of its row.
        private const string PartVariant = "2";
        private const string OrangeVintage = "0";
        private const string BlueFuture = "1";
        private const string OrangeBase = "0";
        private const string BlueBase = "3";

        private static readonly RaceLook[] Looks =
        {
            new RaceLook(0, RaceSuitStyle.Base, RaceSuitExpansion.None,
                "kerbalEVA", "kerbalEVAfemale", PartVariant, null, false, LightPurpleRgb, "Purple"),
            new RaceLook(1, RaceSuitStyle.Slim, RaceSuitExpansion.None,
                "kerbalEVASlimSuit", "kerbalEVASlimSuitFemale", PartVariant, null, false, GreenRgb, "Green"),
            new RaceLook(2, RaceSuitStyle.Vintage, RaceSuitExpansion.MakingHistory,
                "kerbalEVAVintage", "kerbalEVAfemaleVintage", OrangeVintage, OrangeBase, false, OrangeRgb, "Orange"),
            new RaceLook(3, RaceSuitStyle.Future, RaceSuitExpansion.BreakingGround,
                "kerbalEVAFuture", "kerbalEVAfemaleFuture", BlueFuture, BlueBase, true, BlueRgb, "Blue"),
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
                row = Looks[(int)RaceSuitStyle.Base];
            return female ? row.FemaleEvaPart : row.MaleEvaPart;
        }

        /// <summary>The name stock has for the look's own suit (<c>SuitCombo.name</c>,
        /// <c>ProtoCrewMember.ComboId</c>).</summary>
        internal static string StockSuitFor(int look, bool female)
        {
            return SuitName(LookAt(look).Suit, female, LookAt(look).SuitVariant);
        }

        /// <summary>Whether <see cref="EvaPartFor"/>'s part comes in the look's own suit as it is.</summary>
        internal static bool PartWearsSuit(int look)
        {
            return LookAt(look).SuitVariant == PartVariant;
        }

        /// <summary>The stock suit worn in the look's place where its expansion is missing, on
        /// <see cref="BasePartFor"/>'s part; null for a look every install has.</summary>
        internal static string ReplacementSuitFor(int look, bool female)
        {
            string variant = LookAt(look).ReplacementVariant;
            return variant == null ? null : SuitName(RaceSuitStyle.Base, female, variant);
        }

        /// <summary>The color (0xRRGGBB) the cloth of a suit is dyed in when a kerbal of this look wears it; null
        /// for a suit worn as stock made it.</summary>
        internal static int? DyeOf(string stockSuit, int look)
        {
            RaceLook row = LookAt(look);
            return row.ReplacementIsDyed && stockSuit != null
                && (stockSuit == ReplacementSuitFor(look, false) || stockSuit == ReplacementSuitFor(look, true)) ? row.UiRgb : (int?)null;
        }

        private static string SuitName(RaceSuitStyle style, bool female, string variant)
        {
            string suit = style == RaceSuitStyle.Base ? "default" : style.ToString().ToLowerInvariant();
            return suit + (female ? "_female_" : "_male_") + variant;
        }

        /// <summary>True for any kerbal-on-EVA part, also one of a suit this table does not
        /// know, by the name prefix all of stock's share.</summary>
        internal static bool IsKerbalEvaPartName(string partName)
        {
            return partName != null && partName.StartsWith(EvaPartPrefix, StringComparison.Ordinal);
        }

        /// <summary>One of the kerbal parts stock and its expansions have.</summary>
        internal static bool IsStockKerbalPart(string partName)
        {
            return Array.Exists(Looks, look => look.MaleEvaPart == partName || look.FemaleEvaPart == partName);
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
