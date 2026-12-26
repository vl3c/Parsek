using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// HullcamVDS Continued read by type name, so Parsek has no compile-time reference to it.
    /// Shapes read from its source, version 0.2.2.6 (docs/dev/mod-compatibility-notes.md,
    /// "HullcamVDS Continued"). Every camera is a <c>HullcamVDS.MuMechModuleHullCamera</c> part module or a
    /// subclass; its config fields are public, and the part prefab holds their config values. A
    /// field or method that is gone costs only what it served, with one log line.
    /// </summary>
    internal sealed class HullcamBridge
    {
        internal const string Tag = "Hullcam";
        internal const string AssemblyName = "HullcamVDSContinued";
        internal const string CameraTypeName = "HullcamVDS.MuMechModuleHullCamera";
        internal const string KerbalCameraTypeName = "HullcamVDS.EVACamera";
        internal const string FilterTypeName = "HullcamVDS.MovieTimeFilter";
        internal const string ScreenTypeName = "HullcamVDS.MovieTime";
        internal const int DockingFilter = 1;

        // The kerbal camera writes its place and near clip into itself on its first live frame
        // (EVACamera.OnUpdate: head (0, 0.35, 0) plus eyes (0, 0, 0.1)), so its prefab reads zero.
        internal static readonly Vector3 KerbalCameraPosition = new Vector3(0f, 0.35f, 0.1f);
        internal const float KerbalCameraNearClip = 0.08f;

        private const BindingFlags PublicField = BindingFlags.Public | BindingFlags.Instance;

        private bool resolved;
        private Type cameraType;
        private Type filterType;
        private MethodInfo setFilterMode;
        private FieldInfo currentCamera;
        private MethodInfo restoreMainCamera;
        private Type screenType;
        private FieldInfo screenHasTarget;
        private UnityEngine.Object screen;
        private readonly HashSet<string> warned = new HashSet<string>();

        internal bool IsLoaded
        {
            get
            {
                Resolve();
                return cameraType != null;
            }
        }

        private void Resolve()
        {
            if (resolved) return;
            resolved = true;
            cameraType = AccessTools.TypeByName(CameraTypeName);
            if (cameraType == null)
            {
                ParsekLog.Verbose(Tag, LoadedMods.DescribeMissingType("HullcamVDS", CameraTypeName, AssemblyName)
                    + ": V has no ship cameras to show");
                return;
            }
            currentCamera = AccessTools.DeclaredField(cameraType, "sCurrentCamera");
            restoreMainCamera = AccessTools.DeclaredMethod(cameraType, "RestoreMainCamera", Type.EmptyTypes);
            filterType = AccessTools.TypeByName(FilterTypeName);
            setFilterMode = FindSetMode(filterType);
            screenType = AccessTools.TypeByName(ScreenTypeName);
            screenHasTarget = screenType != null ? AccessTools.DeclaredField(screenType, "HasTargetData") : null;
            ParsekLog.Info(Tag, "HullcamVDS found: currentCamera=" + (currentCamera != null)
                + " restore=" + (restoreMainCamera != null) + " filter=" + (setFilterMode != null)
                + " dockingScreen=" + (screenHasTarget != null)
                + " version=" + cameraType.Assembly.GetName().Version);
        }

        /// <summary><c>void SetMode(eCameraMode)</c>, or null.</summary>
        internal static MethodInfo FindSetMode(Type filter)
        {
            MethodInfo m = filter != null ? AccessTools.DeclaredMethod(filter, "SetMode") : null;
            ParameterInfo[] p = m != null ? m.GetParameters() : null;
            return p != null && p.Length == 1 && p[0].ParameterType.IsEnum ? m : null;
        }

        /// <summary>The cameras of a part by its name, in module order; null when it has none.</summary>
        internal List<WatchMountedCamera> CamerasOfPart(string partName)
        {
            if (!IsLoaded) return null;
            AvailablePart info = PartLoader.getPartInfoByName(partName);
            Part prefab = info != null ? info.partPrefab : null;
            if (prefab == null || prefab.Modules == null) return null;
            List<WatchMountedCamera> found = null;
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule module = prefab.Modules[i];
                if (module == null || !cameraType.IsInstanceOfType(module)) continue;
                WatchMountedCamera camera = ReadCamera(module, i);
                camera.Name = Recording.ResolveLocalizedName(camera.Name);
                ReadPrefabTransform(prefab, camera);
                if (found == null) found = new List<WatchMountedCamera>();
                found.Add(camera);
            }
            return found;
        }

        /// <summary>One camera module's config fields, with the mod's own defaults for a field
        /// that is not there.</summary>
        internal static WatchMountedCamera ReadCamera(object module, int moduleIndex)
        {
            Type type = module.GetType();
            var camera = new WatchMountedCamera
            {
                ModuleIndex = moduleIndex,
                Name = Read(module, type, "cameraName", "Hull"),
                TransformName = Read(module, type, "cameraTransformName", "") ?? "",
                Position = Read(module, type, "cameraPosition", Vector3.zero),
                Forward = Read(module, type, "cameraForward", Vector3.forward),
                Up = Read(module, type, "cameraUp", Vector3.up),
                FovMin = Read(module, type, "cameraFoVMin", 60f),
                FovMax = Read(module, type, "cameraFoVMax", 60f),
                ZoomStep = Read(module, type, "cameraZoomMult", 1.25f),
                NearClip = Read(module, type, "cameraClip", 0.1f),
                Filter = (int)Read(module, type, "cameraMode", 0f)
            };
            if (IsOrDerivesFrom(type, KerbalCameraTypeName))
            {
                camera.Position = KerbalCameraPosition;
                camera.NearClip = KerbalCameraNearClip;
            }
            return camera;
        }

        private static T Read<T>(object module, Type type, string field, T fallback)
        {
            // A subclass that hides a field with `new` is read at its own declaration first.
            for (Type t = type; t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(field, PublicField | BindingFlags.DeclaredOnly);
                if (f == null) continue;
                object value = f.GetValue(module);
                return value is T ? (T)value : fallback;
            }
            return fallback;
        }

        internal static bool IsOrDerivesFrom(Type type, string fullName)
        {
            for (Type t = type; t != null; t = t.BaseType)
                if (t.FullName == fullName)
                    return true;
            return false;
        }

        private static void ReadPrefabTransform(Part prefab, WatchMountedCamera camera)
        {
            if (camera.TransformName.Length == 0) return;
            Transform t = prefab.FindModelTransform(camera.TransformName);
            if (t == null) return;
            camera.TransformPosition = prefab.transform.InverseTransformPoint(t.position);
            camera.TransformRotation = Quaternion.Inverse(prefab.transform.rotation) * t.rotation;
        }

        /// <summary>
        /// Gives the flight camera back from one of the mod's own cameras on a real ship. It
        /// parents stock's camera to that part, and a watch moves the camera's parent, which
        /// would move the part.
        /// </summary>
        internal void ReleaseLiveCamera(string context)
        {
            if (!IsLoaded || currentCamera == null || restoreMainCamera == null) return;
            var current = currentCamera.GetValue(null) as UnityEngine.Object;
            if (current == null) return;
            try
            {
                restoreMainCamera.Invoke(null, null);
                ParsekLog.Info(Tag, "HullcamVDS view on a real ship closed for the watch: context=" + context);
            }
            catch (Exception ex)
            {
                WarnOnce("restore", ex);
            }
        }

        /// <summary>The mod's own picture filter for its camera kinds; 0 takes it off.</summary>
        internal void SetFilter(int mode)
        {
            if (!IsLoaded || setFilterMode == null) return;
            FlightCamera flightCamera = FlightCamera.fetch;
            Camera main = flightCamera != null ? flightCamera.mainCamera : null;
            Component filter = main != null ? main.gameObject.GetComponent(filterType) : null;
            if (filter == null) return;
            try
            {
                setFilterMode.Invoke(filter, new[] { Enum.ToObject(setFilterMode.GetParameters()[0].ParameterType, mode) });
            }
            catch (Exception ex)
            {
                WarnOnce("filter", ex);
            }
        }

        /// <summary>
        /// The mod prints its docking camera's distance and speed numbers from the ACTIVE vessel
        /// and its target. In a watch those are the player's ship or the camera drone, not the
        /// ship in the picture, so they stay off.
        /// </summary>
        internal void HideDockingNumbers()
        {
            if (!IsLoaded || screenHasTarget == null) return;
            if (screen == null)
                screen = UnityEngine.Object.FindObjectOfType(screenType);
            if (screen != null)
                screenHasTarget.SetValue(screen, false);
        }

        private void WarnOnce(string what, Exception ex)
        {
            if (!warned.Add(what)) return;
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            ParsekLog.Warn(Tag, "HullcamVDS call failed: " + what + " " + inner.GetType().Name + ": " + inner.Message);
        }
    }
}
