using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>The grass plates under the buildings (multiplayer R2-16).</summary>
    public partial class RaceSitesInGameTests
    {
        // Every one of the space center's buildings stands on some.
        private const int FewestPlates = 9;

        [InGameTest(Category = "RaceSites", Scene = GameScenes.SPACECENTER,
            Description = "In a race save the grass under the buildings of every space center has its own site's colour, "
                + "and stock's own at the stock KSC.")]
        public void GrassPlates()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            foreach (SiteRow site in Rows)
                CheckGrass(site == HomeSite ? SpaceCenter.Instance.GetComponentInParent<PQSCity>().gameObject : Copy(site.SiteSlot), site);
        }

        [InGameTest(Category = "RaceSitesStock", Scene = GameScenes.SPACECENTER,
            Description = "In a single-player save the grass under the buildings has stock's own colour, whatever race was "
                + "played before it.")]
        public void GrassPlatesWhenStock()
        {
            if (RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a single-player save");
                return;
            }
            CheckGrass(SpaceCenter.Instance.GetComponentInParent<PQSCity>().gameObject, Rows[0]);
        }

        private static void CheckGrass(GameObject center, SiteRow site)
        {
            var laid = new MaterialPropertyBlock();
            string wrong = null;
            Color last = Color.clear;
            int plates = RaceSitesWorld.ForEachPlate(center, (r, i) =>
            {
                r.GetPropertyBlock(laid, i);
                Color want = RaceSitesWorld.Tinted(r.sharedMaterials[i].GetColor(RaceSitesWorld.GrassColor), site);
                last = laid.GetColor(RaceSitesWorld.GrassColor);
                bool right = site.HasGrassTint
                    ? Mathf.Abs(last.r - want.r) + Mathf.Abs(last.g - want.g) + Mathf.Abs(last.b - want.b) < 0.003f
                    : laid.isEmpty;
                if (!right && wrong == null)
                    wrong = r.name + " has " + last + ", want " + (site.HasGrassTint ? want.ToString() : "nothing laid over it");
            });
            ParsekLog.Info(Tag, "Grass: slot=" + site.SiteSlot + " on " + center.name + " plates=" + plates + " last=" + last);
            InGameAssert.IsTrue(plates >= FewestPlates, "grass plates at site " + site.SiteSlot + ": " + plates);
            InGameAssert.IsTrue(wrong == null, "the grass at site " + site.SiteSlot + ": " + wrong);
        }
    }
}
