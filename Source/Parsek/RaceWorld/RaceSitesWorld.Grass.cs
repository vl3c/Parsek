using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;
using Upgradeables;

namespace Parsek
{
    /// <summary>
    /// This file: the grass plates. Every building of the space center stands on a plate of grass that is
    /// part of its model and coloured for the stock KSC's ground; at another site it takes that ground's
    /// colour (<see cref="SiteRow.HasGrassTint"/>).
    ///
    /// <para>The plates' materials have a colour of their own for the grass, apart from the paving's, so
    /// nothing else on them changes. It is laid over the material on each renderer and the material itself
    /// is left alone: stock's buildings and the copies all share it.</para>
    /// </summary>
    internal sealed partial class RaceSitesWorld
    {
        private const string GrassTag = "RaceSites";

        internal const string GrassColor = "_GrassColor";

        private void StartTintingHome()
        {
            LogTinted(city.gameObject, standingAt, TintGrass(city.gameObject, standingAt));
            // Stock puts a new model in a building's place whenever a game is loaded or the building is
            // upgraded, and then says so (decompiled UpgradeableObject.setLevel).
            GameEvents.OnUpgradeableObjLevelChange.Add(TintNewBuilding);
        }

        private void StopTintingHome(GameObject moved)
        {
            GameEvents.OnUpgradeableObjLevelChange.Remove(TintNewBuilding);
            ForEachPlate(moved, (r, i) => r.SetPropertyBlock(null, i));
        }

        internal void TintNewBuilding(UpgradeableObject building, int level)
        {
            if (city != null && building != null)
                TintIfPartOfTheCity(building);
        }

        /// <summary>
        /// The Unity calls of <see cref="TintNewBuilding"/>, apart: a unit test runs that one, and on
        /// Windows .NET a method that calls Unity cannot even be compiled outside the game.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TintIfPartOfTheCity(UpgradeableObject building)
        {
            Transform model = building.FacilityTransform;
            if (model == null || !model.IsChildOf(city.transform))
                return;
            int plates = TintGrass(model.gameObject, standingAt);
            // Every visit to the Space Center brings each building again.
            ParsekLog.VerboseRateLimited(GrassTag, "grass-new-building", "Grass tinted on a new model: building="
                + building.name + " plates=" + plates, 30.0);
        }

        private static int TintGrass(GameObject root, SiteRow site)
        {
            if (!site.HasGrassTint)
                return 0;
            var block = new MaterialPropertyBlock();
            return ForEachPlate(root, (r, i) =>
            {
                block.SetColor(GrassColor, Tinted(r.sharedMaterials[i].GetColor(GrassColor), site));
                r.SetPropertyBlock(block, i);
            });
        }

        private static void LogTinted(GameObject root, SiteRow site, int plates)
        {
            if (site.HasGrassTint)
                ParsekLog.Verbose(GrassTag, string.Format(CultureInfo.InvariantCulture,
                    "Grass tinted: slot={0} on={1} plates={2}", site.SiteSlot, root.name, plates));
        }

        internal static Color Tinted(Color stock, SiteRow site)
            => new Color(stock.r * site.GrassRed, stock.g * site.GrassGreen, stock.b * site.GrassBlue, stock.a);

        /// <summary>Calls <paramref name="act"/> with the renderer and the material's index for every
        /// plate under <paramref name="root"/>, hidden ones included, and counts them.</summary>
        internal static int ForEachPlate(GameObject root, System.Action<Renderer, int> act)
        {
            int plates = 0;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    if (materials[i] != null && materials[i].HasProperty(GrassColor))
                    {
                        act(r, i);
                        plates++;
                    }
            }
            return plates;
        }
    }
}
