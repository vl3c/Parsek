using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens.Flight.Dialogs;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Parsek
{
    /// <summary>
    /// The rivals' flags near the player (design 7.7): copies of the stock flag's model that are no
    /// vessels, touch nothing and are in no save, and stock's own plaque dialog for the one clicked.
    /// </summary>
    internal sealed class RivalFlags
    {
        /// <summary>A flag is a pixel high at this distance.</summary>
        internal const double DrawMeters = 2500.0;
        /// <summary>One that stands goes a little farther away than it came.</summary>
        internal const double DropMeters = 2700.0;
        internal const float TickSeconds = 0.25f;
        internal const int MaxStanding = 40;

        /// <summary>From the camera (spike S7).</summary>
        internal const float ClickMeters = 50f;
        internal const float ClickPixels = 24f;
        // A press that moves farther turns the camera.
        private const float ClickMovePixels = 5f;

        /// <summary>Stock's own id: its flag gives the controls back under it as a scene ends.</summary>
        internal const string LockId = "FlagPlaqueDialog";
        internal const string DefaultFlagUrl = "Squad/Flags/default";

        private sealed class Drawn
        {
            internal GameObject Object;
            internal readonly List<Renderer> Renderers = new List<Renderer>();
            internal readonly List<Material> Materials = new List<Material>();
        }

        private readonly IReadOnlyList<RivalFlag> flags;
        private readonly Func<string, bool> isShown;
        private readonly Dictionary<RivalFlag, Drawn> standing = new Dictionary<RivalFlag, Drawn>();
        private float nextTick = float.NegativeInfinity;
        private GameObject model;
        private bool noModel;
        private Vector3 pressedAt;
        private FlagPlaqueDialog dialog;

        /// <param name="isShown">False for a rival the player hides, by player id.</param>
        internal RivalFlags(IReadOnlyList<RivalFlag> flags, Func<string, bool> isShown)
        {
            this.flags = flags;
            this.isShown = isShown;
        }

        /// <summary>How many are drawn now.</summary>
        internal int Count => standing.Count;

        /// <summary>Null when it is not drawn.</summary>
        internal GameObject ObjectOf(RivalFlag flag) => standing.TryGetValue(flag, out Drawn one) ? one.Object : null;

        internal FlagPlaqueDialog Dialog => dialog;

        /// <summary>Whether a flag is to be drawn, from how far it is and whether it is drawn already.</summary>
        internal static bool IsNear(double meters, bool drawn)
        {
            return meters <= (drawn ? DropMeters : DrawMeters);
        }

        /// <summary>Once a frame; what stands is worked out every <see cref="TickSeconds"/>.</summary>
        /// <param name="realSeconds">The clock that no time warp moves.</param>
        /// <param name="player">Where the active vessel is; null for none.</param>
        internal void Tick(double ut, float realSeconds, Vector3d? player)
        {
            if (flags.Count == 0)
                return;
            if (realSeconds >= nextTick)
            {
                nextTick = realSeconds + TickSeconds;
                Place(ut, player);
            }
            if (standing.Count > 0)
                ReadPointer();
        }

        private void Place(double ut, Vector3d? player)
        {
            int before = standing.Count;
            bool built = false;
            foreach (RivalFlag flag in flags)
            {
                bool drawn = standing.TryGetValue(flag, out Drawn one);
                CelestialBody body = flag.StandsAt(ut) && player.HasValue && isShown(flag.PlayerId)
                    ? FlightGlobals.GetBodyByName(flag.BodyName) : null;
                Vector3d place = body != null ? body.GetWorldSurfacePosition(flag.Latitude, flag.Longitude, flag.Altitude) : Vector3d.zero;
                bool near = body != null && IsNear((place - player.Value).magnitude, drawn);
                if (drawn && !near)
                    Remove(flag, one);
                else if (!drawn && near && !built && standing.Count < MaxStanding)
                    // One at a time, so that a field of flags costs no frame much.
                    built = Add(flag, body, place);
            }
            if (standing.Count != before)
                ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "flags", string.Format(CultureInfo.InvariantCulture,
                    "flags drawn={0} of={1}", standing.Count, flags.Count));
        }

        private bool Add(RivalFlag flag, CelestialBody body, Vector3d place)
        {
            if (model == null && !noModel)
            {
                model = BuildModel();
                noModel = model == null;
                if (noModel)
                    ParsekLog.Warn(RivalFlight.LogTag, "no rival flag is drawn: the stock flag part has no model here");
            }
            if (noModel)
                return false;
            var one = new Drawn { Object = UnityEngine.Object.Instantiate(model) };
            one.Object.name = "ParsekRivalFlag";
            Texture2D picture = string.IsNullOrEmpty(flag.FlagUrl) ? null : GameDatabase.Instance.GetTexture(flag.FlagUrl, false);
            bool own = picture != null;
            if (!own)
                picture = GameDatabase.Instance.GetTexture(DefaultFlagUrl, false);
            string quad = PartLoader.getPartInfoByName(PartName).partPrefab.FindModuleImplementing<FlagDecal>()?.textureQuadName;
            foreach (Renderer renderer in one.Object.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.name == quad && picture != null)
                {
                    renderer.material.mainTexture = picture;
                    one.Materials.Add(renderer.material);
                }
                if (renderer.enabled && renderer.gameObject.activeSelf)
                    one.Renderers.Add(renderer);
            }
            // As a child of the planet it stays in place while the game moves its origin.
            one.Object.transform.SetPositionAndRotation(place, body.bodyTransform.rotation
                * new Quaternion((float)flag.Rotation[0], (float)flag.Rotation[1], (float)flag.Rotation[2], (float)flag.Rotation[3]));
            one.Object.transform.SetParent(body.bodyTransform, true);
            one.Object.SetActive(true);
            standing[flag] = one;
            ParsekLog.Verbose(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                "flag up player={0} rec={1} body={2} lat={3:F4} lon={4:F4} alt={5:F1} ownPicture={6}", flag.PlayerId, flag.RecordingId,
                flag.BodyName, flag.Latitude, flag.Longitude, flag.Altitude, own));
            return true;
        }

        private void Remove(RivalFlag flag, Drawn one)
        {
            standing.Remove(flag);
            foreach (Material material in one.Materials)
                UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(one.Object);
        }

        private const string PartName = "flag";

        /// <summary>
        /// The stock flag as it stands planted, without anything that runs or collides; inactive. Null when the
        /// part is not as stock makes it. Its prefab lies folded up: stock opens it with the planting animation.
        /// </summary>
        internal static GameObject BuildModel()
        {
            Part prefab = PartLoader.getPartInfoByName(PartName)?.partPrefab;
            FlagSite site = prefab != null ? prefab.FindModuleImplementing<FlagSite>() : null;
            if (site == null || site.animationRoot == null || site.flagDeployAnimation == null)
                return null;
            // Under an inactive object no Awake runs, so no part or module of the copy ever starts.
            var root = new GameObject("ParsekRivalFlagModel");
            root.SetActive(false);
            foreach (Transform child in prefab.transform)
            {
                GameObject copy = UnityEngine.Object.Instantiate(child.gameObject, root.transform, false);
                copy.name = child.name;
                copy.SetActive(child.gameObject.activeSelf);
            }
            foreach (GameObject hidden in site.visibilityNodes)
            {
                Transform shown = hidden != null ? CopyOf(prefab.transform, hidden.transform, root.transform) : null;
                if (shown != null)
                    shown.gameObject.SetActive(true);
            }
            Transform animated = CopyOf(prefab.transform, site.animationRoot.transform, root.transform);
            if (animated != null)
                site.flagDeployAnimation.SampleAnimation(animated.gameObject, site.flagDeployAnimation.length);
            foreach (Component component in root.GetComponentsInChildren<Component>(true))
                if (!(component is Transform) && !(component is Renderer) && !(component is MeshFilter))
                    UnityEngine.Object.DestroyImmediate(component);
            return root;
        }

        private static Transform CopyOf(Transform prefab, Transform part, Transform copy)
        {
            string path = "";
            for (; part != null && part != prefab; part = part.parent)
                path = path.Length == 0 ? part.name : part.name + "/" + path;
            return part == null ? null : path.Length == 0 ? copy : copy.Find(path);
        }

        private void ReadPointer()
        {
            if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
                pressedAt = Input.mousePosition;
            // Stock's plaque is behind a right click on the flag; a left click does as well.
            if (!Input.GetMouseButtonUp(0) && !Input.GetMouseButtonUp(1))
                return;
            Camera camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            // A Parsek window under the pointer holds the camera's controls.
            if (camera == null || dialog != null || MapView.MapIsEnabled || FlightDriver.Pause
                || (Input.mousePosition - pressedAt).magnitude > ClickMovePixels
                || InputLockManager.IsLocked(ControlTypes.CAMERACONTROLS)
                || EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return;
            RivalFlag clicked = FindUnder(camera, Input.mousePosition);
            if (clicked != null)
                OpenPlaque(clicked);
        }

        /// <summary>The nearest flag at a point of the screen, with nothing solid before it; null for none.</summary>
        internal RivalFlag FindUnder(Camera camera, Vector3 screen)
        {
            Ray ray = camera.ScreenPointToRay(screen);
            float metersPerPixel = 2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / camera.pixelHeight;
            RivalFlag found = null;
            float nearest = ClickMeters;
            foreach (KeyValuePair<RivalFlag, Drawn> pair in standing)
            {
                List<Renderer> shown = pair.Value.Renderers;
                if (shown.Count == 0)
                    continue;
                Bounds box = shown[0].bounds;
                for (int i = 1; i < shown.Count; i++)
                    box.Encapsulate(shown[i].bounds);
                float half = 0.5f * ClickPixels * metersPerPixel * (box.center - ray.origin).magnitude;
                box.extents = Vector3.Max(box.extents, new Vector3(half, half, half));
                if (box.IntersectRay(ray, out float meters) && meters <= nearest)
                {
                    nearest = meters;
                    found = pair.Key;
                }
            }
            return found != null && Physics.Raycast(ray, nearest, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? null : found;
        }

        /// <summary>As stock's own flag does (<c>FlagSite.ReadPlaque</c>).</summary>
        internal void OpenPlaque(RivalFlag flag)
        {
            InputLockManager.SetControlLock(~(ControlTypes.UI | ControlTypes.CAMERACONTROLS), LockId);
            dialog = FlagPlaqueDialog.Spawn(flag.SiteName, flag.PlaqueText, () =>
            {
                dialog = null;
                InputLockManager.RemoveControlLock(LockId);
            });
            ParsekLog.Info(RivalFlight.LogTag, "plaque opened player=" + flag.PlayerId + " rec=" + flag.RecordingId + " site='" + flag.SiteName + "'");
        }

        internal void Dispose()
        {
            if (dialog != null)
            {
                dialog.Terminate();
                dialog = null;
                InputLockManager.RemoveControlLock(LockId);
            }
            // The planets outlive the scene, and so would their children.
            foreach (KeyValuePair<RivalFlag, Drawn> pair in new List<KeyValuePair<RivalFlag, Drawn>>(standing))
                Remove(pair.Key, pair.Value);
            if (model != null)
                UnityEngine.Object.Destroy(model);
            model = null;
        }
    }
}
