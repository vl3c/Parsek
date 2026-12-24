using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>RaceLooks</c> (Space Center): the player's own kerbals wear his race look. Only
    /// the live game has stock's roster, its events and its rule for a suit whose expansion is
    /// missing. Runs in any save: the cell runs a dresser of its own on the loaded roster, with a
    /// running race's own stopped meanwhile, and puts every kerbal back.
    /// </summary>
    public class RaceLooksInGameTests
    {
        private struct Worn
        {
            internal ProtoCrewMember.KerbalSuit Suit;
            internal string Combo, Texture, Normal, Sprite;

            internal static Worn Of(ProtoCrewMember k) => new Worn
            {
                Suit = k.suit, Combo = k.ComboId, Texture = k.SuitTexturePath,
                Normal = k.NormalTexturePath, Sprite = k.SpritePath,
            };

            internal void PutBack(ProtoCrewMember k)
            {
                k.suit = Suit;
                k.ComboId = Combo;
                k.SuitTexturePath = Texture;
                k.NormalTexturePath = Normal;
                k.SpritePath = Sprite;
            }
        }

        [InGameTest(Category = "RaceLooks", Scene = GameScenes.SPACECENTER,
            Description = "R5-11: for each race look the whole crew wears it after a dress pass and again after a save and load of the kerbal, a second pass changes nobody, another suit is replaced, a new crew kerbal and a hired applicant are dressed as they join, applicants and tourists are not, and a stopped dresser dresses nobody; the suit that stands in for a missing expansion's is dyed when stock puts it on a kerbal going outside, and no other")]
        public void OwnCrewWearsTheLook()
        {
            KerbalRoster roster = HighLogic.CurrentGame.CrewRoster;
            RaceSession race = RaceSession.Current;
            if (race != null && race.Look >= 0)
                AssertCrewWears(roster, race.Look, "in the running race");
            // It follows the same events and would dress the kerbals back.
            race?.Looks.Stop();
            var before = new List<KeyValuePair<ProtoCrewMember, Worn>>();
            for (int i = 0; i < roster.Count; i++)
                before.Add(new KeyValuePair<ProtoCrewMember, Worn>(roster[i], Worn.Of(roster[i])));
            var added = new List<ProtoCrewMember>();
            int looks = 0, dressed = 0, joined = 0, dyed = 0;
            using (SuppressionGuard.Crew())
            try
            {
                for (int look = 0; look < RaceLookTable.LookCount; look++)
                {
                    var dresser = new RaceLooks(look);
                    dresser.Start();
                    try
                    {
                        dressed += AssertCrewWears(roster, look, "after the first pass");
                        InGameAssert.AreEqual(look, (new RaceOwnSuits().OptionsFor(0, null)?.Dresser as RaceLookDresser)?.Look ?? -1,
                            $"look {look}: the player's own ghosts wear it too");
                        InGameAssert.AreEqual(0, dresser.DressCrew(roster.Crew), $"look {look}: a second pass must change nobody");

                        ProtoCrewMember crew = Add(roster, added, ProtoCrewMember.KerbalType.Crew);
                        AssertWears(crew, look, "a new crew kerbal");
                        ProtoCrewMember applicant = Add(roster, added, ProtoCrewMember.KerbalType.Applicant);
                        ProtoCrewMember tourist = Add(roster, added, ProtoCrewMember.KerbalType.Tourist);
                        Worn asApplicant = Worn.Of(applicant), asTourist = Worn.Of(tourist);
                        dresser.DressCrew(roster.Crew);
                        InGameAssert.AreEqual(asApplicant, Worn.Of(applicant), $"look {look}: an applicant keeps his suit");
                        InGameAssert.AreEqual(asTourist, Worn.Of(tourist), $"look {look}: a tourist keeps his suit");
                        applicant.type = ProtoCrewMember.KerbalType.Crew;
                        AssertWears(applicant, look, "a hired applicant");
                        joined += 2;

                        int other = (look + 1) % 2;
                        crew.suit = RaceLooks.StockSuitOf(RaceLookTable.LookAt(other).Suit);
                        crew.ComboId = RaceLookTable.StockSuitFor(other, false);
                        applicant.SuitTexturePath = "Parsek/None";
                        InGameAssert.AreEqual(2, dresser.DressCrew(roster.Crew), $"look {look}: two kerbals wear another suit");
                        AssertWears(crew, look, "a kerbal given another suit");
                        AssertWears(applicant, look, "a kerbal given a texture");
                        AssertSurvivesSave(crew, look);
                        dyed += AssertDyedOutside(crew, look, true);
                    }
                    finally
                    {
                        dresser.Stop();
                    }
                    InGameAssert.IsNull(RaceLooks.OwnGhosts, $"look {look}: a stopped dresser must dress no ghost");
                    ProtoCrewMember later = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Applicant);
                    added.Add(later);
                    Worn fresh = Worn.Of(later);
                    later.type = ProtoCrewMember.KerbalType.Crew;
                    InGameAssert.AreEqual(fresh, Worn.Of(later), $"look {look}: a stopped dresser must dress nobody");
                    AssertDyedOutside(added[0], look, false);
                    looks++;
                }
            }
            finally
            {
                foreach (ProtoCrewMember kerbal in added)
                    roster.Remove(kerbal);
                foreach (KeyValuePair<ProtoCrewMember, Worn> pair in before)
                    pair.Value.PutBack(pair.Key);
                race?.Looks.Start();
            }
            ParsekLog.Info("InGameTest", $"RaceLooks: looks={looks} crewDressed={dressed} joined={joined} raceLook={race?.Look ?? -1} dyed={dyed}");
        }

        private static ProtoCrewMember Add(KerbalRoster roster, List<ProtoCrewMember> added, ProtoCrewMember.KerbalType type)
        {
            ProtoCrewMember kerbal = roster.GetNewKerbal(type);
            added.Add(kerbal);
            return kerbal;
        }

        private static int AssertCrewWears(KerbalRoster roster, int look, string when)
        {
            int crew = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i].type != ProtoCrewMember.KerbalType.Crew) continue;
                AssertWears(roster[i], look, when);
                crew++;
            }
            return crew;
        }

        private static void AssertWears(ProtoCrewMember kerbal, int look, string what)
        {
            bool female = kerbal.gender == ProtoCrewMember.Gender.Female;
            ProtoCrewMember.KerbalSuit own = RaceLooks.StockSuitOf(RaceLookTable.LookAt(look).Suit);
            bool installed = Expansions.ExpansionsLoader.IsExpansionKerbalSuitInstalled(own);
            string expected = installed ? RaceLookTable.StockSuitFor(look, female) : RaceLookTable.ReplacementSuitFor(look, female);
            InGameAssert.AreEqual(installed ? own : ProtoCrewMember.KerbalSuit.Default, kerbal.suit,
                $"look {look}, {what} ({kerbal.name}): suit");
            InGameAssert.AreEqual(expected, kerbal.ComboId, $"look {look}, {what} ({kerbal.name}): stock suit name");
            InGameAssert.IsTrue(kerbal.SuitTexturePath == null && kerbal.NormalTexturePath == null && kerbal.SpritePath == null,
                $"look {look}, {what} ({kerbal.name}): still has a texture of its own");
            InGameAssert.IsNotNull(RaceLookDresser.StockSuit(expected), $"look {look}: stock has no suit '{expected}'");
            InGameAssert.AreEqual(RaceLookTable.EvaPartFor(installed ? look : 0, female), kerbal.GetKerbalEVAPartName(),
                $"look {look}, {what} ({kerbal.name}): the part stock sends outside");
        }

        /// <summary>
        /// Lets stock put the kerbal's suit on copies of a kerbal part's materials, as it does when he goes outside,
        /// in the look's own suit and in the one that stands in for it on an install without the expansion.
        /// </summary>
        private static int AssertDyedOutside(ProtoCrewMember kerbal, int look, bool dressing)
        {
            bool female = kerbal.gender == ProtoCrewMember.Gender.Female;
            KerbalEVA prefab = PartLoader.getPartInfoByName(RaceLookTable.BasePartFor(RaceSuitStyle.Base, female)).partPrefab
                .FindModuleImplementing<KerbalEVA>();
            string worn = kerbal.ComboId;
            int dyed = 0;
            foreach (string suit in new[] { RaceLookTable.StockSuitFor(look, female), RaceLookTable.ReplacementSuitFor(look, female) })
            {
                if (suit == null || RaceLookDresser.StockSuit(suit) == null)
                    continue;
                var cloth = new[] { new Material(prefab.helmetMesh.sharedMaterial), new Material(prefab.bodyMesh.sharedMaterial),
                    new Material(prefab.neckringMesh.sharedMaterial) };
                Color[] before = System.Array.ConvertAll(cloth, m => m.color);
                try
                {
                    kerbal.ComboId = suit;
                    AccessTools.Method(typeof(KerbalEVA), "SetDefaultTextures")
                        .Invoke(prefab, new object[] { kerbal, cloth[0], cloth[1], cloth[2] });
                    int? dye = dressing ? RaceLookTable.DyeOf(suit, look) : null;
                    for (int i = 0; i < cloth.Length; i++)
                    {
                        InGameAssert.IsTrue(cloth[i].mainTexture == RaceLookDresser.StockSuit(suit).defaultSuitTexture,
                            $"look {look} suit {suit}: stock put another texture on material {i}");
                        InGameAssert.IsTrue(cloth[i].color == (dye.HasValue ? RaceSuitDye.ColorOf(dye.Value) : before[i]),
                            $"look {look} suit {suit} dressing={dressing}: material {i} has the color {cloth[i].color}");
                        dyed += dye.HasValue ? 1 : 0;
                    }
                }
                finally
                {
                    kerbal.ComboId = worn;
                    foreach (Material m in cloth)
                        Object.Destroy(m);
                }
            }
            return dyed;
        }

        /// <summary>A kerbal in the look saves and loads as one, so the next load changes nobody.</summary>
        private static void AssertSurvivesSave(ProtoCrewMember kerbal, int look)
        {
            var node = new ConfigNode("KERBAL");
            kerbal.Save(node);
            var loaded = new ProtoCrewMember(HighLogic.CurrentGame.Mode, node);
            AssertWears(loaded, look, "saved and loaded");
        }
    }
}
