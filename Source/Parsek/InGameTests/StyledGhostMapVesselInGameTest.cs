using System;
using System.Collections;
using System.Globalization;
using Parsek.InGameTests.Helpers;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The color of a foreign lane's map vessel (<see cref="GhostMapVessels.ApplyOrbitStyle"/>) against
    /// stock, which colors every orbit renderer in its first frame. Needs no race save.
    /// </summary>
    public class StyledGhostMapVesselInGameTest
    {
        private const string Tag = "TestRunner";

        [InGameTest(Category = "GhostMap", Scene = GameScenes.FLIGHT,
            Description = "A ghost map vessel with a style, asked for its color once a frame as a lane does, has the style's color after three frames, in the map and after it, and a name that begins with the ghost prefix; one without a style keeps stock's color")]
        public IEnumerator StyledGhostMapVesselKeepsColor()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.mainBody == null || MapView.MapIsEnabled)
            {
                InGameAssert.Skip("Needs an active vessel with a main body in FLIGHT, not in the map");
                yield break;
            }
            CelestialBody body = active.mainBody;
            var style = new PlaybackTrajectoryStyle(new Color(0.1f, 0.6f, 0.9f, 1f), "Ana - ");
            string suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
            var ghosts = new Vessel[2];
            var pids = new uint[2];
            var witnesses = new ForeignGhostPoseWitness[2];
            IForeignGhostPose prior = null;
            bool registered = false;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    witnesses[i] = new ForeignGhostPoseWitness(new GhostMapVesselOwner("style-test", "style-" + i + "-" + suffix), body,
                        active.latitude, active.longitude + 0.01 * (i + 1), active.altitude + 1000.0);
                    if (i == 0)
                    {
                        prior = GhostMapVessels.RegisterForeignPoseProvider(witnesses[0]);
                        registered = true;
                    }
                    InGameAssert.IsTrue(witnesses[i].TryBuildVessel(
                        GhostMapPresence.ComposeGhostVesselName("Styled " + suffix, i == 0 ? style : null),
                        Planetarium.GetUniversalTime(), "StyledGhostMapVesselKeepsColor", out GhostMapVesselLoad load), "The map vessel must load");
                    ghosts[i] = load.Vessel;
                    pids[i] = load.Vessel.persistentId;
                }
                InGameAssert.AreEqual("Ghost: Ana - Styled " + suffix, ghosts[0].vesselName, "The rival's name comes after the ghost prefix");

                foreach (string where in new[] { "flight", "map", "flight again" })
                {
                    if (where == "map")
                        MapView.EnterMapView();
                    else if (where == "flight again")
                        MapView.ExitMapView();
                    for (int frame = 0; frame < 3; frame++)
                    {
                        yield return null;
                        GhostMapVessels.ApplyOrbitStyle(ghosts[0], style);
                        GhostMapVessels.ApplyOrbitStyle(ghosts[1], null);
                    }
                    yield return null;
                    InGameAssert.AreEqual(where == "map", MapView.MapIsEnabled, where + ": the view");
                    InGameAssert.IsTrue(ghosts[0].orbitRenderer.nodeColor == style.Color,
                        where + ": the styled ghost has its color, got " + ghosts[0].orbitRenderer.nodeColor);
                    InGameAssert.IsTrue(ghosts[1].orbitRenderer.nodeColor == new Color(0.71f, 0.71f, 0.71f, 1f),
                        where + ": the other keeps stock's, got " + ghosts[1].orbitRenderer.nodeColor);
                }
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "StyledGhostMapVesselKeepsColor: styled={0} other={1}", ghosts[0].orbitRenderer.nodeColor, ghosts[1].orbitRenderer.nodeColor));
            }
            finally
            {
                if (MapView.MapIsEnabled)
                    MapView.ExitMapView();
                for (int i = 0; i < 2; i++)
                    ForeignGhostPoseWitness.RemoveVessel(ghosts[i], pids[i], Tag);
                GhostMapVessels.UnregisterForeignPoseProvider(witnesses[0]);
                if (registered && prior != null)
                    GhostMapVessels.RegisterForeignPoseProvider(prior);
            }
        }
    }
}
