using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The view through the eyes of a kerbal outside a ship, on EVA or in an outside command seat
    /// (docs/dev/design-far-watch.md 7.11): one more mounted camera on V's round. The picture is taken
    /// from between his eyes as his body moves, along the way his body faces turned by the player's look:
    /// the nods of his animations move the eye and never tilt the picture.
    /// </summary>
    internal sealed class WatchKerbalView
    {
        // Closer than the kerbal's own collar and arms (HullcamVDS uses the same for its kerbal camera).
        private const float NearClip = 0.08f;
        // How far a head in a helmet turns; pitch down is positive.
        private const float MinPitch = -60f;
        private const float MaxPitch = 70f;
        private const float MaxYaw = 100f;

        private readonly WatchHeadLook look = new WatchHeadLook();
        private GhostKerbalHead head;

        /// <summary>The kerbals who are parts of their own in a ghost's snapshot, as entries of V's round.
        /// <paramref name="opening"/>: the first recorded seats of the flight, which tell a kerbal in a cabin
        /// from his stand-in outside.</summary>
        internal static List<WatchMountedCamera> ReadKerbalCameras(ConfigNode snapshot, Func<string, string> partNameOf,
            string vesselName, float lens, CrewSeating opening = null)
        {
            Func<ConfigNode, string[]> crewOf = CrewOwnNames.OfSnapshot(snapshot, opening);
            return WatchMountedCameraRules.ReadShipCameras(snapshot, partNameOf, (name, part) =>
            {
                if (!GhostKerbalHead.IsKerbalPart(name)) return null;
                string[] crew = crewOf(part);
                string kerbal = crew.Length > 0 ? crew[0] : null;
                return new[]
                {
                    new WatchMountedCamera
                    {
                        ModuleIndex = WatchMountedCamera.EyesModuleIndex,
                        Name = ViewName(kerbal, vesselName),
                        Kerbal = kerbal,
                        NearClip = NearClip
                    }.WithEyeLens(lens)
                };
            });
        }

        /// <summary>A camera mod's cameras without the one it puts on a kerbal, which his own eyes replace.</summary>
        internal static Func<string, IList<WatchMountedCamera>> ExceptOnKerbals(Func<string, IList<WatchMountedCamera>> camerasOfPart)
            => name => GhostKerbalHead.IsKerbalPart(name) ? null : camerasOfPart(name);

        internal static string ViewName(string kerbal, string vesselName)
            => "EVA, " + (!string.IsNullOrEmpty(kerbal) ? kerbal : vesselName);

        /// <summary>A newly chosen kerbal looks straight ahead.</summary>
        internal void ResetLook() => look.Reset();

        /// <summary>His head is out of the picture and his eyes are known; false for a model without eyes.</summary>
        internal bool Ensure(Transform part)
        {
            if (head == null || head.Part != part)
            {
                ShowHead();
                head = GhostKerbalHead.Of(part);
            }
            if (head == null) return false;
            head.Hide();
            return true;
        }

        /// <summary>The kerbal is seen from outside again.</summary>
        internal void ShowHead()
        {
            if (head == null) return;
            head.Show();
            head = null;
        }

        internal void StepLook(bool pointerOverWindow) => look.Step(pointerOverWindow, MinPitch, MaxPitch, MaxYaw);

        internal bool TryTurnHeadToLimit(string direction, out float newPitch, out float newYaw)
            => look.TryTurnToLimit(direction, MinPitch, MaxPitch, MaxYaw, out newPitch, out newYaw);

        internal bool Place(Transform part, out Vector3 position, out Quaternion rotation)
        {
            bool ready = head != null && head.Part == part;
            position = ready ? head.EyePosition : Vector3.zero;
            rotation = ready ? part.rotation * look.Turn : Quaternion.identity;
            return ready;
        }

        /// <summary>For the log: where the eyes are in his body and what is left out of the picture.</summary>
        internal string DescribePicture(Transform part)
        {
            if (head == null || head.Part != part) return "head=none";
            Vector3 eyes = part.InverseTransformPoint(head.EyePosition);
            return string.Format(CultureInfo.InvariantCulture,
                "eyes=({0:F2},{1:F2},{2:F2}) headMeshes={3} hidden={4}",
                eyes.x, eyes.y, eyes.z, head.Meshes.Count, head.Hidden);
        }
    }
}
