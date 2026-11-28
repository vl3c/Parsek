using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // Owner ruling 2026-11-28 (match stock, filmed in SCR-1: a part lost in the water shows a splash
    // and no fireball) with Q2 (a), no ghost splash in the Space Center: a KSC ghost part lost in the
    // water draws nothing. The decision is the flight's (GhostPlaybackLogic.JudgeWaterDeaths); this
    // scene is its live world for the depth and ground reads, and never splashes.
    public partial class ParsekKSC : IGhostSplashWorld
    {
        private CelestialBody kscSplashBody;
        private readonly List<uint> kscSplashDying = new List<uint>();

        /// <summary>
        /// Judges which of this frame's dying parts (the Destroyed events the walk applies next, or
        /// every part at a Destroyed ending) are in the water, into <c>state.splashWaterDeathPids</c>,
        /// which the shared Destroyed-part and end-blast paths read to draw no explosion for them.
        /// Nothing runs without a death; a ghost above the splash cache ceiling is too high for any
        /// part to be in the water.
        /// </summary>
        void JudgeKscWaterDeaths(int recIdx, Recording rec, GhostPlaybackState state, double ut, bool destroyedEnd)
        {
            if (state == null) return;
            state.splashWaterDeathPids?.Clear();
            if (state.ghost == null || rec == null || !GhostPlaybackLogic.GhostSplashReplacesWaterDeathExplosion)
                return;
            kscSplashDying.Clear();
            if (!destroyedEnd)
            {
                GhostPlaybackEngine.CollectDestroyedPartsDueThisFrame(rec, state, ut, kscSplashDying);
                if (kscSplashDying.Count == 0) return;
            }
            string bodyName = GhostPlaybackLogic.SplashBodyNameAtUT(rec.Points, ut);
            CelestialBody body = string.IsNullOrEmpty(bodyName) ? null : LookupBody(bodyName);
            if (!TryReadKscGhostAltitudeOverOcean(state, body, out double rootAltitude)
                || !(rootAltitude <= GhostPlaybackLogic.SplashCacheBuildCeilingMeters))
                return;
            if (state.splashInfo == null)
                state.splashInfo = GhostPlaybackEngine.BuildGhostSplashInfo(state, rec);
            if (state.splashWaterDeathPids == null) state.splashWaterDeathPids = new HashSet<uint>();
            int inWater;
            // The descent at the death, from the recording's own last two samples, so a fast sea
            // crash whose last pose is a few metres up is judged with the same end margin as in
            // flight (max(1 m, descent * 0.1 s)).
            double descent = GhostPlaybackLogic.EstimateSplashDescentFromPoints(rec.Points, rec.TrackSections, ut);
            kscSplashBody = body;
            try
            {
                inWater = GhostPlaybackLogic.JudgeWaterDeaths(this, state.splashInfo, kscSplashDying, destroyedEnd,
                    GhostPlaybackLogic.SplashEndMargin(descent), state.splashWaterDeathPids);
            }
            finally
            {
                kscSplashBody = null;
            }
            if (inWater > 0)
                ParsekLog.Info("SplashFx", GhostPlaybackLogic.FormatGhostSplashGateLine(
                    recIdx, rec.VesselName, GhostPlaybackLogic.SplashGateKscScene,
                    "inWater=" + inWater.ToString(CultureInfo.InvariantCulture)
                    + (destroyedEnd ? " at=destroyed-ending" : " at=destroyed-part")
                    + " drawn=nothing (no splash in the Space Center, owner default Q2a; no explosion in the water,"
                    + " owner ruling Q1 2026-11-28)"));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadKscGhostAltitudeOverOcean(GhostPlaybackState state, CelestialBody body, out double altitude)
        {
            altitude = double.NaN;
            if (body == null || !body.ocean || state?.ghost == null) return false;
            altitude = ((Vector3d)state.ghost.transform.position - body.position).magnitude - body.Radius;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.TryReadPart(GhostSplashPart part, out Vector3 boxCentreWorld, out Vector3 originWorld,
            out double deepestAltitude)
        {
            return GhostPlaybackLogic.TryReadSplashPartLive(part, kscSplashBody, out boxCentreWorld, out originWorld,
                out deepestAltitude);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool IGhostSplashWorld.IsSeaUnder(Vector3 point) => GhostPlaybackLogic.IsSeaUnderLive(kscSplashBody, point);

        // The Space Center never splashes (owner default Q2a): the judge reads only the two above.
        float IGhostSplashWorld.CameraDistance(Vector3 point) => float.NaN;

        bool IGhostSplashWorld.TrySplash(Vector3 point, float howHard, out bool unavailable, out string failure)
        {
            unavailable = true;
            failure = GhostPlaybackLogic.SplashGateKscScene;
            return false;
        }
    }
}
