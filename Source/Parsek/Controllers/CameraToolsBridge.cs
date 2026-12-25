using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>How Camera Tools places its camera, as far as a watch cares.</summary>
    internal enum CameraToolsMode
    {
        /// <summary>A camera standing still in the world while the ship flies by.</summary>
        Stationary = 0,
        /// <summary>A camera that keeps its place by the ship.</summary>
        Chase = 1,
        /// <summary>A saved path flown in the ship's own axes.</summary>
        Path = 2,
        /// <summary>A saved path over fixed points of the ground.</summary>
        GroundPath = 3,
    }

    /// <summary>
    /// Camera Tools Continued by type name, so Parsek has no compile-time reference to it. Shapes
    /// read from its source, version 1.37.1 (docs/dev/mod-compatibility-notes.md, "Camera Tools
    /// Continued"): one <c>CameraTools.CamTools</c> addon per flight scene, whose private fields
    /// hold the camera's place. If a member is gone the whole bridge is off, and Parsek keeps the
    /// mod's camera off during every watch.
    /// </summary>
    internal sealed class CameraToolsBridge
    {
        internal const string Tag = "CameraTools";
        internal const string TypeName = "CameraTools.CamTools";
        internal const string ActivateMethod = "CameraActivate";
        internal const string RevertMethod = "RevertCamera";
        internal const string ChaseStepMethod = "UpdateDogfightCamera";
        // The path window's "New Key" button and a click on a key start the camera by themselves.
        internal const string NewKeyMethod = "CreateNewKeyframe";
        internal const string ViewKeyMethod = "ViewKeyframe";

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static readonly CameraToolsBridge Shared = new CameraToolsBridge(AccessTools.TypeByName);

        private readonly Func<string, Type> findType;
        private bool resolved;
        private string missing = "";
        private FieldInfo fetch, active, mode, anchor, lastShipCentre, aimPart, shipRadius, presetPlace;
        private FieldInfo keepVelocity, orbitVelocity, startVelocity, startOrbit, randomMode, landingPlace;
        private FieldInfo activeBeforeMap, activateInFlight, revertInFlight, speedLimit, chaseAim;
        private PropertyInfo path;
        private FieldInfo pathOnGround;
        private MethodInfo activate, revert;

        internal CameraToolsBridge(Func<string, Type> findType)
        {
            this.findType = findType;
        }

        internal bool IsInstalled
        {
            get { Resolve(); return fetch != null; }
        }

        /// <summary>True when every member a watch needs is there.</summary>
        internal bool IsUsable => IsInstalled && missing.Length == 0;

        internal string Missing { get { Resolve(); return missing; } }

        private void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type type = findType(TypeName);
            if (type == null) return;
            fetch = Field(type, "fetch", type);
            active = Field(type, "cameraToolActive", typeof(bool));
            mode = Field(type, "toolMode", null);
            anchor = Field(type, "cameraParent", typeof(GameObject));
            lastShipCentre = Field(type, "lastVesselCoM", typeof(Vector3));
            aimPart = Field(type, "camTarget", typeof(Part));
            shipRadius = Field(type, "vesselRadius", typeof(float));
            presetPlace = Field(type, "presetOffset", typeof(Vector3));
            keepVelocity = Field(type, "maintainInitialVelocity", typeof(bool));
            orbitVelocity = Field(type, "useOrbital", typeof(bool));
            startVelocity = Field(type, "initialVelocity", typeof(Vector3d));
            startOrbit = Field(type, "initialOrbit", typeof(Orbit));
            randomMode = Field(type, "randomMode", typeof(bool));
            landingPlace = Field(type, "autoLandingCamEnabled", typeof(bool));
            speedLimit = Field(type, "maxRelV", typeof(float));
            activeBeforeMap = Field(type, "wasActiveBeforeModeChange", typeof(bool));
            activateInFlight = Field(type, "activateWhenInFlightMode", typeof(bool));
            revertInFlight = Field(type, "revertWhenInFlightMode", typeof(bool));
            chaseAim = Field(type, "dogfightRotationTarget", typeof(Vector3));
            path = type.GetProperty("currentPath", Any);
            pathOnGround = path != null ? path.PropertyType.GetField("isGeoSpatial", Any) : null;
            if (pathOnGround == null) missing += " currentPath.isGeoSpatial";
            activate = Method(type, ActivateMethod);
            revert = Method(type, RevertMethod);
            missing = missing.TrimStart();
            if (missing.Length == 0)
                ParsekLog.Info(Tag, "Camera Tools found: version=" + type.Assembly.GetName().Version);
            else
                ParsekLog.Warn(Tag, "Camera Tools has another shape than the version read, so it stays off in every watch, not found: " + missing);
        }

        private FieldInfo Field(Type type, string name, Type expected)
        {
            FieldInfo f = type.GetField(name, Any);
            if (f != null && (expected == null || f.FieldType == expected)) return f;
            missing += " " + name;
            return null;
        }

        private MethodInfo Method(Type type, string name)
        {
            MethodInfo m = FindMethod(type, name);
            if (m == null) missing += " " + name;
            return m;
        }

        internal static MethodInfo FindMethod(Type type, string name, params Type[] arguments)
        {
            return type != null ? type.GetMethod(name, Any, null, arguments, null) : null;
        }

        /// <summary>The mod's addon in this scene, or null.</summary>
        private object Instance
        {
            get
            {
                if (!IsInstalled) return null;
                object tool = fetch.GetValue(null);
                return tool is UnityEngine.Object && (UnityEngine.Object)tool == null ? null : tool;
            }
        }

        // The members come in by reference: Instance looks them up at the first use.
        private T Get<T>(ref FieldInfo field)
        {
            object tool = Instance;
            return tool != null && field != null ? (T)field.GetValue(tool) : default(T);
        }

        private void Set(ref FieldInfo field, object value)
        {
            object tool = Instance;
            if (tool != null && field != null) field.SetValue(tool, value);
        }

        /// <summary>The mod says its camera is on (it says no while the map or a cabin shows).</summary>
        internal bool IsActive => Get<bool>(ref active);

        internal CameraToolsMode Mode
        {
            get
            {
                object tool = IsUsable ? Instance : null;
                if (tool == null) return CameraToolsMode.Stationary;
                object current = path.GetValue(tool, null);
                bool onGround = current != null && (bool)pathOnGround.GetValue(current);
                return ReadMode(mode.GetValue(tool).ToString(), onGround);
            }
        }

        /// <summary>The mod's own mode names (<c>CamTools.ToolModes</c>).</summary>
        internal static CameraToolsMode ReadMode(string name, bool pathOnGround)
        {
            switch (name)
            {
                case "DogfightCamera": return CameraToolsMode.Chase;
                case "Pathing": return pathOnGround ? CameraToolsMode.GroundPath : CameraToolsMode.Path;
                default: return CameraToolsMode.Stationary;
            }
        }

        /// <summary>The object the mod hangs stock's camera under; null when it is gone.</summary>
        internal Transform Anchor
        {
            get
            {
                GameObject o = Get<GameObject>(ref anchor);
                return o != null ? o.transform : null;
            }
        }

        /// <summary>
        /// The ship's centre at the mod's last step. A stationary camera moves back by what the
        /// ship moved from it, which is the whole of its standing still.
        /// </summary>
        internal Vector3 LastShipCentre
        {
            get { return Get<Vector3>(ref lastShipCentre); }
            set { Set(ref lastShipCentre, value); }
        }

        internal Part AimPart
        {
            get { return Get<Part>(ref aimPart); }
            set { Set(ref aimPart, value); }
        }

        /// <summary>The scene point the "inertial chase" camera looks at; it trails the ship's heading.</summary>
        internal Vector3 ChaseAim
        {
            get { return Get<Vector3>(ref chaseAim); }
            set { Set(ref chaseAim, value); }
        }

        internal float ShipRadius { set { Set(ref shipRadius, value); } }

        /// <summary>A place clicked in the world, which the mod keeps as a scene position.</summary>
        internal Vector3 PresetPlace { set { Set(ref presetPlace, value); } }

        /// <summary>The mod's "maintain velocity" as it takes effect: its random mode and its
        /// landing camera ignore the option.</summary>
        internal bool KeepsVelocity => Get<bool>(ref keepVelocity) && !Get<bool>(ref randomMode) && !Get<bool>(ref landingPlace);

        /// <summary>The mod's "Max Relative Vel." of a stationary camera, m/s.</summary>
        internal float SpeedLimit => Get<float>(ref speedLimit);

        internal bool UsesOrbit => Get<bool>(ref orbitVelocity) && Get<Orbit>(ref startOrbit) != null;

        internal Vector3d StartVelocity => Get<Vector3d>(ref startVelocity);

        internal Orbit StartOrbit => Get<Orbit>(ref startOrbit);

        /// <summary>Starts the mod's camera, as its own key does.</summary>
        internal void Activate(string context) { Call(ref activate, context); }

        /// <summary>
        /// Gives stock's camera back through the mod's own revert. While the map or a cabin shows,
        /// the mod keeps the camera under its anchor and only remembers that it was on; it is made to
        /// give the camera back, not start again, on the return to the flight view.
        /// </summary>
        internal void Release(string context)
        {
            object tool = Instance;
            if (tool == null) return;
            if (!IsActive)
            {
                bool holdsCamera = Get<bool>(ref activeBeforeMap);
                bool waiting = holdsCamera || Get<bool>(ref activateInFlight);
                if (holdsCamera) Set(ref revertInFlight, true);
                Set(ref activeBeforeMap, false);
                Set(ref activateInFlight, false);
                if (waiting)
                    ParsekLog.Info(Tag, "Camera Tools will not come back on: context=" + context);
                return;
            }
            if (Call(ref revert, context))
                ParsekLog.Info(Tag, "Camera Tools switched off: context=" + context);
        }

        /// <summary>
        /// For the seam: "flyby" and "chase" are the mod's activate key with that mode chosen in
        /// its window (the fly-by placed by itself and aimed with Target Self), "end" its revert
        /// key. "newkey" is its path window's New Path (when its camera is off) and New Key, the
        /// next key 40 m to the side; "path" flies the path from its first key. False for another
        /// word or with no usable mod.
        /// </summary>
        internal bool PressForSeam(string what, Vessel ship)
        {
            object tool = IsUsable ? Instance : null;
            if (tool == null) return false;
            switch (what)
            {
                case "flyby":
                    FieldInfo placedByItself = tool.GetType().GetField("autoFlybyPosition", Any);
                    if (placedByItself != null) placedByItself.SetValue(tool, true);
                    Set(ref randomMode, false);
                    AimPart = ship != null ? ship.rootPart : null;
                    Set(ref mode, Enum.Parse(mode.FieldType, "StationaryCamera"));
                    return Call(ref activate, "seam");
                case "chase":
                    Set(ref randomMode, false);
                    AimPart = null;
                    Set(ref mode, Enum.Parse(mode.FieldType, "DogfightCamera"));
                    return Call(ref activate, "seam");
                case "newkey":
                    Set(ref mode, Enum.Parse(mode.FieldType, "Pathing"));
                    if (!IsActive) Button(tool, "CreateNewPath");
                    else MoveCameraAside(40f);
                    return Button(tool, NewKeyMethod);
                case "path":
                    Set(ref randomMode, false);
                    Set(ref mode, Enum.Parse(mode.FieldType, "Pathing"));
                    return Button(tool, "DeselectKeyframe") && Call(ref activate, "seam");
                case "end":
                    return Call(ref revert, "seam");
                default:
                    return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MoveCameraAside(float metres)
        {
            Transform camera = FlightCamera.fetch.transform;
            camera.position += camera.right * metres;
        }

        private bool Button(object tool, string name)
        {
            MethodInfo button = FindMethod(tool.GetType(), name);
            return button != null && Call(ref button, "seam");
        }

        private bool Call(ref MethodInfo method, string context)
        {
            object tool = Instance;
            if (tool == null || method == null) return false;
            try
            {
                method.Invoke(tool, null);
                return true;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                ParsekLog.WarnRateLimited(Tag, "call-" + method.Name, "Camera Tools call failed: " + method.Name
                    + " context=" + context + " " + inner.GetType().Name + ": " + inner.Message, 10.0);
                return false;
            }
        }
    }
}
