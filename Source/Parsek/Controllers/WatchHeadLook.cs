using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The player's turn of a watched kerbal's head, in a cabin and outside (docs/dev/design-far-watch.md
    /// 7.9 and 7.11): the right mouse button held as on the watch camera, the camera keys, and stock's
    /// reset key. The keys are read past the camera lock the mounted view holds itself.
    /// </summary>
    internal sealed class WatchHeadLook
    {
        // InternalCamera.orbitFactor, and the share of a second's turn its arrow keys make.
        private const float LookFactor = 20f;
        private const float KeyLookFactor = 20f;

        private float pitch, yaw;
        private bool looking;

        internal Quaternion Turn => Quaternion.Euler(pitch, yaw, 0f);

        /// <summary>The head straight, as a newly chosen view opens.</summary>
        internal void Reset()
        {
            pitch = 0f;
            yaw = 0f;
            looking = false;
        }

        /// <summary>One frame of the player's input, inside the given limits (degrees; pitch down is positive).</summary>
        internal void Step(bool pointerOverWindow, float minPitch, float maxPitch, float maxYaw)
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
                if (GameSettings.CAMERA_RESET.GetKeyDown(true)) Reset();
            }
            TurnBy(pitchStep, yawStep, minPitch, maxPitch, maxYaw);
        }

        /// <summary>As far as the head goes to one side: up, down, left, right, or ahead. False for another word.</summary>
        internal bool TryTurnToLimit(string direction, float minPitch, float maxPitch, float maxYaw,
            out float newPitch, out float newYaw)
        {
            const float Far = 360f;
            bool known = true;
            switch (direction)
            {
                case "up": TurnBy(-Far, 0f, minPitch, maxPitch, maxYaw); break;
                case "down": TurnBy(Far, 0f, minPitch, maxPitch, maxYaw); break;
                case "left": TurnBy(0f, -Far, minPitch, maxPitch, maxYaw); break;
                case "right": TurnBy(0f, Far, minPitch, maxPitch, maxYaw); break;
                case "ahead": Reset(); break;
                default: known = false; break;
            }
            newPitch = pitch;
            newYaw = yaw;
            return known;
        }

        private void TurnBy(float pitchStep, float yawStep, float minPitch, float maxPitch, float maxYaw)
        {
            if (pitchStep == 0f && yawStep == 0f) return;
            GhostCabinRules.StepLook(ref pitch, ref yaw, pitchStep, yawStep, minPitch, maxPitch, maxYaw);
            ParsekLog.VerboseRateLimited("CameraFollow", "watch-head-look", string.Format(CultureInfo.InvariantCulture,
                "Watch head turned: pitch={0:F1} yaw={1:F1}", pitch, yaw), 1.0);
        }
    }
}
