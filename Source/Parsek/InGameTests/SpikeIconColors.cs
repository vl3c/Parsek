using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>Branch mp/spike-icon-colors only, never merged: a picture of the four player colors beside an own ghost.</summary>
    public class SpikeIconColors
    {
        private sealed class Orbits : IForeignGhostPose
        {
            internal readonly Dictionary<string, Orbit> ById = new Dictionary<string, Orbit>();

            public bool TryGetPose(GhostMapVesselOwner owner, double ut, out ForeignGhostPose pose)
            {
                pose = default(ForeignGhostPose);
                if (owner.RecordingId == null || !ById.TryGetValue(owner.RecordingId, out Orbit orbit))
                    return false;
                pose = new ForeignGhostPose(GhostIconPoseKind.Tail, orbit.referenceBody, orbit.getRelativePositionAtUT(ut).xzy, ut);
                return true;
            }
        }

        [InGameTest(Category = "SpikeIconColors", Scene = GameScenes.TRACKSTATION, Description = "A picture of the four player colors beside an own ghost")]
        public IEnumerator Picture()
        {
            CelestialBody body = FlightGlobals.GetHomeBody();
            string[] names = { "Ana", "Bo", "Cleo", "Dan" };
            var lane = new Orbits();
            var ghosts = new List<Vessel>();
            var styles = new List<PlaybackTrajectoryStyle>();
            GhostMapVessels.RegisterForeignPoseProvider(lane);
            try
            {
                double now = Planetarium.GetUniversalTime();
                for (int i = 0; i < 6; i++)
                {
                    // The last two are the player's own, grey, on both sides of the row.
                    PlaybackTrajectoryStyle style = i < 4
                        ? new PlaybackTrajectoryStyle(RaceSuitDye.ColorOf(RaceLookTable.LookAt(i).UiRgb), names[i] + ": ")
                        : null;
                    var orbit = new Orbit(10.0, 0.0, body.Radius + 500000.0 + 130000.0 * i, 0.0, 0.0, 0.5 + 0.35 * i, now, body);
                    var owner = new GhostMapVesselOwner("spike", "spike-" + i, style);
                    lane.ById[owner.RecordingId] = orbit;
                    InGameAssert.IsTrue(GhostMapVessels.TryLoadGhostProtoVessel(orbit, GhostMapPresence.ComposeGhostVesselName("Kerbal X", style),
                        i == 1 ? VesselType.Station : i == 2 ? VesselType.Probe : i == 3 ? VesselType.Lander : VesselType.Ship, owner, "spike",
                        out GhostMapVesselLoad load), "The map vessel must load");
                    ghosts.Add(load.Vessel);
                    styles.Add(style);
                }
                PlanetariumCamera.fetch.SetTarget(body.MapObject);
                PlanetariumCamera.fetch.camPitch = 1.2f;
                PlanetariumCamera.fetch.SetDistance((float)(4500000.0 * ScaledSpace.InverseScaleFactor));
                string path = Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "Screenshots"), "icon-colors.png");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (File.Exists(path))
                    File.Delete(path);
                float start = Time.realtimeSinceStartup;
                bool taken = false;
                while (Time.realtimeSinceStartup < start + 10f)
                {
                    for (int i = 0; i < ghosts.Count; i++)
                        GhostMapVessels.ApplyOrbitStyle(ghosts[i], styles[i]);
                    if (!taken && Time.realtimeSinceStartup > start + 6f)
                    {
                        ScreenCapture.CaptureScreenshot(path, 1);
                        taken = true;
                    }
                    yield return null;
                }
                InGameAssert.IsTrue(File.Exists(path), "The picture is there");
                ParsekLog.Info("SpikeIconColors", "picture " + path);
            }
            finally
            {
                foreach (Vessel ghost in ghosts)
                    Helpers.ForeignGhostPoseWitness.RemoveVessel(ghost, ghost != null ? ghost.persistentId : 0u, "SpikeIconColors");
                GhostMapVessels.UnregisterForeignPoseProvider(lane);
            }
        }
    }
}
