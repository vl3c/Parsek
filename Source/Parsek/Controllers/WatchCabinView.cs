using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The view from a crew seat of the watched ship (docs/dev/design-far-watch.md 7.9): one more
    /// mounted camera on V's round. The cabin (<see cref="GhostCabin"/>) is drawn by a camera of
    /// its own over the flight picture, as stock draws its own IVA, and the flight picture is taken
    /// from the same eye, so the replayed scenery shows through the windows. Stock's own IVA cannot
    /// be used: it always shows the active vessel.
    /// </summary>
    internal sealed class WatchCabinView
    {
        private const string Tag = "CameraFollow";
        // InternalCamera: its lens at rest and the ends of its zoom, in shares of that lens.
        private const float FallbackLensDegrees = 60f;
        private const float ZoomInShare = 0.333f;
        private const float ZoomOutShare = 2f;
        // InternalSpaceOverlay.Setup: stock's other camera of the internal space.
        private const int CabinLayers = (1 << 16) | (1 << 20);
        private const float CabinCameraDepth = 2f;
        // The flight camera while stock shows an IVA.
        private const float FlightNearClip = 0.1f;
        private const float CabinFarClip = 100f;
        // InternalCamera.orbitFactor, and the share of a second's turn its arrow keys make.
        private const float LookFactor = 20f;
        private const float KeyLookFactor = 20f;

        // Interiors that would not build; left out of V's round for the rest of the scene.
        private readonly HashSet<string> unusableInteriors = new HashSet<string>(StringComparer.Ordinal);

        private GhostCabin cabin;
        private Camera camera;
        private float pitch, yaw;
        private bool looking;
        private bool orbitSpeed;
        private bool orbitSpeedRead;

        /// <summary>The cabins of a ship as entries of V's round, after its mounted cameras.</summary>
        internal List<WatchMountedCamera> ReadCabinCameras(ConfigNode snapshot, Func<string, string> partNameOf,
            CrewSeating seating)
        {
            List<GhostCabinSpec> cabins = GhostCabinRules.ReadCabins(snapshot, partNameOf, UsableInterior, seating);
            var cameras = new List<WatchMountedCamera>();
            float lens = cabins.Count > 0 ? ReadRestLens() : FallbackLensDegrees;
            for (int i = 0; i < cabins.Count; i++)
                cameras.Add(EntryOf(cabins[i], lens));
            return cameras;
        }

        internal static WatchMountedCamera EntryOf(GhostCabinSpec cabin, float lens)
        {
            return new WatchMountedCamera
            {
                PartPid = cabin.PartPid,
                PartName = cabin.PartName,
                ModuleIndex = WatchMountedCamera.CabinModuleIndex,
                Name = GhostCabinRules.ViewName(cabin),
                Cabin = cabin,
                FovStart = lens,
                FovMin = lens * ZoomInShare,
                FovMax = lens * ZoomOutShare,
                NearClip = FlightNearClip
            };
        }

        private string UsableInterior(string partName)
        {
            string interior = GhostCabin.InteriorOfPart(partName);
            return interior != null && !unusableInteriors.Contains(interior) ? interior : null;
        }

        // InternalCamera.initialZoom: the lens stock's IVA opens with, a mod's or player's one included.
        private static float ReadRestLens()
        {
            InternalCamera stock = InternalCamera.Instance;
            FieldInfo field = typeof(InternalCamera).GetField("initialZoom", BindingFlags.Instance | BindingFlags.NonPublic);
            float lens = stock != null && field != null ? (float)field.GetValue(stock) : 0f;
            return lens > 1f && lens < 120f ? lens : FallbackLensDegrees;
        }

        /// <summary>A newly chosen cabin opens with the head straight.</summary>
        internal void ResetLook()
        {
            pitch = 0f;
            yaw = 0f;
            looking = false;
        }

        /// <summary>
        /// The cabin and its camera stand ready for <paramref name="entry"/>: kept for the same
        /// part and crew, built anew for others. False when the interior cannot be built; it is
        /// then left out of V's round.
        /// </summary>
        internal bool Ensure(WatchMountedCamera entry)
        {
            GhostCabinSpec spec = entry.Cabin;
            if (cabin != null && cabin.Alive && camera != null && spec.SameCabin(cabin.Spec))
            {
                SetShown(true);
                return true;
            }
            Close("another cabin");
            cabin = GhostCabin.Build(spec, out string reason);
            if (cabin == null)
            {
                unusableInteriors.Add(spec.InteriorName);
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Watch cabin view cannot be shown: interior={0} part={1} pid={2} reason={3}",
                    spec.InteriorName, spec.PartName, spec.PartPid, reason));
                return false;
            }
            camera = CreateCamera();
            orbitSpeedRead = false;
            return true;
        }

        private static Camera CreateCamera()
        {
            var holder = new GameObject("ParsekCabinCamera");
            holder.transform.SetParent(InternalSpace.Instance.transform, false);
            Camera made = holder.AddComponent<Camera>();
            Camera stock = InternalCamera.Instance != null ? InternalCamera.Instance.GetComponent<Camera>() : null;
            if (stock != null)
                made.CopyFrom(stock);
            else
            {
                made.cullingMask = CabinLayers;
                made.clearFlags = CameraClearFlags.Depth;
                made.depth = CabinCameraDepth;
                made.allowHDR = false;
            }
            made.farClipPlane = CabinFarClip;
            made.enabled = true;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Watch cabin camera made: fromStock={0} mask=0x{1:X} clear={2} depth={3:F1} near={4:F3}",
                stock != null, made.cullingMask, made.clearFlags, made.depth, made.nearClipPlane));
            return made;
        }

        /// <summary>Turns the cabin with its part on the replayed ship and gives the eye's pose in
        /// the world for the flight picture.</summary>
        internal bool Place(Transform part, float fov, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            if (cabin == null || !cabin.Alive || camera == null || FlightGlobals.ActiveVessel == null) return false;
            cabin.Place(part, Quaternion.Euler(pitch, yaw, 0f), out Vector3 eye, out Quaternion eyeTurn, out position, out rotation);
            camera.transform.position = eye;
            camera.transform.rotation = eyeTurn;
            camera.fieldOfView = fov;
            return true;
        }

        /// <summary>
        /// The head's turn from the player's input: the right mouse button held as on the watch
        /// camera, the camera keys, and stock's reset key. The keys are read past the camera lock
        /// the mounted view holds itself.
        /// </summary>
        internal void StepLook(bool pointerOverWindow)
        {
            if (FlightDriver.Pause) return;
            float speed = GameSettings.VAB_CAMERA_ORBIT_SENS * LookFactor;
            if (Input.GetMouseButtonDown(1)) looking = !pointerOverWindow;
            else if (!Input.GetMouseButton(1)) looking = false;
            float pitchStep = 0f, yawStep = 0f;
            if (looking)
            {
                yawStep += Input.GetAxis("Mouse X") * speed;
                pitchStep -= Input.GetAxis("Mouse Y") * speed;
            }
            if (!InputFocusGuard.IsTextFieldFocused())
            {
                float keyStep = speed * KeyLookFactor * Time.unscaledDeltaTime;
                if (GameSettings.CAMERA_ORBIT_UP.GetKey(true)) pitchStep -= keyStep;
                if (GameSettings.CAMERA_ORBIT_DOWN.GetKey(true)) pitchStep += keyStep;
                if (GameSettings.CAMERA_ORBIT_LEFT.GetKey(true)) yawStep -= keyStep;
                if (GameSettings.CAMERA_ORBIT_RIGHT.GetKey(true)) yawStep += keyStep;
                if (GameSettings.CAMERA_RESET.GetKeyDown(true)) ResetLook();
            }
            TurnHead(pitchStep, yawStep);
        }

        internal bool TryTurnHeadToLimit(string direction, out float newPitch, out float newYaw)
        {
            const float Far = 360f;
            bool known = true;
            switch (direction)
            {
                case "up": TurnHead(-Far, 0f); break;
                case "down": TurnHead(Far, 0f); break;
                case "left": TurnHead(0f, -Far); break;
                case "right": TurnHead(0f, Far); break;
                case "ahead": ResetLook(); break;
                default: known = false; break;
            }
            newPitch = pitch;
            newYaw = yaw;
            return known;
        }

        internal void TurnHead(float pitchStep, float yawStep)
        {
            if (pitchStep == 0f && yawStep == 0f) return;
            InternalCamera stock = InternalCamera.Instance;
            GhostCabinRules.StepLook(ref pitch, ref yaw, pitchStep, yawStep,
                stock != null ? stock.minPitch : -30f, stock != null ? stock.maxPitch : 60f, stock != null ? stock.maxRot : 60f);
            ParsekLog.VerboseRateLimited(Tag, "watch-cabin-look", string.Format(CultureInfo.InvariantCulture,
                "Watch cabin view head turned: pitch={0:F1} yaw={1:F1}", pitch, yaw), 1.0);
        }

        /// <summary>This frame's values on the instruments, from the replayed ship alone.</summary>
        internal void ShowReadings(GhostPlaybackState state, CelestialBody body, Transform part)
        {
            if (cabin == null || !cabin.Alive || body == null) return;
            Vector3? velocity = null;
            if (state.lastInterpolatedSurfaceVelocitySource != GhostSurfaceVelocitySource.None)
                velocity = state.lastInterpolatedSurfaceVelocity;
            GhostCabinReadings readings = ReadingsAt(body, part.position, part.rotation, velocity, ReadThrottle(state));
            // The first reading between the two switch heights is the surface speed, stock's own at a launch.
            orbitSpeed = GhostCabinRules.OrbitSpeedShown(orbitSpeedRead && orbitSpeed, readings.Altitude, body.Radius,
                body.navballSwitchRadiusMult, body.navballSwitchRadiusMultLow);
            orbitSpeedRead = true;
            readings.OrbitSpeed = orbitSpeed;
            cabin.ShowReadings(ref readings);
        }

        /// <summary>The instruments' values for a ship at a place, turn and surface velocity (null:
        /// not known), with stock's own definitions (<c>FlightGlobals.UpdateInformation</c>).</summary>
        internal static GhostCabinReadings ReadingsAt(CelestialBody body, Vector3d position, Quaternion rotation,
            Vector3? surfaceVelocity, float throttle)
        {
            var readings = new GhostCabinReadings
            {
                PartRotation = rotation,
                Up = (Vector3)(position - body.position).normalized,
                Altitude = body.GetAltitude(position),
                HasVelocity = surfaceVelocity.HasValue,
                Throttle = throttle
            };
            // Stock's north: along the ground towards the pole.
            Vector3 pole = body.position + (Vector3d)body.transform.up * body.Radius - position;
            readings.North = Vector3.ProjectOnPlane(pole, readings.Up).normalized;
            if (surfaceVelocity.HasValue)
            {
                readings.SurfaceVelocity = surfaceVelocity.Value;
                readings.OrbitVelocity = (Vector3d)surfaceVelocity.Value + body.getRFrmVel(position);
            }
            readings.RadarAltitude = GhostCabinRules.RadarHeight(readings.Altitude,
                LiveGround.ReadAltitude(body, body.GetLatitude(position), body.GetLongitude(position)));
            if (body.atmosphere && readings.Altitude < body.atmosphereDepth)
                readings.AirGauge = GhostCabinRules.AirGauge(DensityAt(body, readings.Altitude), DensityAt(body, 0.0));
            return readings;
        }

        private static double DensityAt(CelestialBody body, double altitude)
        {
            return body.GetDensity(body.GetPressure(altitude), body.GetTemperature(altitude));
        }

        // The strongest engine a throttle controls; a solid rocket burns whatever the lever says.
        internal static float ReadThrottle(GhostPlaybackState state)
        {
            float throttle = 0f;
            if (state.engineInfos != null)
                foreach (EngineGhostInfo engine in state.engineInfos.Values)
                    if (engine != null && (engine.engine == null || !engine.engine.throttleLocked))
                        throttle = Mathf.Max(throttle, engine.currentPower);
            return Mathf.Clamp01(throttle);
        }

        /// <summary>
        /// The cabin's part of the picture check: how far the cabin's own camera looks from the
        /// flight picture once both are in world axes, how far the interior sun stands from the
        /// real one, and what the instruments show.
        /// </summary>
        internal string DescribePicture(Camera flight)
        {
            if (cabin == null || !cabin.Alive || camera == null) return "cabin=none";
            Quaternion toWorld = InternalSpace.InternalToWorld(Quaternion.identity);
            float turn = Quaternion.Angle(toWorld * camera.transform.rotation, flight.transform.rotation);
            float sunTurn = -1f;
            IVASun sun = InternalSpace.Instance.GetComponentInChildren<IVASun>(true);
            if (sun == null) sun = UnityEngine.Object.FindObjectOfType<IVASun>();
            if (sun != null && Sun.Instance != null)
                sunTurn = Quaternion.Angle(toWorld * sun.transform.rotation, Sun.Instance.transform.rotation);
            return string.Format(CultureInfo.InvariantCulture,
                "cabin={0} drawn={1} cabinTurnErrDeg={2:F2} lensErrDeg={3:F2} sunTurnErrDeg={4:F2} {5}",
                cabin.InteriorName, camera.isActiveAndEnabled, turn, Mathf.Abs(camera.fieldOfView - flight.fieldOfView),
                sunTurn, cabin.DescribeInstruments());
        }

        /// <summary>The cabin off the picture, kept for the way back (the map, a pause in the ghost's drawing).</summary>
        internal void SetShown(bool shown)
        {
            if (cabin != null) cabin.SetShown(shown);
            if (camera != null && camera.gameObject.activeSelf != shown) camera.gameObject.SetActive(shown);
        }

        internal void Close(string reason)
        {
            if (cabin != null) cabin.Destroy(reason);
            cabin = null;
            if (camera != null) UnityEngine.Object.Destroy(camera.gameObject);
            camera = null;
        }
    }
}
