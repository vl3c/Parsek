using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>GhostVisuals</c>: <see cref="RaceLookDresser"/> on real kerbal parts and stock's
    /// real suits, which only a running game has.
    /// </summary>
    public class RaceLookDresserInGameTests
    {
        private readonly InGameTestRunner runner;

        public RaceLookDresserInGameTests(InGameTestRunner runner) { this.runner = runner; }

        [InGameTest(Category = "GhostVisuals", Scene = GameScenes.FLIGHT,
            Description = "R5-08: every recorded kerbal, in each race look, with the installed suits and as if no expansion were installed, builds a ghost that draws stock's suit of that look, dyed where the look asks for it; the copies go with the ghost and the prefabs keep theirs")]
        public IEnumerator EvaGhostDressedForEachLook()
        {
            string[] recorded = Enumerable.Range(0, RaceLookTable.LookCount)
                .SelectMany(l => new[] { RaceLookTable.EvaPartFor(l, false), RaceLookTable.EvaPartFor(l, true) })
                .ToArray();
            var prefabTextures = new Dictionary<Material, Texture>();
            foreach (string part in recorded)
            {
                Material body = GhostMaterialDressingInGameTests.PrefabBody(part)?.sharedMaterial;
                if (body != null) prefabTextures[body] = body.mainTexture;
            }

            int ownSuit = 0, replaced = 0, dyed = 0;
            var copies = new List<Material>();
            var roots = new List<GameObject>();
            Recording rec = GhostMaterialDressingInGameTests.BuildRecording(recorded);
            try
            {
                foreach (bool baseGameOnly in new[] { false, true })
                    for (int look = 0; look < RaceLookTable.LookCount; look++)
                    {
                        var dresser = baseGameOnly
                            ? new RaceLookDresser(look, p => p == RaceLookTable.BasePartFor(RaceSuitStyle.Base, false)
                                || p == RaceLookTable.BasePartFor(RaceSuitStyle.Base, true)
                                || p == RaceLookTable.BasePartFor(RaceSuitStyle.Slim, false)
                                || p == RaceLookTable.BasePartFor(RaceSuitStyle.Slim, true))
                            : new RaceLookDresser(look);
                        GhostBuildResult ghost = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(
                            rec, "ParsekTest_Look" + look, new GhostBuildOptions(dresser));
                        InGameAssert.IsTrue(ghost != null && ghost.root != null, $"look {look} baseGameOnly={baseGameOnly}: no ghost");
                        runner.TrackForCleanup(ghost.root);
                        roots.Add(ghost.root);

                        for (int i = 0; i < recorded.Length; i++)
                        {
                            bool female = RaceLookTable.IsFemaleEvaPartName(recorded[i]);
                            string built = dresser.SubstitutePartName(recorded[i]);
                            string instead = RaceLookDresser.SuitToPutOn(built, look);
                            string name = instead ?? RaceLookTable.StockSuitFor(look, female);
                            string where = $"look {look} baseGameOnly={baseGameOnly} recorded={recorded[i]} built={built} suit={name}";
                            SuitCombo suit = RaceLookDresser.StockSuit(name);
                            InGameAssert.IsTrue(suit != null && suit.defaultSuitTexture != null
                                && suit.defaultNormalTexture != null, where + ": stock has no such suit");
                            InGameAssert.AreEqual(female ? "Female" : "Male", suit.gender, where);

                            SkinnedMeshRenderer prefabBody = GhostMaterialDressingInGameTests.PrefabBody(built);
                            InGameAssert.IsTrue(prefabBody != null, where + ": the built part has no body mesh");
                            Material drawn = GhostMaterialDressingInGameTests.Body(ghost.root, i, prefabBody).sharedMaterials[0];
                            InGameAssert.IsTrue(drawn.mainTexture == suit.defaultSuitTexture,
                                where + ": the body draws " + drawn.mainTexture?.name + ", not " + suit.defaultSuitTexture.name);
                            if (instead == null)
                            {
                                ownSuit++;
                                continue;
                            }
                            InGameAssert.IsTrue(drawn.GetTexture("_BumpMap") == suit.defaultNormalTexture,
                                where + ": the body has another suit's bump map");
                            int? dye = RaceLookTable.DyeOf(instead, look);
                            InGameAssert.IsTrue(drawn.color == (dye.HasValue ? RaceLookDresser.ColorOf(dye.Value) : prefabBody.sharedMaterial.color),
                                where + ": the body has the color " + drawn.color);
                            dyed += dye.HasValue ? 1 : 0;
                            InGameAssert.IsTrue(drawn != prefabBody.sharedMaterial, where + ": the prefab's own material was dressed");
                            copies.Add(drawn);
                            replaced++;
                        }
                        yield return null;
                    }

                foreach (GameObject root in roots) Object.Destroy(root);
                roots.Clear();
                for (int i = 0; i < 3; i++) yield return null;
                int left = copies.Count(m => m != null);
                int changed = prefabTextures.Count(p => p.Key == null || p.Key.mainTexture != p.Value);
                string summary = $"RaceLookDresser: ownSuit={ownSuit} replaced={replaced} dyed={dyed} copiesLeft={left} prefabsChanged={changed}";
                ParsekLog.Info("InGameTest", summary);
                InGameAssert.IsTrue(replaced >= 2 * recorded.Length, "too few replaced suits: " + summary);
                InGameAssert.IsTrue(left == 0 && changed == 0, summary);
            }
            finally
            {
                foreach (GameObject root in roots)
                    if (root != null) Object.Destroy(root);
            }
        }
    }
}
