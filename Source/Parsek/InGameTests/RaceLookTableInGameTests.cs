using System.Collections.Generic;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>GhostVisuals</c>: <see cref="RaceLookTable"/> names stock kerbal parts from a
    /// list of its own; only a running game has stock's answer and the loaded parts.
    /// </summary>
    public class RaceLookTableInGameTests
    {
        [InGameTest(Category = "GhostVisuals", Scene = GameScenes.FLIGHT,
            Description = "R5-07: each race look's kerbal parts are the ones stock picks for that suit and gender, the base-game ones are loaded, and the name rules match exactly the loaded kerbal parts")]
        public void RaceLookPartsMatchStock()
        {
            int ownSuit = 0, replaced = 0;
            for (int look = 0; look < RaceLookTable.LookCount; look++)
            {
                RaceLook row = RaceLookTable.LookAt(look);
                ProtoCrewMember.KerbalSuit suit = StockSuit(row.Suit);
                bool installed = Expansions.ExpansionsLoader.IsExpansionKerbalSuitInstalled(suit);
                InGameAssert.IsTrue(installed || row.Needs != RaceSuitExpansion.None,
                    $"look {look} needs no expansion, but stock says its suit {suit} is not installed");
                foreach (bool female in new[] { false, true })
                {
                    string part = RaceLookTable.EvaPartFor(look, female);
                    string basePart = RaceLookTable.BasePartFor(row.Suit, female);
                    InGameAssert.IsNotNull(PartLoader.getPartInfoByName(basePart)?.partPrefab,
                        $"look {look} female={female}: base-game part '{basePart}' is not loaded");
                    InGameAssert.AreEqual(installed, GhostVisualBuilder.IsPartInstalled(part),
                        $"look {look} female={female}: stock says suit {suit} installed={installed}, the ghost builder's lookup of '{part}' disagrees");
                    if (!installed)
                    {
                        replaced++;
                        continue;
                    }

                    // Never enters a roster: the constructor and the two setters only set fields.
                    var kerbal = new ProtoCrewMember(ProtoCrewMember.KerbalType.Unowned, "ParsekTest Look")
                    {
                        gender = female ? ProtoCrewMember.Gender.Female : ProtoCrewMember.Gender.Male,
                        suit = suit,
                    };
                    InGameAssert.AreEqual(kerbal.GetKerbalEVAPartName(), part,
                        $"look {look} female={female}: the table's part is not stock's for suit {suit}");
                    InGameAssert.IsNotNull(PartLoader.getPartInfoByName(part)?.partPrefab,
                        $"look {look} female={female}: part '{part}' is not loaded");
                    ownSuit++;
                }
            }

            var kerbalParts = new HashSet<string>();
            int femaleParts = 0;
            foreach (AvailablePart info in PartLoader.LoadedPartsList)
            {
                // Stock lists the kerbals of a missing expansion too, never set up.
                if (info?.partPrefab == null || !GhostVisualBuilder.IsSetUp(info.partPrefab)) continue;
                bool isKerbal = info.partPrefab.FindModuleImplementing<KerbalEVA>() != null;
                InGameAssert.AreEqual(isKerbal, RaceLookTable.IsKerbalEvaPartName(info.name),
                    $"part '{info.name}': has a KerbalEVA module is {isKerbal}, the name rule disagrees");
                if (!isKerbal || !kerbalParts.Add(info.name)) continue;
                if (RaceLookTable.IsFemaleEvaPartName(info.name)) femaleParts++;
            }
            InGameAssert.AreEqual(kerbalParts.Count, femaleParts * 2,
                $"{femaleParts} of {kerbalParts.Count} kerbal parts read as female, expected half");

            ParsekLog.Info("InGameTest",
                $"RaceLookParts: ownSuit={ownSuit} replaced={replaced} kerbalParts={kerbalParts.Count} femaleParts={femaleParts}");
        }

        private static ProtoCrewMember.KerbalSuit StockSuit(RaceSuitStyle style)
        {
            switch (style)
            {
                case RaceSuitStyle.Slim: return ProtoCrewMember.KerbalSuit.Slim;
                case RaceSuitStyle.Vintage: return ProtoCrewMember.KerbalSuit.Vintage;
                case RaceSuitStyle.Future: return ProtoCrewMember.KerbalSuit.Future;
                default: return ProtoCrewMember.KerbalSuit.Default;
            }
        }
    }
}
