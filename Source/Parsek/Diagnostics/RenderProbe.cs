using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The pure half of the flight render probe (design <c>docs/dev/design-render-probe.md</c>):
    /// the poll cadence, the jump and chord predicates, and the formatting of every
    /// <c>[RenderProbe]</c> line. No Unity or KSP call lives here; the live reads are in
    /// <see cref="RenderProbeAddon"/> and the Scatterer reflection in
    /// <see cref="RenderProbeScattererReader"/>.
    /// </summary>
    internal static class RenderProbe
    {
        internal const string Tag = "RenderProbe";

        /// <summary>Real seconds between two polls (4 Hz), independent of warp.</summary>
        internal const double PollIntervalSeconds = 0.25;

        /// <summary>A channel that keeps changing logs at most once per this many real seconds.</summary>
        internal const double ChangeMinIntervalSeconds = 1.0;

        /// <summary>A floating origin shift at least this long (metres) is logged.</summary>
        internal const double OriginShiftLogThresholdMeters = 1000.0;

        /// <summary>
        /// The active vessel moving this much further (metres) between two polls than its
        /// own speed explains, after the floating origin shifts are added back, is a jump.
        /// </summary>
        internal const double VesselJumpSlackMeters = 2500.0;

        /// <summary>Real seconds between two lines of one rate-limited event kind.</summary>
        internal const double EventLogIntervalSeconds = 1.0;

        /// <summary>The most Scatterer bodies one snapshot walks (stock has 17 bodies).</summary>
        internal const int MaxScattererBodies = 64;

        /// <summary>
        /// The least distance (metres) between where scaled space draws a thing and where
        /// local space has it that the <c>space</c> channel calls out of sync. Scaled space
        /// is local space divided by 6000 in floats: a body near the camera (Kerbin from a
        /// 220 km orbit sits about 137 scaled units away) rounds to about 0.1 m of local
        /// space, and a full frame of orbital motion is about 40 m (2.3 km/s at 60 fps), so
        /// a value past 1 km is neither rounding nor a one-frame lag: the two spaces put the
        /// body (or the camera) in different places.
        /// </summary>
        internal const double SyncToleranceFloorMeters = 1000.0;

        /// <summary>
        /// The rounding allowance as a fraction of the distance the compared point sits from
        /// the world origin: 16 float steps (2^-23 each) after the 6000x scale-up, which only
        /// passes the floor for a body more than about 500,000 km away (a vessel in a solar
        /// orbit or a far Jool orbit).
        /// </summary>
        internal const double SyncToleranceFraction = 1.0 / 524288.0;

        /// <summary>The most EVE cloud layers one poll logs (stock Kerbin carries a handful).</summary>
        internal const int MaxEveLayers = 16;

        /// <summary>Real seconds between two scans for EVE's cloud layer objects.</summary>
        internal const double EveRescanIntervalSeconds = 5.0;

        /// <summary>The MARK hotkey's letter, pressed with Ctrl and Shift held.</summary>
        internal const string MarkChordText = "Ctrl+Shift+Y";

        internal static bool ShouldPoll(double nowSeconds, double lastPollSeconds, double intervalSeconds)
        {
            if (double.IsNaN(lastPollSeconds) || double.IsNaN(nowSeconds))
                return true;
            // A clock that ran backwards (a new realtime origin) polls at once.
            if (nowSeconds < lastPollSeconds)
                return true;
            return nowSeconds - lastPollSeconds >= intervalSeconds;
        }

        internal static bool IsMarkChord(bool ctrlHeld, bool shiftHeld, bool keyDown)
        {
            return ctrlHeld && shiftHeld && keyDown;
        }

        internal static double Distance(double ax, double ay, double az, double bx, double by, double bz)
        {
            double dx = ax - bx, dy = ay - by, dz = az - bz;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        internal static double Magnitude(double x, double y, double z)
        {
            return Math.Sqrt(x * x + y * y + z * z);
        }

        internal static bool IsOriginShiftWorthLogging(double shiftMeters)
        {
            return !double.IsNaN(shiftMeters) && shiftMeters >= OriginShiftLogThresholdMeters;
        }

        /// <summary>
        /// The distance the vessel moved in a frame that does not move with the floating
        /// origin: its world position change plus the origin shifts in between (a shift by
        /// <c>refPos</c> moves every object by <c>-refPos</c>).
        /// </summary>
        internal static double CorrectedJumpMeters(
            double prevX, double prevY, double prevZ,
            double nowX, double nowY, double nowZ,
            double shiftX, double shiftY, double shiftZ)
        {
            return Magnitude(nowX - prevX + shiftX, nowY - prevY + shiftY, nowZ - prevZ + shiftZ);
        }

        /// <summary>
        /// True when the vessel moved further than its own speed over the elapsed game time
        /// explains (half again as much, plus <see cref="VesselJumpSlackMeters"/>). A NaN
        /// input, or a negative game time (a rewind or a load between polls), is no jump.
        /// </summary>
        internal static bool IsUnexpectedJump(double correctedJumpMeters, double maxSpeed, double gameSeconds)
        {
            if (double.IsNaN(correctedJumpMeters) || double.IsInfinity(correctedJumpMeters))
                return false;
            if (double.IsNaN(maxSpeed) || double.IsNaN(gameSeconds) || gameSeconds < 0)
                return false;
            double expected = Math.Max(0.0, maxSpeed) * gameSeconds * 1.5;
            return correctedJumpMeters > expected + VesselJumpSlackMeters;
        }

        // ---------------------------------------------------------------- formatting

        internal static string F(double v, string format = "F1")
        {
            if (double.IsNaN(v)) return "nan";
            if (double.IsPositiveInfinity(v)) return "inf";
            if (double.IsNegativeInfinity(v)) return "-inf";
            return v.ToString(format, CultureInfo.InvariantCulture);
        }

        /// <summary>Three significant digits, so a clip plane that drifts by a hair is not a change.</summary>
        internal static string Sig3(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return F(v);
            return v.ToString("G3", CultureInfo.InvariantCulture);
        }

        internal static string Vec(double x, double y, double z)
        {
            return "(" + F(x) + "," + F(y) + "," + F(z) + ")";
        }

        internal static string Name(string s)
        {
            if (s == null) return "<none>";
            return "'" + s.Replace("'", "`") + "'";
        }

        internal static string B(bool? b)
        {
            return b.HasValue ? (b.Value ? "True" : "False") : "?";
        }

        internal static string I(int? i)
        {
            return i.HasValue ? i.Value.ToString(CultureInfo.InvariantCulture) : "?";
        }

        internal static string Fl(float? f, string format = "F1")
        {
            return f.HasValue ? F(f.Value, format) : "?";
        }

        internal static string U(uint u)
        {
            return u.ToString(CultureInfo.InvariantCulture);
        }

        internal static string FormatSnapshotBegin(string reason, double ut, int markNumber)
        {
            string line = "snapshot begin reason=" + reason + " ut=" + F(ut, "F2");
            if (markNumber > 0)
                line += " mark=" + markNumber.ToString(CultureInfo.InvariantCulture);
            return line;
        }

        internal static string FormatSnapshotLine(string channel, string text)
        {
            return "snapshot " + channel + ": " + text;
        }

        internal static string FormatSnapshotEnd(string reason, int lines)
        {
            return "snapshot end reason=" + reason + " lines=" + lines.ToString(CultureInfo.InvariantCulture);
        }

        internal static string FormatChange(string channel, string text, string previousKey, int heldPolls)
        {
            var sb = new StringBuilder();
            sb.Append("change ").Append(channel).Append(": ").Append(text);
            sb.Append(" | was: ").Append(previousKey ?? "<none>");
            if (heldPolls > 0)
                sb.Append(" | heldPolls=").Append(heldPolls.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        internal static string FormatMark(int markNumber, double ut)
        {
            return "MARK n=" + markNumber.ToString(CultureInfo.InvariantCulture) + " ut=" + F(ut, "F2");
        }

        internal static string FormatOff(double ut)
        {
            return "off ut=" + F(ut, "F2");
        }

        internal static string FormatOriginShift(double x, double y, double z, double nfx, double nfy, double nfz, double ut)
        {
            return "origin-shift d=" + F(Magnitude(x, y, z)) + " offset=" + Vec(x, y, z)
                + " nonFrame=" + Vec(nfx, nfy, nfz) + " ut=" + F(ut, "F2");
        }

        internal static string FormatVesselJump(
            string vesselName, uint pid, bool isDrone, double correctedJump, double rawJump,
            double shiftSum, double maxSpeed, double gameSeconds, double ut)
        {
            return "vessel-jump vessel=" + Name(vesselName) + " pid=" + U(pid)
                + " isDrone=" + B(isDrone)
                + " d=" + F(correctedJump) + " raw=" + F(rawJump) + " originShift=" + F(shiftSum)
                + " speed=" + F(maxSpeed) + " dtGame=" + F(gameSeconds, "F2") + " ut=" + F(ut, "F2");
        }

        // ---------------------------------------------------------------- channels
        // Every channel yields a KEY (the stable values change detection compares) and a
        // TEXT (the key plus volatile values such as distances, logged with it).

        internal static string WarpKey(int rateIndex, float rate, string mode)
        {
            return "index=" + rateIndex.ToString(CultureInfo.InvariantCulture)
                + " rate=" + F(rate, "G4") + " mode=" + (mode ?? "?");
        }

        internal static string VesselKey(
            bool present, string name, uint pid, bool isDrone, bool droneExists, uint dronePid,
            uint shipPid, bool rewatch, string body, bool packed, bool mapView)
        {
            if (!present)
                return "active=<none> droneExists=" + B(droneExists) + " map=" + B(mapView);
            return "active=" + Name(name) + " pid=" + U(pid) + " isDrone=" + B(isDrone)
                + " droneExists=" + B(droneExists) + " dronePid=" + U(dronePid) + " shipPid=" + U(shipPid)
                + " rewatch=" + B(rewatch) + " body=" + (body ?? "?") + " packed=" + B(packed)
                + " map=" + B(mapView);
        }

        internal static string VesselVolatile(double altitude, double obtSpeed, double srfSpeed, double worldDistFromOrigin)
        {
            return "alt=" + F(altitude) + " obtSpeed=" + F(obtSpeed) + " srfSpeed=" + F(srfSpeed)
                + " worldPosMag=" + F(worldDistFromOrigin);
        }

        internal static string WatchKey(bool flightPresent, bool watchingGhost, int watchedIndex, string farWatchState)
        {
            if (!flightPresent)
                return "flight=<none>";
            return "watching=" + B(watchingGhost) + " index=" + watchedIndex.ToString(CultureInfo.InvariantCulture)
                + " farWatch=" + (farWatchState ?? "?");
        }

        internal static string FlightCameraKey(
            bool present, string mode, string forMode, string targetMode, string targetName,
            string mainCameraName, float fieldOfView, bool updateActive)
        {
            if (!present)
                return "flightCamera=<none>";
            return "mode=" + (mode ?? "?") + " FoR=" + (forMode ?? "?") + " targetMode=" + (targetMode ?? "?")
                + " target=" + Name(targetName) + " main=" + Name(mainCameraName)
                + " fov=" + F(fieldOfView, "F1") + " updateActive=" + B(updateActive);
        }

        internal static string FlightCameraVolatile(float distance)
        {
            return "dist=" + F(distance);
        }

        /// <summary>One enabled camera as the probe sees it; clip planes are rounded by the formatter.</summary>
        internal struct CameraInfo
        {
            internal string Name;
            internal float Depth;
            internal float Near;
            internal float Far;
            internal int CullingMask;
            internal string ClearFlags;
            internal bool HasTargetTexture;
        }

        internal static string CamerasKey(IList<CameraInfo> cameras)
        {
            if (cameras == null || cameras.Count == 0)
                return "enabled=0";
            var sorted = new List<CameraInfo>(cameras);
            sorted.Sort((a, b) =>
            {
                int c = a.Depth.CompareTo(b.Depth);
                return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
            });
            var sb = new StringBuilder();
            sb.Append("enabled=").Append(sorted.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < sorted.Count; i++)
            {
                CameraInfo c = sorted[i];
                sb.Append(" [").Append(Name(c.Name))
                  .Append(" depth=").Append(F(c.Depth, "G4"))
                  .Append(" near=").Append(Sig3(c.Near))
                  .Append(" far=").Append(Sig3(c.Far))
                  .Append(" mask=0x").Append(c.CullingMask.ToString("X8", CultureInfo.InvariantCulture))
                  .Append(" clear=").Append(c.ClearFlags ?? "?");
                if (c.HasTargetTexture)
                    sb.Append(" rt=True");
                sb.Append(']');
            }
            return sb.ToString();
        }

        internal static string OriginKey(bool present, bool krakensbaneActive)
        {
            if (!present)
                return "floatingOrigin=<none>";
            return "krakensbane=" + B(krakensbaneActive);
        }

        internal static string OriginVolatile(double fx, double fy, double fz, int shiftsSinceLastPoll)
        {
            return "frameVel=" + Vec(fx, fy, fz) + " |frameVel|=" + F(Magnitude(fx, fy, fz))
                + " shiftsSinceLastPoll=" + shiftsSinceLastPoll.ToString(CultureInfo.InvariantCulture);
        }

        internal static string Join(string key, string volatileText)
        {
            if (string.IsNullOrEmpty(volatileText)) return key;
            return key + " " + volatileText;
        }

        /// <summary>Scatterer's global state, read through <see cref="RenderProbeScattererReader"/>.</summary>
        internal struct ScattererGlobalState
        {
            internal bool InstancePresent;
            internal bool? IsActive;
            internal bool? UnifiedCameraMode;
            internal object NearCamera;
            internal object FarCamera;
            internal object ScaledSpaceCamera;
            internal bool? Underwater;
            internal bool? PqsEnabledOnScattererPlanet;
            internal bool? CustomOceanEnabledOnScattererPlanet;
            internal bool? UseOceanShaders;
            internal bool? OverrideNearClipPlane;
            internal float? NearClipPlane;
            internal bool? QuarterResScattering;
            internal bool? MergeDepthPrePass;
            internal bool? TerrainShadows;
            internal int ConfiguredBodies;
            internal int FoundBodies;
        }

        internal static string ScattererGlobalKey(
            ScattererGlobalState s, string nearCamera, string farCamera, string scaledCamera)
        {
            if (!s.InstancePresent)
                return "instance=<none>";
            return "instance=True isActive=" + B(s.IsActive) + " unifiedCam=" + B(s.UnifiedCameraMode)
                + " nearCam=" + (nearCamera ?? "?") + " farCam=" + (farCamera ?? "?")
                + " scaledCam=" + (scaledCamera ?? "?")
                + " underwater=" + B(s.Underwater)
                + " pqsOnScattererPlanet=" + B(s.PqsEnabledOnScattererPlanet)
                + " customOcean=" + B(s.CustomOceanEnabledOnScattererPlanet)
                + " useOceanShaders=" + B(s.UseOceanShaders)
                + " overrideNearClip=" + B(s.OverrideNearClipPlane) + " nearClip=" + Fl(s.NearClipPlane, "G4")
                + " quarterRes=" + B(s.QuarterResScattering) + " mergeDepthPrePass=" + B(s.MergeDepthPrePass)
                + " terrainShadows=" + B(s.TerrainShadows)
                + " bodies=" + s.FoundBodies.ToString(CultureInfo.InvariantCulture)
                + "/" + s.ConfiguredBodies.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>One configured Scatterer body (ScattererCelestialBody and its ProlandManager / SkyNode).</summary>
        internal struct ScattererBodyState
        {
            internal string Name;
            internal bool? Found;
            internal bool? Active;
            internal bool? HasOcean;
            internal float? DistanceFromCamera;
            internal bool ManagerPresent;
            internal bool SkyPresent;
            internal bool? InScaledSpace;
            internal bool? PostProcessing;
            internal int? ConfigPoint;
            internal float? Altitude;
            internal bool? SkyInitiated;
            internal bool? SimulateOceanInteraction;
            internal bool OceanPresent;
        }

        internal static string ScattererBodyChannel(string bodyName)
        {
            return "scatterer." + (string.IsNullOrEmpty(bodyName) ? "?" : bodyName.Replace(' ', '_'));
        }

        internal static string ScattererBodyKey(ScattererBodyState b)
        {
            var sb = new StringBuilder();
            sb.Append("found=").Append(B(b.Found)).Append(" active=").Append(B(b.Active))
              .Append(" hasOcean=").Append(B(b.HasOcean))
              .Append(" manager=").Append(B(b.ManagerPresent));
            if (b.ManagerPresent)
            {
                sb.Append(" sky=").Append(B(b.SkyPresent));
                if (b.SkyPresent)
                {
                    sb.Append(" mode=").Append(ScaledOrLocal(b.InScaledSpace))
                      .Append(" postprocessing=").Append(B(b.PostProcessing))
                      .Append(" configPoint=").Append(I(b.ConfigPoint))
                      .Append(" skyInitiated=").Append(B(b.SkyInitiated))
                      .Append(" oceanInteraction=").Append(B(b.SimulateOceanInteraction));
                }
                sb.Append(" oceanNode=").Append(B(b.OceanPresent));
            }
            return sb.ToString();
        }

        internal static string ScaledOrLocal(bool? inScaledSpace)
        {
            if (!inScaledSpace.HasValue) return "?";
            return inScaledSpace.Value ? "scaled" : "local";
        }

        internal static string ScattererBodyVolatile(ScattererBodyState b)
        {
            string text = "distFromCamKm=" + (b.DistanceFromCamera.HasValue ? F(b.DistanceFromCamera.Value / 1000.0) : "?");
            if (b.SkyPresent)
                text += " skyAlt=" + Fl(b.Altitude);
            return text;
        }

        // ---------------------------------------------------------------- space (stock)

        /// <summary>
        /// The rotating frame stock's <c>OrbitPhysicsManager.checkReferenceFrame</c> sets for
        /// a vessel at <paramref name="altitude"/>: on below the body's
        /// <c>inverseRotThresholdAltitude</c>, off above it, never for a body that does not
        /// rotate. Stock leaves the flag as it was at exactly the threshold; this reads that
        /// as off. Unknown inputs are <c>null</c>.
        /// </summary>
        internal static bool? ExpectedRotatingFrame(bool? bodyRotates, double altitude, double threshold)
        {
            if (!bodyRotates.HasValue)
                return null;
            if (!bodyRotates.Value)
                return false;
            if (double.IsNaN(altitude) || double.IsNaN(threshold))
                return null;
            return altitude < threshold;
        }

        /// <summary>
        /// The out-of-sync tolerance for a point <paramref name="referenceDistance"/> metres
        /// from the world origin: <see cref="SyncToleranceFloorMeters"/>, or the float
        /// rounding allowance when that is larger.
        /// </summary>
        internal static double SyncToleranceMeters(double referenceDistance)
        {
            if (double.IsNaN(referenceDistance) || double.IsInfinity(referenceDistance))
                return SyncToleranceFloorMeters;
            return Math.Max(SyncToleranceFloorMeters, Math.Abs(referenceDistance) * SyncToleranceFraction);
        }

        /// <summary><c>ok</c> up to and including the tolerance, <c>off</c> past it, <c>?</c> when unmeasured.</summary>
        internal static string SyncState(double errorMeters, double toleranceMeters)
        {
            if (double.IsNaN(errorMeters) || double.IsInfinity(errorMeters) || double.IsNaN(toleranceMeters))
                return "?";
            return errorMeters <= toleranceMeters ? "ok" : "off";
        }

        internal static bool IsOutOfSync(double errorMeters, double toleranceMeters)
        {
            return SyncState(errorMeters, toleranceMeters) == "off";
        }

        internal static string SpaceKey(
            string body, string refBody, bool? rotatingFrame, bool? inverseRotation, bool? expectedRotating,
            string scaledSync, string camSync)
        {
            if (body == null)
                return "body=<none>";
            return "body=" + body + " refBody=" + (refBody ?? "?")
                + " rotatingFrame=" + B(rotatingFrame) + " inverseRotation=" + B(inverseRotation)
                + " expectedRotating=" + B(expectedRotating)
                + " scaledSync=" + (scaledSync ?? "?") + " camSync=" + (camSync ?? "?");
        }

        /// <param name="desyncFrames">Frame-end samples since the last poll in which either comparison was out of sync.</param>
        /// <param name="measuredAt"><c>frameEnd</c> (after the frame rendered) or <c>update</c> (no frame-end sample yet).</param>
        internal static string SpaceVolatile(
            double threshold, double scaledErrMeters, double camErrMeters, double toleranceMeters,
            int desyncFrames, string measuredAt)
        {
            return "threshold=" + F(threshold, "F0") + " scaledErrM=" + F(scaledErrMeters)
                + " camErrM=" + F(camErrMeters) + " syncTolM=" + F(toleranceMeters, "F0")
                + " desyncFrames=" + desyncFrames.ToString(CultureInfo.InvariantCulture)
                + " at=" + (measuredAt ?? "?");
        }

        /// <summary>One frame where scaled and local space disagreed (rate-limited per kind).</summary>
        internal static string FormatSpaceDesync(string kind, string body, double errorMeters, double toleranceMeters, double ut)
        {
            return "space-desync kind=" + (kind ?? "?") + " body=" + (body ?? "?")
                + " errM=" + F(errorMeters) + " tolM=" + F(toleranceMeters, "F0") + " ut=" + F(ut, "F2");
        }

        // ---------------------------------------------------------------- EVE (reflection)

        /// <summary>The GameObject name EVE gives a cloud layer's CloudsPQS (<c>CloudsObject.Apply</c>).</summary>
        internal const string EveLayerObjectPrefix = "EVE Clouds: ";

        internal const string EveChannelPrefix = "eve.";

        /// <summary>One EVE cloud layer (a live <c>Atmosphere.CloudsPQS</c>) as the probe reads it.</summary>
        internal struct EveLayerState
        {
            internal object Body;
            internal string BodyName;
            internal object Sphere;
            internal bool? SphereActive;
            internal bool? Scaled;
            /// <summary>Null when the field could not be read; false for a layer with no volumetric part.</summary>
            internal bool? VolumePresent;
            internal bool? VolumeEnabled;
            internal bool? Layer2DPresent;
            internal float? VolumetricFade;
            internal float? FadeStartAltitude;
            internal float? FadeEndAltitude;
            internal double SphereOffsetMeters;
            internal double CameraAltitudeMeters;
        }

        /// <summary>The layer's channel: <c>eve.</c> plus the layer name from its GameObject name, spaces as _.</summary>
        internal static string EveLayerChannel(string objectName)
        {
            string name = objectName;
            if (name != null && name.StartsWith(EveLayerObjectPrefix, StringComparison.Ordinal))
                name = name.Substring(EveLayerObjectPrefix.Length);
            if (name != null)
                name = name.Trim();
            if (string.IsNullOrEmpty(name))
                name = "?";
            return EveChannelPrefix + name.Replace(' ', '_');
        }

        /// <summary>
        /// True when the layer belongs to the active vessel's body: by reference when the
        /// layer's <c>celestialBody</c> was read, else by its <c>body</c> name.
        /// </summary>
        internal static bool EveLayerMatchesBody(object layerBody, string layerBodyName, object activeBody, string activeBodyName)
        {
            if (layerBody != null && activeBody != null)
                return ReferenceEquals(layerBody, activeBody);
            return layerBodyName != null && activeBodyName != null
                && string.Equals(layerBodyName, activeBodyName, StringComparison.Ordinal);
        }

        /// <summary>
        /// Orders layer channels by name (ordinal; the input index breaks a tie), makes a
        /// repeated name unique with <c>#2</c>, <c>#3</c>..., and keeps at most
        /// <paramref name="cap"/>. Returns (input index, channel) pairs.
        /// </summary>
        internal static List<KeyValuePair<int, string>> OrderEveChannels(IList<string> channels, int cap)
        {
            var order = new List<KeyValuePair<int, string>>();
            if (channels == null)
                return order;
            for (int i = 0; i < channels.Count; i++)
                order.Add(new KeyValuePair<int, string>(i, channels[i] ?? EveChannelPrefix + "?"));
            order.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Value, b.Value);
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var result = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < order.Count && result.Count < Math.Max(0, cap); i++)
            {
                string name = order[i].Value;
                seen.TryGetValue(name, out int n);
                n++;
                seen[name] = n;
                if (n > 1)
                    name += "#" + n.ToString(CultureInfo.InvariantCulture);
                result.Add(new KeyValuePair<int, string>(order[i].Key, name));
            }
            return result;
        }

        internal static string EveGlobalKey(int onBody, int total, int shown)
        {
            string key = "layers=" + onBody.ToString(CultureInfo.InvariantCulture)
                + " total=" + total.ToString(CultureInfo.InvariantCulture);
            if (shown < onBody)
                key += " shown=" + shown.ToString(CultureInfo.InvariantCulture);
            return key;
        }

        internal static string EveLayerKey(EveLayerState s)
        {
            string volume;
            if (!s.VolumePresent.HasValue) volume = "?";
            else if (!s.VolumePresent.Value) volume = "none";
            else volume = B(s.VolumeEnabled);
            return "active=" + B(s.SphereActive) + " scaled=" + B(s.Scaled)
                + " volume=" + volume + " layer2D=" + B(s.Layer2DPresent);
        }

        internal static string EveLayerVolatile(EveLayerState s)
        {
            string text;
            if (s.VolumePresent == false)
                text = "volFade=none";
            else
                text = "volFade=" + Fl(s.VolumetricFade, "F2");
            text += " sphereOffM=" + F(s.SphereOffsetMeters) + " camAltKm=" + F(s.CameraAltitudeMeters / 1000.0);
            if (s.VolumePresent == true)
            {
                text += " fadeKm=" + (s.FadeStartAltitude.HasValue ? F(s.FadeStartAltitude.Value / 1000.0, "F0") : "?")
                    + "-" + (s.FadeEndAltitude.HasValue ? F(s.FadeEndAltitude.Value / 1000.0, "F0") : "?");
            }
            return text;
        }
    }

    /// <summary>
    /// Change detection for the probe's channels. A channel logs when its key differs from
    /// the last LOGGED key; a channel that changes again within
    /// <see cref="RenderProbe.ChangeMinIntervalSeconds"/> is held and logged once the
    /// interval has passed, if it still differs, so the final state of a burst is always
    /// written. One instance per probe; no static state.
    /// </summary>
    internal sealed class RenderProbeChangeTracker
    {
        private sealed class Entry
        {
            internal string LoggedKey;
            internal double LoggedAt;
            internal int HeldPolls;
        }

        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly double minIntervalSeconds;

        internal RenderProbeChangeTracker(double minIntervalSeconds)
        {
            this.minIntervalSeconds = minIntervalSeconds;
        }

        /// <summary>Records <paramref name="key"/> as logged (a snapshot line), with no change line.</summary>
        internal void Seed(string channel, string key, double nowSeconds)
        {
            if (!entries.TryGetValue(channel, out Entry e))
            {
                e = new Entry();
                entries[channel] = e;
            }
            e.LoggedKey = key;
            e.LoggedAt = nowSeconds;
            e.HeldPolls = 0;
        }

        /// <summary>
        /// True when a change line should be written now. A channel never seen before is a
        /// change against <c>null</c>. <paramref name="previousKey"/> is the last logged key,
        /// <paramref name="heldPolls"/> the polls the change waited out the interval.
        /// </summary>
        internal bool TryEmit(string channel, string key, double nowSeconds, out string previousKey, out int heldPolls)
        {
            previousKey = null;
            heldPolls = 0;
            if (!entries.TryGetValue(channel, out Entry e))
            {
                entries[channel] = new Entry { LoggedKey = key, LoggedAt = nowSeconds };
                return true;
            }
            if (string.Equals(e.LoggedKey, key, StringComparison.Ordinal))
            {
                e.HeldPolls = 0;
                return false;
            }
            if (nowSeconds >= e.LoggedAt && nowSeconds - e.LoggedAt < minIntervalSeconds)
            {
                e.HeldPolls++;
                return false;
            }
            previousKey = e.LoggedKey;
            heldPolls = e.HeldPolls;
            e.LoggedKey = key;
            e.LoggedAt = nowSeconds;
            e.HeldPolls = 0;
            return true;
        }

        /// <summary>
        /// Drops every channel not in <paramref name="live"/> and returns their names, so a
        /// channel that stopped existing (a Scatterer body that unloaded its manager is still
        /// listed; a body list that shrank is not) is logged as gone once.
        /// </summary>
        internal List<string> RemoveMissing(ICollection<string> live, string prefix)
        {
            var gone = new List<string>();
            foreach (string channel in entries.Keys)
            {
                if (prefix != null && !channel.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                if (!live.Contains(channel))
                    gone.Add(channel);
            }
            gone.Sort(StringComparer.Ordinal);
            for (int i = 0; i < gone.Count; i++)
                entries.Remove(gone[i]);
            return gone;
        }

        internal void Clear()
        {
            entries.Clear();
        }
    }
}
