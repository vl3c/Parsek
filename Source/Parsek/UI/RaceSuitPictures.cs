using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The pictures a player picks a look by: photographs of a kerbal in the suit the race puts on him,
    /// the look's own or, without its expansion, its replacement, dyed where the look asks for it.
    ///
    /// <para>Taken the way stock's suit window takes its own (decompiled KSP 1.12.5,
    /// <c>HelmetSuitPickerWindow.SetupPreview</c>): that window's preview models on the UI layer, far from
    /// everything, with a light and a camera each. Stock films them for as long as its window is open;
    /// here the models leave after <see cref="FramesFilmed"/> frames and the last frame stays, until the
    /// game leaves the scene.</para>
    /// </summary>
    internal sealed class RaceSuitPictures : MonoBehaviour
    {
        /// <summary>The size a picture is shown in. The photograph has the same proportions.</summary>
        internal const float ShownWidth = 92f, ShownHeight = 116f;

        private const string Tag = "StartNew";
        // For a sharp picture at stock's largest interface scale.
        private const int PixelsPerUnit = 3;
        // The models stand in the pose of their prefab until their animation has run.
        private const int FramesFilmed = 10;
        // Stock's framing: half of the height the camera sees, and its place before the model.
        private const float HalfHeightSeen = 0.5f;
        private static readonly Vector3 CameraPlace = new Vector3(0f, 0.22f, 3f), LightPlace = new Vector3(0f, 0.5f, 1f);
        // Above every screen's interface, and too far apart for one model's light to reach the next.
        private static readonly Vector3 Stage = new Vector3(0f, 5000f, 999f), NextPlace = new Vector3(40f, 0f, 0f);

        // The models with their lights and cameras, and the materials made for them.
        private readonly List<UnityEngine.Object> props = new List<UnityEngine.Object>();
        private readonly RenderTexture[] photos = new RenderTexture[RaceLookTable.LookCount];
        private readonly Camera[] cameras = new Camera[RaceLookTable.LookCount];

        /// <summary>
        /// One for each look of <see cref="RaceLookTable"/>; null where no photograph could be taken. Taken
        /// once a scene; they fill within the next frames.
        /// </summary>
        internal static Texture[] OfThisScene()
        {
            RaceSuitPictures pictures = FindObjectOfType<RaceSuitPictures>();
            if (pictures == null)
            {
                pictures = new GameObject("Parsek suit pictures").AddComponent<RaceSuitPictures>();
                pictures.SetUpAll();
                pictures.StartCoroutine(pictures.Film());
            }
            return pictures.photos;
        }

        private void SetUpAll()
        {
            string found = "";
            for (int look = 0; look < RaceLookTable.LookCount; look++)
            {
                string suit = null;
                try
                {
                    suit = SetUp(look);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Suit picture " + RaceLookTable.LookAt(look).Suit + ": " + ex.GetType().Name + " " + ex.Message);
                }
                found += " " + RaceLookTable.LookAt(look).Suit + "=" + (suit ?? "none");
            }
            ParsekLog.Info(Tag, "Suit pictures:" + found);
        }

        private IEnumerator Film()
        {
            for (int frame = 0; frame < FramesFilmed; frame++)
            {
                yield return new WaitForEndOfFrame();
                // A camera takes the content of its texture with it when it is destroyed (measured 2026-12-23),
                // so the pictures are copies.
                // Blit leaves its target active, and a screenshot taken at the end of the same frame reads the
                // active texture in place of the screen and is lost (RACE-19 and RACE-9, 2026-12-23).
                RenderTexture active = RenderTexture.active;
                for (int look = 0; look < cameras.Length; look++)
                    if (cameras[look] != null)
                        Graphics.Blit(cameras[look].targetTexture, photos[look]);
                RenderTexture.active = active;
            }
            ClearStage();
        }

        private void OnDestroy()
        {
            ClearStage();
            foreach (RenderTexture photo in photos)
                if (photo != null)
                    Destroy(photo);
        }

        private string SetUp(int look)
        {
            string part = RaceLookDresser.DecideSubstitute(RaceLookTable.EvaPartFor(0, false), look, GhostVisualBuilder.IsPartInstalled);
            string suitName = RaceLookDresser.SuitToPutOn(part, look) ?? RaceLookTable.StockSuitFor(look, false);
            ProtoCrewMember.KerbalSuit model = part == RaceLookTable.EvaPartFor(look, false)
                ? RaceLooks.StockSuitOf(RaceLookTable.LookAt(look).Suit) : ProtoCrewMember.KerbalSuit.Default;
            GameObject prefab = GameDatabase.Instance.GetComponent<SuitCombos>()?.helmetSuitPickerWindow?.previewTypes?
                .Find(p => p.suitType == model && p.gender == ProtoCrewMember.Gender.Male)?.prefabPreview;
            SuitCombo suit = RaceLookDresser.StockSuit(suitName);
            if (prefab == null || suit == null || suit.defaultSuitTexture == null)
            {
                ParsekLog.Warn(Tag, "Suit picture " + suitName + ": model=" + (prefab != null) + " suit=" + (suit?.defaultSuitTexture != null));
                return null;
            }

            GameObject kerbal = Instantiate(prefab);
            props.Add(kerbal);
            kerbal.transform.position = Stage + look * NextPlace;
            KerbalPreview preview = kerbal.GetComponent<KerbalPreview>();
            foreach (Material cloth in new[] { preview.bodyMaterial, preview.helmetMaterial, preview.neckringMaterial })
            {
                if (cloth == null)
                    continue;
                props.Add(cloth);
                RaceLookDresser.PutOn(cloth, suit, look);
            }

            int layer = LayerMask.GetMask("UI");
            Light light = Prop("Light", kerbal.transform.position + LightPlace).AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 15f;
            light.intensity = 1.3f;
            light.cullingMask = layer;

            const int width = (int)ShownWidth * PixelsPerUnit, height = (int)ShownHeight * PixelsPerUnit;
            var film = new RenderTexture(width, height, 24) { antiAliasing = 4 };
            props.Add(film);
            Camera camera = Prop("Camera", kerbal.transform.position + CameraPlace).AddComponent<Camera>();
            camera.transform.eulerAngles = new Vector3(0f, 180f, 0f);
            camera.orthographic = true;
            camera.orthographicSize = HalfHeightSeen;
            camera.cullingMask = layer;
            camera.farClipPlane = 10f;
            camera.clearFlags = CameraClearFlags.Color;
            camera.backgroundColor = Color.clear;
            camera.targetTexture = film;
            cameras[look] = camera;
            photos[look] = new RenderTexture(width, height, 0) { useMipMap = true };
            return suitName + "/" + width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture);
        }

        private GameObject Prop(string name, Vector3 place)
        {
            var prop = new GameObject("Parsek suit picture " + name);
            props.Add(prop);
            prop.transform.position = place;
            return prop;
        }

        private void ClearStage()
        {
            foreach (UnityEngine.Object prop in props)
                if (prop != null)
                    Destroy(prop);
            props.Clear();
        }
    }
}
