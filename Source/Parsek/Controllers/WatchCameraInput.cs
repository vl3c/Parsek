using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>The player's own camera input during a watch (7.7): a set point for the still check and the end of a mode ease.</summary>
    internal static class WatchCameraInput
    {
        /// <summary>
        /// True while the player turns the camera: stock's mouse look (the right button held, or
        /// its double-click lock), a middle drag, or a stock orbit key. Only this ends a mode
        /// ease: a zoom changes no angle, and a left click is a press on a window (an F jump).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsPlayerTurning()
        {
            return Input.GetMouseButton(1) || Input.GetMouseButton(2) || CameraMouseLook.MouseLocked
                || GameSettings.CAMERA_ORBIT_UP.GetKey() || GameSettings.CAMERA_ORBIT_DOWN.GetKey()
                || GameSettings.CAMERA_ORBIT_LEFT.GetKey() || GameSettings.CAMERA_ORBIT_RIGHT.GetKey();
        }

        /// <summary>
        /// True while the player turns or zooms the camera: a mouse button held (stock orbits the
        /// camera on a right or middle drag), the wheel, or a stock camera key.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsPlayerTurningOrZooming()
        {
            return IsPlayerTurning() || Input.GetMouseButton(0)
                || Math.Abs(Input.GetAxis("Mouse ScrollWheel")) > 0f
                || GameSettings.ZOOM_IN.GetKey() || GameSettings.ZOOM_OUT.GetKey();
        }
    }
}
