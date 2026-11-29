using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Diagnostics of the hand-back's hold release and the ship's first unpacked ticks (todo
    /// FAR-WATCH-HANDBACK-UNPACK-BOUNCE, measurement 1): what the terrain wait's ray hit, the
    /// ship's ground facts and stock's ground-positioning inputs at the release, how long the
    /// ship was unloaded, and the first unpacked ticks' speed, height and ground contact.
    /// Report-only: nothing here changes the release rule or the settle check. Pure halves in
    /// <see cref="FarWatchReturnChecks"/> and <see cref="FarWatchUnpackTrace"/>.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        // The ship's load state over the watch, polled every physics tick while running.
        private double handoverOutUT = double.NaN;
        private bool shipLoadSeen;
        private bool shipWasLoaded;
        private double shipLastUnloadUT = double.NaN;
        private double shipLastReloadUT = double.NaN;
        private int shipUnloads;

        // The terrain wait's ray over the teardown.
        private bool teardownHit;
        private string teardownHitCollider;
        private int teardownHitLayer = -1;
        private double teardownHitDistance = double.NaN;
        private string teardownPrevHitCollider;
        private int teardownColliderChanges;

        private readonly FarWatchUnpackTrace unpackTrace = new FarWatchUnpackTrace();

        private void ResetReleaseTraceState()
        {
            handoverOutUT = double.NaN;
            shipLoadSeen = false;
            shipWasLoaded = false;
            shipLastUnloadUT = double.NaN;
            shipLastReloadUT = double.NaN;
            shipUnloads = 0;
            ResetTeardownHitTrace();
            unpackTrace.Reset();
        }

        private void ResetTeardownHitTrace()
        {
            teardownHit = false;
            teardownHitCollider = null;
            teardownHitLayer = -1;
            teardownHitDistance = double.NaN;
            teardownPrevHitCollider = null;
            teardownColliderChanges = 0;
        }

        private void MarkHandoverOutForReleaseTrace()
        {
            handoverOutUT = ReadNowUTCore();
        }

        /// <summary>Every physics tick while running: the ship's unload and reload, one Verbose line each.</summary>
        private void TrackShipLoadForReleaseTrace()
        {
            if (ship == null)
                return;
            bool loaded = ship.loaded;
            if (shipLoadSeen && loaded == shipWasLoaded)
                return;
            bool first = !shipLoadSeen;
            shipLoadSeen = true;
            shipWasLoaded = loaded;
            if (first && loaded)
                return;
            double now = ReadNowUTCore();
            if (!loaded)
            {
                shipLastUnloadUT = now;
                shipLastReloadUT = double.NaN;
                shipUnloads++;
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "ship unloaded during the far watch shipPid={0} ut={1} unloads={2}",
                    ship.persistentId, now.ToString("F2", ic), shipUnloads));
            }
            else
            {
                shipLastReloadUT = now;
                double span = FarWatchReturnChecks.SpanSeconds(shipLastUnloadUT, now);
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "ship loaded again during the far watch shipPid={0} ut={1} unloadedS={2}",
                    ship.persistentId, now.ToString("F2", ic),
                    double.IsNaN(span) ? "nan" : span.ToString("F1", ic)));
            }
        }

        /// <summary>One terrain-wait ray: the hit collider and how often it changed over the wait.</summary>
        private void RecordTeardownHit(bool hitTerrain, RaycastHit hit)
        {
            teardownHit = hitTerrain;
            if (!hitTerrain || hit.collider == null)
            {
                teardownHit = false;
                teardownHitCollider = null;
                teardownHitLayer = -1;
                teardownHitDistance = double.NaN;
                return;
            }
            GameObject go = hit.collider.gameObject;
            teardownHitCollider = go != null ? go.name : hit.collider.name;
            teardownHitLayer = go != null ? go.layer : -1;
            teardownHitDistance = hit.distance;
            if (teardownPrevHitCollider != null
                && !string.Equals(teardownPrevHitCollider, teardownHitCollider, StringComparison.Ordinal))
                teardownColliderChanges++;
            teardownPrevHitCollider = teardownHitCollider;
        }

        /// <summary>The release line (Info): written once, at the hold release.</summary>
        private void LogHoldReleaseGround()
        {
            Vessel tv = endSpawnSwitched ? endSpawnTarget : ship;
            double now = ReadNowUTCore();
            var f = new FarWatchHoldReleaseFacts
            {
                Target = endSpawnSwitched ? "spawned" : "ship",
                TerrainWait = teardownWaitTerrain,
                TeardownTicks = teardownTicks,
                Hit = teardownHit,
                ColliderName = teardownHitCollider,
                ColliderLayer = teardownHitLayer,
                HitDistanceMeters = teardownHitDistance,
                ColliderChanges = teardownColliderChanges,
                HeightFromTerrain = double.NaN,
                Altitude = double.NaN,
                VesselPqsMin = -1,
                VesselPqsMax = -1,
                BodyPqsMin = -1,
                BodyPqsMax = -1,
                AwaySeconds = FarWatchReturnChecks.SpanSeconds(handoverOutUT, now),
                UnloadedSeconds = double.NaN,
                LoadedSeconds = double.NaN,
                Unloads = endSpawnSwitched ? 0 : shipUnloads,
            };
            if (!endSpawnSwitched)
            {
                f.UnloadedSeconds = FarWatchReturnChecks.SpanSeconds(shipLastUnloadUT, shipLastReloadUT);
                f.LoadedSeconds = FarWatchReturnChecks.SpanSeconds(shipLastReloadUT, now);
            }
            if (tv != null)
            {
                f.Pid = tv.persistentId;
                f.HeightFromTerrain = tv.heightFromTerrain;
                f.Altitude = tv.altitude;
                f.Situation = tv.situation.ToString();
                f.SkipGroundPositioning = tv.skipGroundPositioning;
                f.VesselSpawning = tv.vesselSpawning;
                f.VesselPqsMin = tv.PQSminLevel;
                f.VesselPqsMax = tv.PQSmaxLevel;
                PQS pqs = tv.mainBody != null ? tv.mainBody.pqsController : null;
                if (pqs != null)
                {
                    f.BodyPqsMin = pqs.minLevel;
                    f.BodyPqsMax = pqs.maxLevel;
                }
            }
            ParsekLog.Info(Tag, FarWatchReturnChecks.FormatHoldReleaseGroundLine(f));
        }

        /// <summary>One settle tick of the unpack trace: samples an unpacked ship until the trace is full, then logs it.</summary>
        private void SampleUnpackTrace(Vessel s, bool alive, bool packed)
        {
            if (!alive || packed || unpackTrace.IsFull || unpackTrace.Logged)
                return;
            bool full = unpackTrace.Add(settleWatch.Ticks + 1, s.srfSpeed, s.altitude, s.heightFromTerrain,
                CountGroundContactParts(s), s.skipGroundPositioning);
            if (full)
                LogUnpackTrace();
        }

        /// <summary>The unpack trace summary (Info), once per settle check; a check that ends first logs what it has.</summary>
        private void LogUnpackTrace()
        {
            if (unpackTrace.Logged)
                return;
            ParsekLog.Info(Tag, FarWatchReturnChecks.FormatUnpackTraceLine(settleShipPid, unpackTrace));
            unpackTrace.MarkLogged();
        }

        private static int CountGroundContactParts(Vessel v)
        {
            if (v == null || v.parts == null)
                return 0;
            int n = 0;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p != null && p.GroundContact)
                    n++;
            }
            return n;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadNowUTCore()
        {
            try
            {
                return Planetarium.GetUniversalTime();
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }
    }
}
