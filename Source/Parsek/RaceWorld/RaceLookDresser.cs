using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Dresses the kerbals of a rival's ghost in the rival's look (design 7.4), whatever suit the
    /// recording names: every race kerbal wears its player's look. The vintage and the future part come
    /// in another color of their suit than the look's. Where the look's expansion is
    /// missing here, the kerbal is stock's base one in another of stock's own colors
    /// (<see cref="RaceLookTable.ReplacementSuitFor"/>). A suit is put on the way stock puts it on a kerbal
    /// going outside (<c>KerbalEVA.SetDefaultTextures</c>, decompiled, KSP 1.12.5: main texture and
    /// bump map of helmet, body and neck ring), and dyed where the look asks for it. One dresser serves every ghost of its look.
    /// </summary>
    internal sealed class RaceLookDresser : IGhostPartDresser
    {
        private const string Tag = "RaceLooks";
        private const string BumpMap = "_BumpMap";

        private readonly int look;
        private readonly Func<string, bool> isInstalled;

        /// <param name="isInstalled">Whether a part is installed here; null asks the game.</param>
        internal RaceLookDresser(int look, Func<string, bool> isInstalled = null)
        {
            this.look = look;
            this.isInstalled = isInstalled ?? GhostVisualBuilder.IsPartInstalled;
        }

        internal int Look => look;

        public string SubstitutePartName(string recordedPartName)
        {
            string part = DecideSubstitute(recordedPartName, look, isInstalled);
            if (part != null)
                ParsekLog.VerboseRateLimited(Tag, "ghost-dressed-" + look + part,
                    "Ghost kerbal: look=" + look + " recorded=" + recordedPartName + " part=" + part
                    + " suit=" + (SuitToPutOn(part, look) ?? "the part's own"), 60.0);
            return part;
        }

        /// <summary>The kerbal part to build for a recorded part: the look's own where this install has
        /// it, else the base one. Null for a part that is no kerbal.</summary>
        internal static string DecideSubstitute(string recorded, int look, Func<string, bool> isInstalled)
        {
            if (!RaceLookTable.IsKerbalEvaPartName(recorded))
                return null;
            bool female = RaceLookTable.IsFemaleEvaPartName(recorded);
            string own = RaceLookTable.EvaPartFor(look, female);
            return isInstalled(own) ? own : RaceLookTable.BasePartFor(RaceLookTable.LookAt(look).Suit, female);
        }

        /// <summary>The stock suit the built part has to be given, null when it wears the look as it is.</summary>
        internal static string SuitToPutOn(string part, int look)
        {
            if (!RaceLookTable.IsKerbalEvaPartName(part))
                return null;
            bool female = RaceLookTable.IsFemaleEvaPartName(part);
            if (part != RaceLookTable.EvaPartFor(look, female))
                return RaceLookTable.ReplacementSuitFor(look, female);
            return RaceLookTable.PartWearsSuit(look) ? null : RaceLookTable.StockSuitFor(look, female);
        }

        public Material[] DressMaterials(string partName, Part prefab, Renderer source, Material[] materials,
            GhostAssetOwner owner)
        {
            string suit = SuitToPutOn(partName, look);
            return suit == null ? null : PutOn(suit, look, prefab, source, materials, owner);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Material[] PutOn(string suit, int look, Part prefab, Renderer source, Material[] materials,
            GhostAssetOwner owner)
        {
            KerbalEVA kerbal = prefab.FindModuleImplementing<KerbalEVA>();
            if (kerbal == null || materials.Length == 0 || materials[0] == null
                || (source != kerbal.helmetMesh && source != kerbal.bodyMesh && source != kerbal.neckringMesh))
                return null;
            SuitCombo stock = StockSuit(suit);
            if (stock == null || stock.defaultSuitTexture == null)
            {
                ParsekLog.WarnRateLimited(Tag, "suit-missing-" + suit,
                    "Stock suit missing: " + suit + ", the kerbal keeps the suit of its part");
                return null;
            }
            // Stock dresses Renderer.material, the first one.
            Material dressed = owner.Copy(materials[0]);
            PutOn(dressed, stock, look);
            materials[0] = dressed;
            return materials;
        }

        /// <summary>Makes a kerbal's cloth that of a stock suit, as a player of this look wears it.</summary>
        internal static void PutOn(Material cloth, SuitCombo suit, int look)
        {
            cloth.mainTexture = suit.defaultSuitTexture;
            cloth.SetTexture(BumpMap, suit.defaultNormalTexture);
            RaceSuitDye.Dye(cloth, suit.name, look);
        }

        /// <summary>One of the suits the game itself brings, by name; null when it has none of that name.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static SuitCombo StockSuit(string name)
        {
            List<SuitCombo> suits = GameDatabase.Instance.GetComponent<SuitCombos>()?.StockCombos;
            return suits?.Find(s => s != null && s.name == name);
        }
    }
}
