using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>Where the ship's own camera values for the hand-back come from (design-far-watch.md 7.1 step 2).</summary>
    internal enum FarWatchShipCameraSource
    {
        /// <summary>The near watch's watch-entry values, captured on the ship.</summary>
        WatchEntry,
        /// <summary>No near watch held them (a direct far start): the live camera, which still targets the ship.</summary>
        LiveCamera,
        /// <summary>Neither: the hand-back retargets the ship and keeps the camera's current values.</summary>
        None,
    }

    /// <summary>How the ship came through the hand-back once it unpacked (design 7.2 step 6).</summary>
    internal enum FarWatchShipSettle
    {
        /// <summary>Unpacked within the drift bound of its hand-over spot, with no speed past the speed bound.</summary>
        Settled,
        /// <summary>Unpacked but moved or still moving past the bounds (a fall, a slide, a bounce).</summary>
        Moved,
        /// <summary>Destroyed or gone before the check ran.</summary>
        Lost,
        /// <summary>Never unpacked within the check's window.</summary>
        StillPacked,
    }

    /// <summary>
    /// The pure checks around the scene the ship comes back to (design-far-watch.md 7.2): which
    /// camera values go back onto the ship, whether the teardown waits for terrain, the
    /// settle check of a landed ship after it unpacks, and the camera drone's vessel
    /// signature for the after-teardown and after-load checks.
    /// </summary>
    internal static class FarWatchReturnChecks
    {
        /// <summary>A landed ship counts as settled within this distance of its hand-over spot.</summary>
        internal const double SettleDriftMaxMeters = 2.0;
        /// <summary>... and never faster than this over the ground after the unpack (design 18.1 item 9: no bounce over 0.5 m/s).</summary>
        internal const double SettleSpeedMaxMetersPerSecond = 0.5;
        /// <summary>Physics ticks after the unpack before the ship is read (1 s at the default step).</summary>
        internal const int SettleTicksAfterUnpack = 50;
        /// <summary>The check gives up when the ship has not unpacked in this many ticks.</summary>
        internal const int SettleMaxTicks = 1500;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// The ship's camera values come from the near watch when it captured them on the ship,
        /// else from the live camera while it still targets the ship (a direct far start, where
        /// no near watch ran), else from nowhere.
        /// </summary>
        internal static FarWatchShipCameraSource ChooseShipCameraSource(bool watchEntrySavedOnShip, bool liveCameraOnShip)
        {
            if (watchEntrySavedOnShip)
                return FarWatchShipCameraSource.WatchEntry;
            if (liveCameraOnShip)
                return FarWatchShipCameraSource.LiveCamera;
            return FarWatchShipCameraSource.None;
        }

        /// <summary>
        /// Whether the teardown keeps the unpack hold until a raycast under the ship hits terrain.
        /// Only a landed (not splashed) ship: stock's <c>Vessel.GoOffRails</c> (decompiled 1.12.5)
        /// ground-positions only a vessel that is Landed and not Splashed, and the ray under a
        /// ship floating over deep water never hits, which held the player 1500 ticks.
        /// </summary>
        internal static bool TeardownWaitsForTerrain(bool landed, bool splashed)
        {
            return landed && !splashed;
        }

        /// <summary>The settle check covers the same ships as the terrain wait (landed, not splashed).</summary>
        internal static bool ShouldCheckSettle(bool landed, bool splashed)
        {
            return TeardownWaitsForTerrain(landed, splashed);
        }

        /// <summary>
        /// The straight-line distance in metres between two body-fixed surface positions
        /// (degrees, metres above the datum) on a body of radius <paramref name="bodyRadius"/>.
        /// NaN for a non-finite input or a non-positive radius.
        /// </summary>
        internal static double SurfaceDriftMeters(double lat0, double lon0, double alt0,
            double lat1, double lon1, double alt1, double bodyRadius)
        {
            if (!(bodyRadius > 0.0) || !IsFinite(lat0) || !IsFinite(lon0) || !IsFinite(alt0)
                || !IsFinite(lat1) || !IsFinite(lon1) || !IsFinite(alt1) || double.IsInfinity(bodyRadius))
                return double.NaN;
            ToCartesian(lat0, lon0, bodyRadius + alt0, out double x0, out double y0, out double z0);
            ToCartesian(lat1, lon1, bodyRadius + alt1, out double x1, out double y1, out double z1);
            double dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static void ToCartesian(double latDeg, double lonDeg, double r, out double x, out double y, out double z)
        {
            double la = latDeg * Math.PI / 180.0;
            double lo = lonDeg * Math.PI / 180.0;
            x = r * Math.Cos(la) * Math.Cos(lo);
            y = r * Math.Cos(la) * Math.Sin(lo);
            z = r * Math.Sin(la);
        }

        /// <summary>
        /// Settled when the drift and the peak surface speed since the unpack are finite and
        /// within their bounds, else Moved.
        /// </summary>
        internal static FarWatchShipSettle ClassifyUnpacked(double driftMeters, double maxSrfSpeed)
        {
            bool ok = IsFinite(driftMeters) && IsFinite(maxSrfSpeed)
                && driftMeters <= SettleDriftMaxMeters && maxSrfSpeed <= SettleSpeedMaxMetersPerSecond;
            return ok ? FarWatchShipSettle.Settled : FarWatchShipSettle.Moved;
        }

        /// <summary>The camera drone's vessel signature: its name on a Debris vessel (design 6.2).</summary>
        internal static bool IsDroneSignature(string vesselName, VesselType type)
        {
            return type == VesselType.Debris
                && string.Equals(vesselName, CameraDroneIdentity.DroneVesselName, StringComparison.Ordinal);
        }

        /// <summary>The drone check's context after the teardown (an Info line when clean).</summary>
        internal const string DroneCheckTeardown = "teardown";
        /// <summary>The drone check's context at a flight-ready (a Verbose line when clean).</summary>
        internal const string DroneCheckLoadedGame = "loaded-game";

        /// <summary>
        /// A vessel left behind by a far watch: the drone's signature, or the drone's own pid while
        /// the identity still names it (a nonzero pid).
        /// </summary>
        internal static bool IsLeftDrone(string vesselName, VesselType type, uint vesselPid, uint dronePid)
        {
            return IsLeftDrone(vesselName, type, vesselPid, dronePid, 0u);
        }

        /// <summary>
        /// <see cref="IsLeftDrone(string, VesselType, uint, uint)"/>, skipping the drone a Mission
        /// Rewatch flight start loaded on purpose (<paramref name="expectedDronePid"/>,
        /// design-mission-rewatch.md 5.3).
        /// </summary>
        internal static bool IsLeftDrone(string vesselName, VesselType type, uint vesselPid, uint dronePid,
            uint expectedDronePid)
        {
            if (expectedDronePid != 0 && vesselPid == expectedDronePid)
                return false;
            return IsDroneSignature(vesselName, type) || (dronePid != 0 && vesselPid == dronePid);
        }

        /// <summary>The drone check line (invariant culture; the FW-8 / FW-9 lanes read it).</summary>
        internal static string FormatDroneCheckLine(string context, int drones, int vessels, string detail)
        {
            string head = string.Format(ic, "{0} drone check drones={1} vessels={2}",
                string.IsNullOrEmpty(context) ? "(none)" : context, drones, vessels);
            if (drones <= 0)
                return head;
            return head + ": a camera drone is left in the flight " + (string.IsNullOrEmpty(detail) ? "(no detail)" : detail);
        }

        /// <summary>The settle line (invariant culture; the FW-9 lane reads it).</summary>
        internal static string FormatSettleLine(FarWatchShipSettle verdict, uint shipPid, string situation,
            double driftMeters, double srfSpeed, double maxSrfSpeed, int ticks, int ticksAfterUnpack)
        {
            return string.Format(ic,
                "ship after the far watch verdict={0} shipPid={1} sit={2} driftM={3} srfSpeed={4} maxSrfSpeed={5} ticks={6} ticksAfterUnpack={7}",
                verdict, shipPid, string.IsNullOrEmpty(situation) ? "(none)" : situation,
                Num(driftMeters), Num(srfSpeed), Num(maxSrfSpeed), ticks, ticksAfterUnpack);
        }

        /// <summary>
        /// Game seconds from <paramref name="fromUT"/> to <paramref name="toUT"/>; NaN unless both
        /// are finite and the span is not negative.
        /// </summary>
        internal static double SpanSeconds(double fromUT, double toUT)
        {
            if (!IsFinite(fromUT) || !IsFinite(toUT) || toUT < fromUT)
                return double.NaN;
            return toUT - fromUT;
        }

        /// <summary>
        /// The line written at the hold release (todo FAR-WATCH-HANDBACK-UNPACK-BOUNCE,
        /// measurement 1; invariant culture; FW-9 and FW-14 require it, its values report-only):
        /// what the terrain wait's ray hit, the vessel's ground facts and the stock inputs of
        /// <c>Vessel.GoOffRails</c>'s ground positioning, and how long the ship was away and unloaded.
        /// </summary>
        internal static string FormatHoldReleaseGroundLine(FarWatchHoldReleaseFacts f)
        {
            bool hit = f.Hit;
            return string.Format(ic,
                "hold release ground target={0} pid={1} terrainWait={2} ticks={3} hit={4} collider='{5}' layer={6} "
                + "hitDistM={7} colliderChanges={8} heightFromTerrainM={9} altM={10} sit={11} "
                + "skipGroundPositioning={12} vesselSpawning={13} vesselPqs={14}/{15} bodyPqs={16}/{17} "
                + "awayS={18} unloadedS={19} loadedS={20} unloads={21}",
                string.IsNullOrEmpty(f.Target) ? "(none)" : f.Target, f.Pid, f.TerrainWait, f.TeardownTicks, hit,
                hit && !string.IsNullOrEmpty(f.ColliderName) ? f.ColliderName : "(none)",
                hit ? f.ColliderLayer : -1, hit ? Num3(f.HitDistanceMeters) : "nan", f.ColliderChanges,
                Num3(f.HeightFromTerrain), Num3(f.Altitude),
                string.IsNullOrEmpty(f.Situation) ? "(none)" : f.Situation,
                f.SkipGroundPositioning, f.VesselSpawning, f.VesselPqsMin, f.VesselPqsMax, f.BodyPqsMin, f.BodyPqsMax,
                Num1(f.AwaySeconds), Num1(f.UnloadedSeconds), Num1(f.LoadedSeconds), f.Unloads);
        }

        /// <summary>The index of the largest finite value among the first <paramref name="count"/>, the first on a tie; -1 for none.</summary>
        internal static int PeakIndex(IList<double> values, int count)
        {
            int best = -1;
            if (values == null)
                return best;
            int n = Math.Min(count, values.Count);
            for (int i = 0; i < n; i++)
            {
                double v = values[i];
                if (!IsFinite(v))
                    continue;
                if (best < 0 || v > values[best])
                    best = i;
            }
            return best;
        }

        /// <summary>The index of the first tick with a part in ground contact among the first <paramref name="count"/>; -1 for none.</summary>
        internal static int FirstContactIndex(IList<int> contactParts, int count)
        {
            if (contactParts == null)
                return -1;
            int n = Math.Min(count, contactParts.Count);
            for (int i = 0; i < n; i++)
            {
                if (contactParts[i] > 0)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// The summary after the first <see cref="FarWatchUnpackTrace.Capacity"/> unpacked ticks of the
        /// settle check (todo FAR-WATCH-HANDBACK-UNPACK-BOUNCE, measurement 1; invariant culture;
        /// FW-9 and FW-14 require it, its values report-only). Tick indices count from 0, the
        /// first unpacked tick.
        /// </summary>
        internal static string FormatUnpackTraceLine(uint shipPid, FarWatchUnpackTrace t)
        {
            int count = t != null ? t.Count : 0;
            var sb = new StringBuilder();
            sb.Append(string.Format(ic, "ship unpack trace shipPid={0} ticks={1} unpackAfterTicks={2} skipGroundPositioning={3}",
                shipPid, count,
                count > 0 ? t.UnpackAfterTicks.ToString(ic) : "none",
                count > 0 ? t.SkipGroundPositioningAtUnpack.ToString() : "unknown"));
            sb.Append(" srfSpeed=");
            AppendList(sb, t != null ? t.SrfSpeeds : null, count);
            sb.Append(" altM=");
            AppendList(sb, t != null ? t.Altitudes : null, count);
            sb.Append(" heightFromTerrainM=");
            AppendList(sb, t != null ? t.HeightsFromTerrain : null, count);
            sb.Append(" contactParts=[");
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(t.ContactParts[i].ToString(ic));
            }
            sb.Append(']');
            int peak = PeakIndex(t != null ? t.SrfSpeeds : null, count);
            int contact = FirstContactIndex(t != null ? t.ContactParts : null, count);
            sb.Append(" peakTick=").Append(peak >= 0 ? peak.ToString(ic) : "none");
            sb.Append(" peakSrfSpeed=").Append(peak >= 0 ? Num3(t.SrfSpeeds[peak]) : "nan");
            sb.Append(" firstContactTick=").Append(contact >= 0 ? contact.ToString(ic) : "none");
            return sb.ToString();
        }

        private static void AppendList(StringBuilder sb, IList<double> values, int count)
        {
            sb.Append('[');
            for (int i = 0; i < count && values != null && i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Num3(values[i]));
            }
            sb.Append(']');
        }

        private static string Num1(double x)
        {
            return IsFinite(x) ? x.ToString("F1", ic) : "nan";
        }

        private static string Num3(double x)
        {
            return IsFinite(x) ? x.ToString("F3", ic) : "nan";
        }

        private static string Num(double x)
        {
            return IsFinite(x) ? x.ToString("F2", ic) : "nan";
        }

        private static bool IsFinite(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }
    }

    /// <summary>
    /// What the far watch reads at the hold release (todo FAR-WATCH-HANDBACK-UNPACK-BOUNCE,
    /// measurement 1), filled from the live vessel by the controller and formatted by
    /// <see cref="FarWatchReturnChecks.FormatHoldReleaseGroundLine"/>.
    /// </summary>
    internal struct FarWatchHoldReleaseFacts
    {
        /// <summary>The vessel that took focus: <c>ship</c> or <c>spawned</c> (the end spawn's vessel).</summary>
        internal string Target;
        internal uint Pid;
        internal bool TerrainWait;
        internal int TeardownTicks;
        /// <summary>The last terrain-wait ray hit (the release tick's ray, unless the wait timed out).</summary>
        internal bool Hit;
        internal string ColliderName;
        internal int ColliderLayer;
        /// <summary>From the ray's start, 20 m above the vessel's position.</summary>
        internal double HitDistanceMeters;
        /// <summary>Ticks of the terrain wait whose hit collider differed from the previous tick's hit.</summary>
        internal int ColliderChanges;
        internal double HeightFromTerrain;
        internal double Altitude;
        internal string Situation;
        internal bool SkipGroundPositioning;
        internal bool VesselSpawning;
        internal int VesselPqsMin, VesselPqsMax, BodyPqsMin, BodyPqsMax;
        /// <summary>Game seconds from the hand-over out to the release.</summary>
        internal double AwaySeconds;
        /// <summary>Game seconds of the ship's last unloaded stretch (NaN when it never unloaded, or for the spawned vessel).</summary>
        internal double UnloadedSeconds;
        /// <summary>Game seconds from the ship's last reload to the release (NaN as above).</summary>
        internal double LoadedSeconds;
        /// <summary>How many times the ship unloaded during the watch.</summary>
        internal int Unloads;
    }

    /// <summary>
    /// The first <see cref="Capacity"/> unpacked ticks of the settle check (todo
    /// FAR-WATCH-HANDBACK-UNPACK-BOUNCE, measurement 1): per tick the surface speed, altitude,
    /// height from terrain and the parts in ground contact, logged once as one summary.
    /// </summary>
    internal sealed class FarWatchUnpackTrace
    {
        internal const int Capacity = 10;

        private readonly double[] srfSpeeds = new double[Capacity];
        private readonly double[] altitudes = new double[Capacity];
        private readonly double[] heights = new double[Capacity];
        private readonly int[] contacts = new int[Capacity];

        internal int Count { get; private set; }
        internal bool Logged { get; private set; }
        /// <summary>The settle check's tick count at the first unpacked tick (1: unpacked on the first tick after the release).</summary>
        internal int UnpackAfterTicks { get; private set; }
        /// <summary><c>Vessel.skipGroundPositioning</c> at the first unpacked tick: the value stock's <c>GoOffRails</c> decided.</summary>
        internal bool SkipGroundPositioningAtUnpack { get; private set; }

        internal IList<double> SrfSpeeds { get { return srfSpeeds; } }
        internal IList<double> Altitudes { get { return altitudes; } }
        internal IList<double> HeightsFromTerrain { get { return heights; } }
        internal IList<int> ContactParts { get { return contacts; } }

        internal bool IsFull { get { return Count >= Capacity; } }

        internal void Reset()
        {
            Count = 0;
            Logged = false;
            UnpackAfterTicks = 0;
            SkipGroundPositioningAtUnpack = false;
        }

        /// <summary>One unpacked tick; true when this sample filled the trace. A full trace ignores more.</summary>
        internal bool Add(int settleTick, double srfSpeed, double altitude, double heightFromTerrain,
            int contactParts, bool skipGroundPositioning)
        {
            if (IsFull)
                return false;
            if (Count == 0)
            {
                UnpackAfterTicks = settleTick;
                SkipGroundPositioningAtUnpack = skipGroundPositioning;
            }
            srfSpeeds[Count] = srfSpeed;
            altitudes[Count] = altitude;
            heights[Count] = heightFromTerrain;
            contacts[Count] = contactParts;
            Count++;
            return IsFull;
        }

        internal void MarkLogged()
        {
            Logged = true;
        }
    }

    /// <summary>
    /// The settle check of a landed ship after the hand-back (design 7.2 step 6): armed when the
    /// teardown releases the hold, stepped once per physics tick while the far watch is idle;
    /// answers once, when the ship has been unpacked for <see cref="FarWatchReturnChecks.SettleTicksAfterUnpack"/>
    /// ticks, is lost, or never unpacked within <see cref="FarWatchReturnChecks.SettleMaxTicks"/>.
    /// </summary>
    internal sealed class FarWatchShipSettleWatch
    {
        internal bool Armed { get; private set; }
        internal int Ticks { get; private set; }
        internal int TicksAfterUnpack { get; private set; }
        /// <summary>The peak surface speed over the ticks since the unpack (NaN once any reading was not finite).</summary>
        internal double MaxSrfSpeed { get; private set; }

        internal void Arm()
        {
            Armed = true;
            Ticks = 0;
            TicksAfterUnpack = 0;
            MaxSrfSpeed = 0.0;
        }

        internal void Disarm()
        {
            Armed = false;
        }

        /// <summary>One tick: null while waiting, else the verdict (the watch disarms itself).</summary>
        internal FarWatchShipSettle? Step(bool shipAlive, bool packed, double driftMeters, double srfSpeed)
        {
            if (!Armed)
                return null;
            Ticks++;
            if (!shipAlive)
            {
                Armed = false;
                return FarWatchShipSettle.Lost;
            }
            if (packed)
            {
                if (Ticks < FarWatchReturnChecks.SettleMaxTicks)
                    return null;
                Armed = false;
                return FarWatchShipSettle.StillPacked;
            }
            TicksAfterUnpack++;
            if (double.IsNaN(srfSpeed) || double.IsInfinity(srfSpeed) || double.IsNaN(MaxSrfSpeed))
                MaxSrfSpeed = double.NaN;
            else if (srfSpeed > MaxSrfSpeed)
                MaxSrfSpeed = srfSpeed;
            if (TicksAfterUnpack < FarWatchReturnChecks.SettleTicksAfterUnpack)
                return null;
            Armed = false;
            return FarWatchReturnChecks.ClassifyUnpacked(driftMeters, MaxSrfSpeed);
        }
    }
}
