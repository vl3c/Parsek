using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;

namespace Parsek
{
    /// <summary>What the cabin's instruments show this frame, all in world axes.</summary>
    internal struct GhostCabinReadings
    {
        internal Quaternion PartRotation;
        internal Vector3 Up;
        internal Vector3 North;
        /// <summary>False while the replay has no velocity to show; the speed instruments read zero.</summary>
        internal bool HasVelocity;
        internal Vector3 SurfaceVelocity;
        internal Vector3 OrbitVelocity;
        internal double Altitude;
        internal double RadarAltitude;
        /// <summary>0 without air, 1 at sea level (<see cref="GhostCabinRules.AirGauge"/>).</summary>
        internal float AirGauge;
        /// <summary>0 to 1.</summary>
        internal float Throttle;
        internal bool OrbitSpeed;
    }

    /// <summary>
    /// A stock cabin interior built for a replayed ship: a copy of the interior prefab with its
    /// crew in the seats and its flight instruments driven from the recording (docs/dev/
    /// design-far-watch.md 7.9). Every script of the copy is removed: stock's and the mods' read
    /// the active vessel, which here is the player's own ship or the camera drone. It stands in
    /// stock's internal space, where the interior camera and the interior sun see it, far from the
    /// player's own cabins.
    /// </summary>
    internal sealed class GhostCabin
    {
        private const string Tag = "GhostCabin";
        // Clear of the interiors of the player's own ship, which stand at the ship's own size
        // around the origin of the internal space.
        private static readonly Vector3 PlaceInInternalSpace = new Vector3(0f, 1000f, 0f);
        // InternalModel.Initialize: the turn from a part to its interior.
        private static readonly Vector3 PartToInteriorDegrees = new Vector3(90f, 180f, 0f);

        private readonly List<GhostCabinInstrument> instruments = new List<GhostCabinInstrument>();
        private readonly List<Figure> figures = new List<Figure>();
        private GameObject root;
        private GameObject interior;
        private Transform viewerEye;
        private bool readingsSeen;
        private int seatCount;

        internal GhostCabinSpec Spec { get; private set; }
        internal string InteriorName { get; private set; }
        internal bool Alive => root != null && interior != null && viewerEye != null;

        /// <summary>The interior a part shows, or null: a stock name whose prefab is loaded and has a seat.</summary>
        internal static string InteriorOfPart(string partName)
        {
            AvailablePart info = PartLoader.getPartInfoByName(partName);
            ConfigNode config = info != null ? info.internalConfig : null;
            string name = config != null ? config.GetValue("name") : null;
            if (string.IsNullOrEmpty(name)) return null;
            InternalModel prefab = PartLoader.GetInternalPart(name);
            return prefab != null && prefab.seats != null && prefab.seats.Count > 0 ? name : null;
        }

        /// <summary>Builds the cabin with its crew seated; null with a reason.</summary>
        internal static GhostCabin Build(GhostCabinSpec spec, out string reason)
        {
            reason = null;
            if (InternalSpace.Instance == null) { reason = "no-internal-space"; return null; }
            InternalModel prefab = PartLoader.GetInternalPart(spec.InteriorName);
            if (prefab == null) { reason = "no-interior"; return null; }
            var cabin = new GhostCabin { Spec = spec, InteriorName = spec.InteriorName };
            try
            {
                reason = cabin.BuildCore(spec, prefab);
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name + ": " + ex.Message;
            }
            if (reason == null) return cabin;
            cabin.Destroy("build-failed");
            return null;
        }

        private string BuildCore(GhostCabinSpec spec, InternalModel prefab)
        {
            float started = Time.realtimeSinceStartup;
            // The copy is made under a switched-off parent, so none of its scripts ever wakes.
            root = new GameObject("ParsekCabin");
            GhostAssetOwner.Attach(root); // while active, so that it frees the crew's skins with the cabin
            root.SetActive(false);
            root.transform.SetParent(InternalSpace.Instance.transform, false);
            root.transform.localPosition = PlaceInInternalSpace;
            InternalModel model = UnityEngine.Object.Instantiate(prefab, root.transform, false);
            interior = model.gameObject;
            interior.name = spec.InteriorName + " (Parsek)";
            interior.transform.localPosition = Vector3.zero;
            interior.SetActive(true);

            var seats = new List<Seat>();
            for (int i = 0; i < model.seats.Count; i++)
                if (model.seats[i] != null && model.seats[i].seatTransform != null)
                    seats.Add(new Seat(model.seats[i]));
            ReadInstruments(model);
            int scripts = StripScripts(interior);
            int colliders = DestroyAll(interior.GetComponentsInChildren<Collider>(true));
            SwitchOffCameras(interior);
            foreach (MeshRenderer renderer in interior.GetComponentsInChildren<MeshRenderer>(true))
                renderer.enabled = true;
            foreach (SkinnedMeshRenderer renderer in interior.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                renderer.enabled = true;

            seatCount = seats.Count;
            List<string> crew = GhostCabinRules.FitToInterior(spec, seatCount, out int viewer);
            for (int i = 0; i < crew.Count; i++)
            {
                if (string.IsNullOrEmpty(crew[i])) continue; // an empty seat
                Figure figure = SeatKerbal(crew[i], seats[i]);
                if (figure == null) continue;
                figure.Seat = i;
                figures.Add(figure);
            }
            if (!UseEyesOfSeat(viewer)) return "nobody-in-the-viewer-seat";

            root.SetActive(true);
            PoseFigures();
            for (int i = 0; i < instruments.Count; i++) instruments[i].Start();
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Cabin built: interior={0} part={1} pid={2} seats={3} crew={4} seated={5} viewer='{6}' instruments={7} [{8}] scriptsRemoved={9} collidersRemoved={10} ms={11:F0} crewSeats=[{12}]",
                spec.InteriorName, spec.PartName, spec.PartPid, seats.Count, spec.Crew.FindAll(kerbal => kerbal != null).Count, figures.Count, crew[viewer],
                instruments.Count, InstrumentNames(), scripts, colliders, (Time.realtimeSinceStartup - started) * 1000f, GhostCabinRules.DescribeSeats(crew)));
            return null;
        }

        /// <summary>Looks from the eyes of another kerbal of the same crew; false, with nothing changed, when
        /// that kerbal has no figure.</summary>
        internal bool TryUseEyesOf(GhostCabinSpec spec)
        {
            List<string> crew = GhostCabinRules.FitToInterior(spec, seatCount, out int viewer);
            if (!UseEyesOfSeat(viewer)) return false;
            Spec = spec;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Cabin seen by another kerbal: interior={0} pid={1} seat={2} viewer='{3}'",
                InteriorName, spec.PartPid, viewer, crew[viewer]));
            return true;
        }

        private bool UseEyesOfSeat(int seat)
        {
            Figure viewer = figures.Find(figure => figure.Seat == seat);
            if (viewer == null || viewer.Eye == null) return false;
            for (int i = 0; i < figures.Count; i++)
                if (figures[i] != viewer) figures[i].ShowHead();
            viewer.HideHead();
            viewerEye = viewer.Eye;
            return true;
        }

        private string InstrumentNames()
        {
            var names = new List<string>();
            for (int i = 0; i < instruments.Count; i++) names.Add(instruments[i].Name);
            return string.Join(",", names.ToArray());
        }

        /// <summary>Shows or hides the cabin without taking it down.</summary>
        internal void SetShown(bool shown)
        {
            if (root == null || root.activeSelf == shown) return;
            root.SetActive(shown);
            if (shown) PoseFigures();
        }

        // An animator forgets its settings whenever its object is switched off.
        private void PoseFigures()
        {
            for (int i = 0; i < figures.Count; i++) figures[i].Pose();
        }

        /// <summary>For the in-game tests: whether a kerbal with eyes sits in the seat.</summary>
        internal bool HasFigureIn(int seat) => figures.Exists(figure => figure.Seat == seat && figure.Eye != null);

        /// <summary>For the in-game tests: whether the head of the kerbal in the seat is left out of the picture.</summary>
        internal bool HeadHidden(int seat) => figures.Exists(figure => figure.Seat == seat && figure.HeadIsHidden);

        /// <summary>The interior's own object, for the in-game tests.</summary>
        internal Transform InteriorRoot => interior != null ? interior.transform : null;

        /// <summary>
        /// Turns the cabin with its part and gives the eye's place in the internal space and in the
        /// world. The internal space turns with the active vessel (<c>InternalSpace</c>), so stock's
        /// interior sun lights the cabin from the right side.
        /// </summary>
        internal void Place(Transform part, Quaternion look, out Vector3 eye, out Quaternion eyeTurn,
            out Vector3 worldPosition, out Quaternion worldTurn)
        {
            interior.transform.rotation = InternalSpace.WorldToInternal(part.rotation) * Quaternion.Euler(PartToInteriorDegrees);
            eye = viewerEye.position;
            eyeTurn = viewerEye.rotation * look;
            Quaternion toWorld = InternalSpace.InternalToWorld(Quaternion.identity);
            worldPosition = part.position + toWorld * (eye - interior.transform.position);
            worldTurn = toWorld * eyeTurn;
        }

        internal void ShowReadings(ref GhostCabinReadings readings)
        {
            for (int i = 0; i < instruments.Count; i++)
                instruments[i].Show(ref readings, !readingsSeen);
            readingsSeen = true;
        }

        /// <summary>For the log and the in-game tests: what the instruments stand at now.</summary>
        internal string DescribeInstruments()
        {
            var parts = new List<string>();
            for (int i = 0; i < instruments.Count; i++)
            {
                string value = instruments[i].Describe();
                if (value != null) parts.Add(instruments[i].Name + "=" + value);
            }
            return string.Join(" ", parts.ToArray());
        }

        internal void Destroy(string reason)
        {
            if (root == null) return;
            UnityEngine.Object.Destroy(root);
            root = null;
            interior = null;
            viewerEye = null;
            instruments.Clear();
            figures.Clear();
            ParsekLog.Verbose(Tag, "Cabin taken down: interior=" + InteriorName + " reason=" + reason);
        }

        // ---- crew ----

        // A seat's own config, read before its script goes.
        private struct Seat
        {
            internal readonly Transform Place;
            internal readonly Vector3 KerbalOffset, KerbalScale, EyeOffset;
            internal readonly bool HelmetAllowed;

            internal Seat(InternalSeat seat)
            {
                Place = seat.seatTransform;
                KerbalOffset = seat.kerbalOffset;
                KerbalScale = seat.kerbalScale;
                EyeOffset = seat.kerbalEyeOffset;
                HelmetAllowed = seat.allowCrewHelmet;
            }
        }

        private sealed class Figure
        {
            internal Animator Animator;
            internal string HelmetParameter;
            internal bool Helmet;
            internal int Seat;
            /// <summary>The kerbal's eyes, or null for a figure without them.</summary>
            internal Transform Eye;
            internal Transform Head;
            private readonly List<Renderer> hidden = new List<Renderer>();

            internal bool HeadIsHidden => hidden.Count > 0;

            // Kerbal.IVAEnable: nobody sees the inside of their own head.
            internal void HideHead()
            {
                if (Head == null || hidden.Count > 0) return;
                foreach (Renderer renderer in Head.GetComponentsInChildren<Renderer>(true))
                {
                    if (!renderer.enabled) continue;
                    renderer.enabled = false;
                    hidden.Add(renderer);
                }
            }

            internal void ShowHead()
            {
                for (int i = 0; i < hidden.Count; i++)
                    if (hidden[i] != null) hidden[i].enabled = true;
                hidden.Clear();
            }

            // kerbalExpressionSystem.Start, with nobody to drive the face afterwards: they sit still.
            internal void Pose()
            {
                if (Animator == null) return;
                if (Animator.layerCount > 1) Animator.SetLayerWeight(1, 1f);
                if (!string.IsNullOrEmpty(HelmetParameter)) Animator.SetBool(HelmetParameter, Helmet);
            }
        }

        // InternalSeat.SpawnCrew and Kerbal.SetupKerbalModel, on a copy without the Kerbal script:
        // the real spawn (ProtoCrewMember.Spawn) would put the figure in the portrait gallery and
        // take the crew member's own figure away from the player's ship.
        private Figure SeatKerbal(string name, Seat seat)
        {
            ProtoCrewMember crew = FindCrew(name);
            GameObject prefab = FigurePrefab(crew);
            if (prefab == null)
            {
                ParsekLog.Warn(Tag, "No figure prefab for '" + name + "'; the seat stays empty");
                return null;
            }
            GameObject copy = UnityEngine.Object.Instantiate(prefab, seat.Place, false);
            copy.name = name;
            copy.SetActive(true);
            copy.transform.localPosition = seat.KerbalOffset;
            copy.transform.localScale = Vector3.Scale(copy.transform.localScale, seat.KerbalScale);
            copy.transform.localRotation = Quaternion.identity;

            Kerbal kerbal = copy.GetComponent<Kerbal>();
            kerbalExpressionSystem face = copy.GetComponentInChildren<kerbalExpressionSystem>(true);
            var figure = new Figure
            {
                Animator = copy.GetComponentInChildren<Animator>(true),
                HelmetParameter = face != null ? face.hasHelmetName : null,
                Helmet = seat.HelmetAllowed
            };
            if (kerbal != null)
            {
                Texture2D skin = crew != null && crew.veteran ? kerbal.textureVeteran : kerbal.textureStandard;
                for (int i = 0; skin != null && kerbal.textureTargets != null && i < kerbal.textureTargets.Length; i++)
                {
                    if (kerbal.textureTargets[i] == null) continue;
                    GhostAssetOwner.InstanceMaterial(kerbal.textureTargets[i]).mainTexture = skin;
                }
                if (!seat.HelmetAllowed && kerbal.helmetTransform != null)
                    kerbal.helmetTransform.gameObject.SetActive(false);
                if (kerbal.eyeTransform != null)
                {
                    // CameraManager.SetCameraIVA: the camera sits on the eyes, moved by the seat's offset.
                    Vector3 eyeOffset = seat.EyeOffset;
                    if (crew != null && crew.gender == ProtoCrewMember.Gender.Female)
                        eyeOffset = eyeOffset * GameSettings.FEMALE_EYE_OFFSET_SCALE + new Vector3(
                            GameSettings.FEMALE_EYE_OFFSET_X, GameSettings.FEMALE_EYE_OFFSET_Y, GameSettings.FEMALE_EYE_OFFSET_Z);
                    kerbal.eyeTransform.localPosition += eyeOffset;
                    figure.Eye = kerbal.eyeTransform;
                }
                figure.Head = kerbal.headTransform;
            }
            StripScripts(copy);
            SwitchOffCameras(copy);
            return figure;
        }

        private static ProtoCrewMember FindCrew(string name)
        {
            Game game = HighLogic.CurrentGame;
            return game != null && game.CrewRoster != null ? game.CrewRoster[name] : null;
        }

        // ProtoCrewMember._Spawn's choice of figure; a kerbal no longer in the roster gets the standard one.
        private static GameObject FigurePrefab(ProtoCrewMember crew)
        {
            string name = crew != null ? crew.GetKerbalIVAName() : null;
            GameObject prefab = null;
            if (!string.IsNullOrEmpty(name))
                prefab = name.Contains("Vintage") ? Expansions.Missions.MissionsUtils.MEPrefab("Kerbals/IVA/" + name + ".prefab")
                    : name.Contains("Future") ? Expansions.Serenity.SerenityUtils.SerenityPrefab("Kerbals/IVA/" + name + ".prefab")
                    : AssetBase.GetPrefab(name);
            if (prefab != null) return prefab;
            return AssetBase.GetPrefab(crew != null && crew.gender == ProtoCrewMember.Gender.Female ? "kerbalFemale" : "kerbalMale");
        }

        // ---- the copy ----

        // Later scripts first, twice: a script another one requires can only go after it.
        private static int StripScripts(GameObject copy)
        {
            int removed = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                MonoBehaviour[] scripts = copy.GetComponentsInChildren<MonoBehaviour>(true);
                for (int i = scripts.Length - 1; i >= 0; i--)
                {
                    if (scripts[i] == null || scripts[i] is TMP_Text) continue;
                    UnityEngine.Object.DestroyImmediate(scripts[i]);
                    removed++;
                }
            }
            return removed;
        }

        private static int DestroyAll<T>(T[] components) where T : Component
        {
            for (int i = 0; i < components.Length; i++)
                UnityEngine.Object.DestroyImmediate(components[i]);
            return components.Length;
        }

        private static void SwitchOffCameras(GameObject copy)
        {
            foreach (Camera camera in copy.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
            foreach (AudioListener ear in copy.GetComponentsInChildren<AudioListener>(true)) ear.enabled = false;
        }

        // ---- instruments ----

        private void ReadInstruments(InternalModel model)
        {
            foreach (InternalModule module in model.GetComponentsInChildren<InternalModule>(true))
            {
                GhostCabinInstrument instrument = GhostCabinInstrument.Read(module);
                if (instrument != null) instruments.Add(instrument);
            }
        }
    }
}
