using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The flight render probe (design <c>docs/dev/design-render-probe.md</c>, todo
    /// RENDER-PROBE-WHITE-MASK). Behind the <c>renderProbe</c> setting: when it turns on,
    /// mid-flight included, it logs one full snapshot, then polls at
    /// <see cref="RenderProbe.PollIntervalSeconds"/> and logs only the channels that
    /// changed; Ctrl+Shift+Y writes a numbered MARK and a fresh snapshot. While the setting
    /// is off Update reads one bool and returns, and the origin-shift handler returns at
    /// its first line.
    ///
    /// <para>Every Unity and KSP read sits in a <c>[MethodImpl(NoInlining)]</c> helper and
    /// every helper catches, so a probe read can never break the flight scene. The pure
    /// decisions and every line format live in <see cref="RenderProbe"/>.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class RenderProbeAddon : MonoBehaviour
    {
        private struct Channel
        {
            internal string Name;
            internal string Key;
            internal string Text;
        }

        /// <summary>The active vessel at one poll; Present is false when there is none.</summary>
        private struct VesselSample
        {
            internal bool Present;
            internal string Name;
            internal uint Pid;
            internal bool IsDrone;
            internal string Body;
            internal CelestialBody BodyRef;
            internal bool Packed;
            internal double Altitude;
            internal double ObtSpeed;
            internal double SrfSpeed;
            internal double X, Y, Z;
            internal double UT;
        }

        private const string ScattererChannelPrefix = "scatterer.";
        private const string MeasuredAtFrameEnd = "frameEnd";
        private const string MeasuredAtUpdate = "update";

        private readonly RenderProbeChangeTracker tracker =
            new RenderProbeChangeTracker(RenderProbe.ChangeMinIntervalSeconds);

        private RenderProbeScattererReader scatterer;
        private bool scattererLookedUp;

        private RenderProbeEveReader eve;
        private bool eveLookedUp;
        private UnityEngine.Object[] eveLayerObjects;
        private double lastEveScanRealtime = double.NaN;

        // The space channel's frame-end sample: taken after the frame rendered, so scaled
        // and local space are compared as the frame showed them.
        private Coroutine spaceFrameEndLoop;
        private CelestialBody spaceBody;
        private bool haveFrameEndSample;
        private CelestialBody frameEndBody;
        private double frameEndScaledErr, frameEndCamErr, frameEndRefDist;
        private bool frameEndScaledOff, frameEndCamOff;
        private int desyncFramesSincePoll;

        private bool probeOn;
        private bool sawOffThisScene;
        private double lastPollRealtime = double.NaN;
        private int markCount;

        // Floating origin shifts since the last poll, summed for the jump correction.
        private double shiftSumX, shiftSumY, shiftSumZ;
        private int shiftsSincePoll;

        // The active vessel at the last poll, for the jump check.
        private bool havePrevVessel;
        private uint prevVesselPid;
        private double prevX, prevY, prevZ, prevUT;

        private void Start()
        {
            try
            {
                GameEvents.onFloatingOriginShift.Add(OnFloatingOriginShift);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(RenderProbe.Tag, "origin-shift subscription failed: " + ex.GetType().Name);
            }
        }

        private void OnDestroy()
        {
            try
            {
                GameEvents.onFloatingOriginShift.Remove(OnFloatingOriginShift);
            }
            catch (Exception)
            {
                // The scene is going away; nothing to log against.
            }
            if (probeOn)
                ParsekLog.Info(RenderProbe.Tag, "scene end ut=" + RenderProbe.F(ReadUT(), "F2"));
        }

        private void Update()
        {
            if (!ReadProbeSetting())
            {
                sawOffThisScene = true;
                if (probeOn)
                {
                    probeOn = false;
                    StopSpaceFrameEndLoop();
                    ParsekLog.Info(RenderProbe.Tag, RenderProbe.FormatOff(ReadUT()));
                    tracker.Clear();
                    havePrevVessel = false;
                    ResetShiftSum();
                }
                return;
            }

            double now = ReadRealtime();
            if (!probeOn)
            {
                probeOn = true;
                StartSpaceFrameEndLoop();
                EmitSnapshot(sawOffThisScene ? "enabled" : "scene-start", 0, now);
                return;
            }

            if (ReadMarkChord())
            {
                markCount++;
                ParsekLog.Info(RenderProbe.Tag, RenderProbe.FormatMark(markCount, ReadUT()));
                EmitSnapshot("mark", markCount, now);
                return;
            }

            if (!RenderProbe.ShouldPoll(now, lastPollRealtime, RenderProbe.PollIntervalSeconds))
                return;
            lastPollRealtime = now;
            Poll(now);
        }

        private void OnFloatingOriginShift(Vector3d offset, Vector3d nonFrame)
        {
            if (!probeOn)
                return;
            shiftSumX += offset.x;
            shiftSumY += offset.y;
            shiftSumZ += offset.z;
            shiftsSincePoll++;
            double d = RenderProbe.Magnitude(offset.x, offset.y, offset.z);
            if (RenderProbe.IsOriginShiftWorthLogging(d))
            {
                ParsekLog.InfoRateLimited(RenderProbe.Tag, "origin-shift",
                    RenderProbe.FormatOriginShift(offset.x, offset.y, offset.z,
                        nonFrame.x, nonFrame.y, nonFrame.z, ReadUT()),
                    RenderProbe.EventLogIntervalSeconds);
            }
        }

        // ------------------------------------------------------------ snapshot and poll

        private void EmitSnapshot(string reason, int mark, double now)
        {
            lastPollRealtime = now;
            VesselSample vessel = ReadVesselSample();
            List<Channel> channels = CollectChannels(vessel, now, true);
            ParsekLog.Info(RenderProbe.Tag, RenderProbe.FormatSnapshotBegin(reason, ReadUT(), mark));
            tracker.Clear();
            for (int i = 0; i < channels.Count; i++)
            {
                ParsekLog.Info(RenderProbe.Tag, RenderProbe.FormatSnapshotLine(channels[i].Name, channels[i].Text));
                tracker.Seed(channels[i].Name, channels[i].Key, now);
            }
            ParsekLog.Info(RenderProbe.Tag, RenderProbe.FormatSnapshotEnd(reason, channels.Count));
            havePrevVessel = false;
            ResetShiftSum();
            CheckVesselJump(vessel);
        }

        private void Poll(double now)
        {
            VesselSample vessel = ReadVesselSample();
            List<Channel> channels = CollectChannels(vessel, now, false);
            var live = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < channels.Count; i++)
            {
                Channel c = channels[i];
                live.Add(c.Name);
                if (tracker.TryEmit(c.Name, c.Key, now, out string previous, out int held))
                    ParsekLog.Info(RenderProbe.Tag, RenderProbe.FormatChange(c.Name, c.Text, previous, held));
            }
            LogGone(tracker.RemoveMissing(live, ScattererChannelPrefix));
            LogGone(tracker.RemoveMissing(live, RenderProbe.EveChannelPrefix));
            CheckVesselJump(vessel);
        }

        private static void LogGone(List<string> gone)
        {
            for (int i = 0; i < gone.Count; i++)
                ParsekLog.Info(RenderProbe.Tag, RenderProbe.FormatChange(gone[i], "<gone>", "<listed>", 0));
        }

        private List<Channel> CollectChannels(VesselSample vessel, double now, bool rescanEve)
        {
            var channels = new List<Channel>(16);
            int shifts = shiftsSincePoll;
            int desyncFrames = desyncFramesSincePoll;
            desyncFramesSincePoll = 0;
            spaceBody = vessel.Present ? vessel.BodyRef : null;
            AddChannel(channels, "vessel", (out string key, out string text) => BuildVesselChannel(vessel, out key, out text));
            AddChannel(channels, "watch", ReadWatchChannel);
            AddChannel(channels, "warp", ReadWarpChannel);
            AddChannel(channels, "flightCamera", ReadFlightCameraChannel);
            AddChannel(channels, "cameras", ReadCamerasChannel);
            AddChannel(channels, "origin", (out string key, out string text) => ReadOriginChannel(shifts, out key, out text));
            AddScattererChannels(channels);
            AddChannel(channels, "space",
                (out string key, out string text) => ReadSpaceChannel(vessel, desyncFrames, out key, out text));
            AddEveChannels(channels, vessel, now, rescanEve);
            return channels;
        }

        private delegate void ChannelReader(out string key, out string text);

        private static void AddChannel(List<Channel> channels, string name, ChannelReader read)
        {
            string key, text;
            try
            {
                read(out key, out text);
            }
            catch (Exception ex)
            {
                key = "error=" + ex.GetType().Name;
                text = key;
            }
            channels.Add(new Channel { Name = name, Key = key, Text = text });
        }

        private void ResetShiftSum()
        {
            shiftSumX = shiftSumY = shiftSumZ = 0.0;
            shiftsSincePoll = 0;
        }

        // ------------------------------------------------------------ vessel jump

        private void CheckVesselJump(VesselSample v)
        {
            double sx = shiftSumX, sy = shiftSumY, sz = shiftSumZ;
            ResetShiftSum();
            if (!v.Present)
            {
                havePrevVessel = false;
                return;
            }
            if (havePrevVessel && v.Pid == prevVesselPid)
            {
                double corrected = RenderProbe.CorrectedJumpMeters(prevX, prevY, prevZ, v.X, v.Y, v.Z, sx, sy, sz);
                double gameSeconds = v.UT - prevUT;
                double speed = Math.Max(v.ObtSpeed, v.SrfSpeed);
                if (RenderProbe.IsUnexpectedJump(corrected, speed, gameSeconds))
                {
                    ParsekLog.InfoRateLimited(RenderProbe.Tag, "vessel-jump",
                        RenderProbe.FormatVesselJump(v.Name, v.Pid, v.IsDrone, corrected,
                            RenderProbe.Distance(prevX, prevY, prevZ, v.X, v.Y, v.Z),
                            RenderProbe.Magnitude(sx, sy, sz), speed, gameSeconds, v.UT),
                        RenderProbe.EventLogIntervalSeconds);
                }
            }
            havePrevVessel = true;
            prevVesselPid = v.Pid;
            prevX = v.X; prevY = v.Y; prevZ = v.Z; prevUT = v.UT;
        }

        // ------------------------------------------------------------ Scatterer

        private void AddScattererChannels(List<Channel> channels)
        {
            if (!scattererLookedUp)
            {
                scattererLookedUp = true;
                Type root = null;
                try
                {
                    root = RenderProbeScattererReader.FindType(
                        AppDomain.CurrentDomain.GetAssemblies(), RenderProbeScattererReader.RootTypeNames);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(RenderProbe.Tag, "Scatterer lookup failed: " + ex.GetType().Name);
                }
                scatterer = new RenderProbeScattererReader(root,
                    message => ParsekLog.Warn(RenderProbe.Tag, message));
                if (scatterer.Installed)
                    ParsekLog.Info(RenderProbe.Tag, "Scatterer found: type=" + root.FullName
                        + " assembly=" + root.Assembly.GetName().Name);
                else
                    ParsekLog.Info(RenderProbe.Tag, "Scatterer not installed");
            }
            if (!scatterer.Installed)
                return;

            object instance = null;
            RenderProbe.ScattererGlobalState global;
            List<RenderProbe.ScattererBodyState> bodies;
            int configured;
            try
            {
                instance = scatterer.ReadInstance();
                global = scatterer.ReadGlobal(instance);
                bodies = scatterer.ReadBodies(instance, out configured);
            }
            catch (Exception ex)
            {
                string err = "error=" + ex.GetType().Name;
                channels.Add(new Channel { Name = "scatterer", Key = err, Text = err });
                return;
            }

            int found = 0;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].Found == true) found++;
            global.ConfiguredBodies = configured;
            global.FoundBodies = found;

            string globalKey = RenderProbe.ScattererGlobalKey(global,
                DescribeUnityObject(global.NearCamera),
                DescribeUnityObject(global.FarCamera),
                DescribeUnityObject(global.ScaledSpaceCamera));
            channels.Add(new Channel { Name = "scatterer", Key = globalKey, Text = globalKey });

            for (int i = 0; i < bodies.Count; i++)
            {
                RenderProbe.ScattererBodyState b = bodies[i];
                // A body Scatterer never found in this install's system has nothing to render.
                if (b.Found != true)
                    continue;
                string key = RenderProbe.ScattererBodyKey(b);
                channels.Add(new Channel
                {
                    Name = RenderProbe.ScattererBodyChannel(b.Name),
                    Key = key,
                    Text = RenderProbe.Join(key, RenderProbe.ScattererBodyVolatile(b)),
                });
            }
        }

        // ------------------------------------------------------------ space (stock)

        private void StartSpaceFrameEndLoop()
        {
            haveFrameEndSample = false;
            desyncFramesSincePoll = 0;
            frameEndScaledOff = frameEndCamOff = false;
            if (spaceFrameEndLoop == null)
                spaceFrameEndLoop = StartCoroutine(SpaceFrameEndLoop());
        }

        private void StopSpaceFrameEndLoop()
        {
            if (spaceFrameEndLoop != null)
            {
                StopCoroutine(spaceFrameEndLoop);
                spaceFrameEndLoop = null;
            }
            haveFrameEndSample = false;
            spaceBody = null;
            frameEndBody = null;
        }

        /// <summary>
        /// Runs only while the probe is on: after each rendered frame, compares where scaled
        /// space and local space put the focused body and the camera, keeps the last result
        /// for the next poll, counts out-of-sync frames, and logs a <c>space-desync</c> line
        /// when a comparison goes from in sync to out of sync.
        /// </summary>
        private IEnumerator SpaceFrameEndLoop()
        {
            var frameEnd = new WaitForEndOfFrame();
            while (true)
            {
                yield return frameEnd;
                if (probeOn)
                    SampleSpaceAtFrameEnd();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SampleSpaceAtFrameEnd()
        {
            try
            {
                CelestialBody body = spaceBody;
                if (body == null)
                {
                    haveFrameEndSample = false;
                    frameEndScaledOff = frameEndCamOff = false;
                    return;
                }
                MeasureSpace(body, out double scaledErr, out double camErr, out double refDist);
                if (!ReferenceEquals(frameEndBody, body))
                    frameEndScaledOff = frameEndCamOff = false;
                frameEndBody = body;
                frameEndScaledErr = scaledErr;
                frameEndCamErr = camErr;
                frameEndRefDist = refDist;
                haveFrameEndSample = true;

                double tol = RenderProbe.SyncToleranceMeters(refDist);
                bool scaledOff = RenderProbe.IsOutOfSync(scaledErr, tol);
                bool camOff = RenderProbe.IsOutOfSync(camErr, tol);
                if (scaledOff || camOff)
                    desyncFramesSincePoll++;
                if (scaledOff && !frameEndScaledOff)
                    ParsekLog.InfoRateLimited(RenderProbe.Tag, "space-desync-scaled",
                        RenderProbe.FormatSpaceDesync("scaled", body.bodyName, scaledErr, tol, ReadUT()),
                        RenderProbe.EventLogIntervalSeconds);
                if (camOff && !frameEndCamOff)
                    ParsekLog.InfoRateLimited(RenderProbe.Tag, "space-desync-cam",
                        RenderProbe.FormatSpaceDesync("cam", body.bodyName, camErr, tol, ReadUT()),
                        RenderProbe.EventLogIntervalSeconds);
                frameEndScaledOff = scaledOff;
                frameEndCamOff = camOff;
            }
            catch (Exception)
            {
                haveFrameEndSample = false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ReadSpaceChannel(VesselSample v, int desyncFrames, out string key, out string text)
        {
            CelestialBody body = v.Present ? v.BodyRef : null;
            if (body == null)
            {
                key = RenderProbe.SpaceKey(null, null, null, null, null, null, null);
                text = key;
                return;
            }
            double scaledErr, camErr, refDist;
            string at;
            if (haveFrameEndSample && ReferenceEquals(frameEndBody, body))
            {
                scaledErr = frameEndScaledErr;
                camErr = frameEndCamErr;
                refDist = frameEndRefDist;
                at = MeasuredAtFrameEnd;
            }
            else
            {
                MeasureSpace(body, out scaledErr, out camErr, out refDist);
                at = MeasuredAtUpdate;
            }
            double tol = RenderProbe.SyncToleranceMeters(refDist);
            CelestialBody refBody = FlightGlobals.currentMainBody;
            bool? rotatingFrame = refBody != null ? FlightGlobals.RefFrameIsRotating : (bool?)null;
            double threshold = body.inverseRotThresholdAltitude;
            key = RenderProbe.SpaceKey(body.bodyName, refBody != null ? refBody.bodyName : null,
                rotatingFrame, body.inverseRotation,
                RenderProbe.ExpectedRotatingFrame(body.rotates, v.Altitude, threshold),
                RenderProbe.SyncState(scaledErr, tol), RenderProbe.SyncState(camErr, tol));
            text = RenderProbe.Join(key,
                RenderProbe.SpaceVolatile(threshold, scaledErr, camErr, tol, desyncFrames, at));
        }

        /// <summary>
        /// Where scaled space draws <paramref name="body"/> and the camera, brought back to
        /// local space (<c>ScaledSpace.ScaledToLocalSpace</c>), against where local space has
        /// them (<c>CelestialBody.position</c>, the flight camera). <paramref name="refDist"/>
        /// is the larger distance of the two compared local points from the world origin.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MeasureSpace(CelestialBody body, out double scaledErr, out double camErr, out double refDist)
        {
            scaledErr = double.NaN;
            camErr = double.NaN;
            refDist = double.NaN;
            if (body == null)
                return;
            Vector3d bodyPos = body.position;
            refDist = bodyPos.magnitude;
            if (body.scaledBody != null)
            {
                Vector3d drawn = ScaledSpace.ScaledToLocalSpace(body.scaledBody.transform.position);
                scaledErr = (drawn - bodyPos).magnitude;
            }
            ScaledCamera scaledCamera = ScaledCamera.Instance;
            FlightCamera fc = FlightCamera.fetch;
            // In map view stock turns ScaledCamera off and the map camera drives the scaled
            // camera, so it is nowhere near the flight camera by design: no camera reading then.
            if (scaledCamera != null && scaledCamera.enabled && !MapView.MapIsEnabled
                && fc != null && fc.mainCamera != null)
            {
                Vector3d camPos = fc.mainCamera.transform.position;
                Vector3d drawnCam = ScaledSpace.ScaledToLocalSpace(scaledCamera.transform.position);
                camErr = (drawnCam - camPos).magnitude;
                refDist = Math.Max(refDist, camPos.magnitude);
            }
        }

        // ------------------------------------------------------------ EVE

        private void AddEveChannels(List<Channel> channels, VesselSample vessel, double now, bool rescan)
        {
            if (!eveLookedUp)
            {
                eveLookedUp = true;
                Type layerType = null;
                try
                {
                    layerType = RenderProbeEveReader.FindType(AppDomain.CurrentDomain.GetAssemblies());
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(RenderProbe.Tag, "EVE lookup failed: " + ex.GetType().Name);
                }
                eve = new RenderProbeEveReader(layerType, message => ParsekLog.Warn(RenderProbe.Tag, message));
                if (eve.Installed)
                    ParsekLog.Info(RenderProbe.Tag, "EVE found: type=" + layerType.FullName
                        + " assembly=" + layerType.Assembly.GetName().Name);
                else
                    ParsekLog.Info(RenderProbe.Tag, "EVE not installed");
            }
            if (!eve.Installed)
                return;

            var names = new List<string>();
            var states = new List<RenderProbe.EveLayerState>();
            int total = 0;
            try
            {
                if (rescan || eveLayerObjects == null
                    || RenderProbe.ShouldPoll(now, lastEveScanRealtime, RenderProbe.EveRescanIntervalSeconds))
                {
                    eveLayerObjects = FindEveLayerObjects(eve.CloudsPqsType);
                    lastEveScanRealtime = now;
                }
                for (int i = 0; i < eveLayerObjects.Length; i++)
                {
                    UnityEngine.Object layer = eveLayerObjects[i];
                    if (!IsAliveUnityObject(layer))
                        continue;
                    total++;
                    RenderProbe.EveLayerState state = eve.ReadLayer(layer);
                    if (!vessel.Present
                        || !RenderProbe.EveLayerMatchesBody(state.Body, state.BodyName, vessel.BodyRef, vessel.Body))
                        continue;
                    MeasureEveLayer(state.Sphere, vessel.BodyRef,
                        out state.SphereOffsetMeters, out state.CameraAltitudeMeters);
                    names.Add(RenderProbe.EveLayerChannel(ReadUnityObjectName(layer)));
                    states.Add(state);
                }
            }
            catch (Exception ex)
            {
                string err = "error=" + ex.GetType().Name;
                channels.Add(new Channel { Name = "eve", Key = err, Text = err });
                return;
            }

            List<KeyValuePair<int, string>> shown = RenderProbe.OrderEveChannels(names, RenderProbe.MaxEveLayers);
            string globalKey = RenderProbe.EveGlobalKey(states.Count, total, shown.Count);
            channels.Add(new Channel { Name = "eve", Key = globalKey, Text = globalKey });
            for (int i = 0; i < shown.Count; i++)
            {
                RenderProbe.EveLayerState s = states[shown[i].Key];
                string key = RenderProbe.EveLayerKey(s);
                channels.Add(new Channel
                {
                    Name = shown[i].Value,
                    Key = key,
                    Text = RenderProbe.Join(key, RenderProbe.EveLayerVolatile(s)),
                });
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UnityEngine.Object[] FindEveLayerObjects(Type layerType)
        {
            if (layerType == null)
                return new UnityEngine.Object[0];
            return UnityEngine.Object.FindObjectsOfType(layerType) ?? new UnityEngine.Object[0];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsAliveUnityObject(UnityEngine.Object o)
        {
            return o != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadUnityObjectName(UnityEngine.Object o)
        {
            return o != null ? o.name : null;
        }

        /// <summary>
        /// The layer sphere's distance from the body centre (EVE parents the layer to the
        /// body's PQS, so this is 0 while both sit in one frame) and the flight camera's
        /// altitude over the body as EVE's <c>checkVisible</c> measures it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MeasureEveLayer(object sphere, CelestialBody body, out double sphereOffset, out double camAltitude)
        {
            sphereOffset = double.NaN;
            camAltitude = double.NaN;
            if (body == null)
                return;
            Vector3d bodyPos = body.position;
            var component = sphere as Component;
            if (component != null)
                sphereOffset = ((Vector3d)component.transform.position - bodyPos).magnitude;
            FlightCamera fc = FlightCamera.fetch;
            if (fc != null && fc.mainCamera != null)
                camAltitude = ((Vector3d)fc.mainCamera.transform.position - bodyPos).magnitude - body.Radius;
        }

        // ------------------------------------------------------------ Unity / KSP reads
        // Each helper is NoInlining so no method a unit test can reach compiles a Unity or
        // KSP call, and each catches so a probe read never throws into Update.

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadProbeSetting()
        {
            try
            {
                ParsekSettings s = ParsekSettings.Current;
                return s != null && s.renderProbe;
            }
            catch (Exception)
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadRealtime()
        {
            return Time.realtimeSinceStartup;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadUT()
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadMarkChord()
        {
            return RenderProbe.IsMarkChord(
                Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl),
                Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                Input.GetKeyDown(KeyCode.Y));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string DescribeUnityObject(object o)
        {
            if (o == null)
                return "null";
            var uo = o as UnityEngine.Object;
            if (uo == null)
                return ReferenceEquals(uo, null) ? o.GetType().Name : "destroyed";
            var cam = uo as Camera;
            if (cam != null)
                return RenderProbe.Name(cam.name) + "(enabled=" + RenderProbe.B(cam.enabled) + ")";
            return RenderProbe.Name(uo.name);
        }

        /// <summary>
        /// The drone or the ship, whichever holds focus, sampled once per poll: a CAMERA-OK
        /// read in scripts/arch/far_watch_sites.toml (the probe logs what the camera sees).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static VesselSample ReadVesselSample()
        {
            var s = new VesselSample();
            try
            {
                Vessel v = FlightGlobals.ActiveVessel;
                if (v == null)
                    return s;
                s.Name = v.vesselName;
                s.Pid = v.persistentId;
                s.IsDrone = CameraDrone.Is(v);
                s.BodyRef = v.mainBody;
                s.Body = v.mainBody != null ? v.mainBody.bodyName : null;
                s.Packed = v.packed;
                s.Altitude = v.altitude;
                s.ObtSpeed = v.obt_speed;
                s.SrfSpeed = v.srfSpeed;
                Vector3 pos = v.transform.position;
                s.X = pos.x; s.Y = pos.y; s.Z = pos.z;
                s.UT = Planetarium.GetUniversalTime();
                s.Present = true;
            }
            catch (Exception)
            {
                s.Present = false;
            }
            return s;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BuildVesselChannel(VesselSample v, out string key, out string text)
        {
            bool map = MapView.MapIsEnabled;
            bool droneExists = CameraDroneIdentity.Exists;
            key = RenderProbe.VesselKey(v.Present, v.Name, v.Pid, v.IsDrone, droneExists,
                CameraDroneIdentity.DronePid, CameraDroneIdentity.ShipPid, CameraDroneIdentity.RewatchNoShip,
                v.Body, v.Packed, map);
            text = v.Present
                ? RenderProbe.Join(key, RenderProbe.VesselVolatile(v.Altitude, v.ObtSpeed, v.SrfSpeed,
                    RenderProbe.Magnitude(v.X, v.Y, v.Z)))
                : key;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadWatchChannel(out string key, out string text)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null)
            {
                key = RenderProbe.WatchKey(false, false, -1, null);
                text = key;
                return;
            }
            WatchModeController watch = flight.WatchMode;
            FarWatchController far = flight.FarWatch;
            key = RenderProbe.WatchKey(true,
                watch != null && watch.IsWatchingGhost,
                watch != null ? watch.WatchedRecordingIndex : -1,
                far != null ? far.State.ToString() : null);
            text = key;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadWarpChannel(out string key, out string text)
        {
            key = RenderProbe.WarpKey(TimeWarp.CurrentRateIndex, TimeWarp.CurrentRate, TimeWarp.WarpMode.ToString());
            text = key;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadFlightCameraChannel(out string key, out string text)
        {
            FlightCamera fc = FlightCamera.fetch;
            if (fc == null)
            {
                key = RenderProbe.FlightCameraKey(false, null, null, null, null, null, 0f, false);
                text = key;
                return;
            }
            Transform target = fc.Target;
            string targetName = fc.vesselTarget != null ? fc.vesselTarget.vesselName
                : (target != null ? target.name : null);
            key = RenderProbe.FlightCameraKey(true, fc.mode.ToString(), fc.FoRMode.ToString(),
                fc.targetMode.ToString(), targetName,
                fc.mainCamera != null ? fc.mainCamera.name : null,
                fc.FieldOfView, fc.updateActive);
            text = RenderProbe.Join(key, RenderProbe.FlightCameraVolatile(fc.Distance));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadCamerasChannel(out string key, out string text)
        {
            Camera[] all = Camera.allCameras;
            var infos = new List<RenderProbe.CameraInfo>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                Camera c = all[i];
                if (c == null)
                    continue;
                infos.Add(new RenderProbe.CameraInfo
                {
                    Name = c.name,
                    Depth = c.depth,
                    Near = c.nearClipPlane,
                    Far = c.farClipPlane,
                    CullingMask = c.cullingMask,
                    ClearFlags = c.clearFlags.ToString(),
                    HasTargetTexture = c.targetTexture != null,
                });
            }
            key = RenderProbe.CamerasKey(infos);
            text = key;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadOriginChannel(int shiftsSinceLastPoll, out string key, out string text)
        {
            bool present = FloatingOrigin.fetch != null;
            Vector3d frame = present ? Krakensbane.GetFrameVelocity() : Vector3d.zero;
            bool kbActive = frame.sqrMagnitude > 0.0;
            key = RenderProbe.OriginKey(present, kbActive);
            text = present
                ? RenderProbe.Join(key, RenderProbe.OriginVolatile(frame.x, frame.y, frame.z, shiftsSinceLastPoll))
                : key;
        }
    }
}
