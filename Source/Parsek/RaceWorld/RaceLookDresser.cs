using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Dresses the kerbals of a rival's ghost in the rival's look (design 7.4), whatever suit the
    /// recording names: every race kerbal wears its player's look. Where the look's expansion is
    /// missing here, the kerbal is stock's base one in another of stock's own colors
    /// (<see cref="RaceLookTable.ReplacementSuitFor"/>), put on the way stock puts it on a kerbal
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
            return part == RaceLookTable.EvaPartFor(look, female) ? null : RaceLookTable.ReplacementSuitFor(look, female);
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
                    "Stock suit missing: " + suit + ", the kerbal keeps the base suit");
                return null;
            }
            // Stock dresses Renderer.material, the first one.
            Material dressed = owner.Copy(materials[0]);
            dressed.mainTexture = stock.defaultSuitTexture;
            dressed.SetTexture(BumpMap, stock.defaultNormalTexture);
            Dye(dressed, suit, look);
            materials[0] = dressed;
            return materials;
        }

        /// <summary>
        /// Gives a suit's material the look's color. The texture is multiplied by it, so the suit's stripes and
        /// details stay (seen in spike S3); face, eyes and hair have materials of their own.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Dye(Material cloth, string suit, int look)
        {
            int? dye = RaceLookTable.DyeOf(suit, look);
            if (dye == null || cloth == null)
                return false;
            cloth.color = ColorOf(dye.Value);
            return true;
        }

        internal static Color ColorOf(int rgb)
        {
            return new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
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
