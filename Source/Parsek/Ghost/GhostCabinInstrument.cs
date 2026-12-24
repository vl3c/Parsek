using System.Collections.Generic;
using System.Globalization;
using KSP.Localization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// One flight instrument of a replayed ship's cabin. It takes the hand, the scale and the
    /// smoothing from the stock module on the prefab and shows the recording's value with that
    /// module's own formula (decompiled KSP 1.12.5, the stock class named at each). A module with
    /// no counterpart here (fuel, warning lights, a mod's screen) stays as the prefab shows it.
    /// </summary>
    internal abstract class GhostCabinInstrument
    {
        internal string Name;

        /// <summary>The instrument of a stock module, or null when Parsek drives none for it.</summary>
        internal static GhostCabinInstrument Read(InternalModule module)
        {
            GhostCabinInstrument found = null;
            if (module is InternalNavBall ball) found = NavBall.Read(ball);
            else if (module is InternalSpeed speed) found = SpeedText.Read(speed);
            else if (module is InternalAltimeterThreeHands altimeter) found = Altimeter.Read(altimeter);
            else if (module is InternalVSI vsi && vsi.hand != null)
                found = new Dial { Hand = vsi.hand, Initial = vsi.handInitial, Axis = vsi.axis, Smooth = vsi.smooth, Scale = vsi.increments, Value = VerticalSpeed };
            else if (module is InternalRadarAltitude radar && radar.hand != null)
                found = new Dial { Hand = radar.hand, Initial = radar.handInitial, Axis = radar.axis, Smooth = radar.smooth, Scale = radar.increments, Value = Radar };
            else if (module is InternalCompass compass && compass.hand != null)
                found = new Compass { Hand = compass.hand, Initial = compass.handInitial, Axis = compass.axis, Smooth = compass.smooth };
            else if (module is InternalAtmosphereDepth air && air.hand != null)
                found = new AirDepth { Hand = air.hand, Min = air.min, Max = air.max, Smooth = air.smooth };
            else if (module is InternalLeverThrottle lever && lever.leverObject != null)
                found = new ThrottleLever { Hand = lever.leverObject.transform, Initial = lever.leverInitial, Axis = lever.axis, Min = lever.angleMin, Max = lever.angleMax };
            else if (module is InternalAxisIndicatorPitch pitch && pitch.hand != null) pitch.hand.localPosition = pitch.mid;
            else if (module is InternalAxisIndicatorRoll roll && roll.hand != null) roll.hand.localPosition = roll.mid;
            else if (module is InternalAxisIndicatorYaw yaw && yaw.hand != null) yaw.hand.localPosition = yaw.mid;
            if (found != null) found.Name = module.GetType().Name.Substring("Internal".Length);
            return found;
        }

        /// <summary>Once, when the cabin is switched on.</summary>
        internal virtual void Start() { }

        /// <summary>Shows this frame's readings; <paramref name="first"/> puts the hand there at once.</summary>
        internal abstract void Show(ref GhostCabinReadings readings, bool first);

        internal virtual string Describe() => null;

        private static string Number(double value) => value.ToString("F1", CultureInfo.InvariantCulture);

        private static float Ease(float from, float to, float smooth, bool first)
        {
            return first ? to : Mathf.Lerp(from, to, smooth * Time.deltaTime);
        }

        private static float VerticalSpeed(ref GhostCabinReadings r) => r.HasVelocity ? Vector3.Dot(r.SurfaceVelocity, r.Up) : 0f;

        private static float Radar(ref GhostCabinReadings r) => (float)r.RadarAltitude;

        /// <summary>
        /// Stock's navball turn (<c>FlightGlobals.UpdateInformation</c>): <paramref name="offset"/>
        /// takes a world direction onto the ball, the result turns the ball itself.
        /// </summary>
        internal static Quaternion ShipOrientation(ref GhostCabinReadings r, out Quaternion offset)
        {
            offset = Quaternion.Euler(90f, 0f, 0f) * Quaternion.Inverse(r.PartRotation);
            return offset * Quaternion.LookRotation(r.North, r.Up);
        }

        /// <summary>Stock's heading (<c>FlightGlobals.UpdateInformation</c>), 0 to 360 degrees.</summary>
        internal static float Heading(ref GhostCabinReadings r)
        {
            return Quaternion.Inverse(ShipOrientation(ref r, out _)).eulerAngles.y;
        }

        private delegate float Reader(ref GhostCabinReadings readings);

        // InternalVSI, InternalRadarAltitude.
        private sealed class Dial : GhostCabinInstrument
        {
            internal Transform Hand;
            internal Quaternion Initial;
            internal Vector3 Axis;
            internal float Smooth;
            internal InternalDialIncrement Scale;
            internal Reader Value;
            private float shown;

            internal override void Show(ref GhostCabinReadings readings, bool first)
            {
                shown = Ease(shown, Value(ref readings), Smooth, first);
                Hand.localRotation = Initial * Quaternion.AngleAxis(Scale.CalculateAngle(shown), Axis);
            }

            internal override string Describe() => Number(shown);
        }

        private sealed class Compass : GhostCabinInstrument
        {
            internal Transform Hand;
            internal Quaternion Initial;
            internal Vector3 Axis;
            internal float Smooth;
            private float shown;

            internal override void Show(ref GhostCabinReadings readings, bool first)
            {
                float heading = Heading(ref readings);
                shown = first ? heading : Mathf.LerpAngle(shown, heading, Smooth * Time.deltaTime);
                Hand.localRotation = Initial * Quaternion.AngleAxis(shown, Axis);
            }

            internal override string Describe() => Number(shown);
        }

        private sealed class AirDepth : GhostCabinInstrument
        {
            internal Transform Hand;
            internal Vector3 Min, Max;
            internal float Smooth;
            private float target;

            internal override void Show(ref GhostCabinReadings readings, bool first)
            {
                target = readings.AirGauge;
                Vector3 place = Vector3.Lerp(Min, Max, target);
                Hand.localPosition = first ? place : Vector3.Lerp(Hand.localPosition, place, Time.deltaTime * Smooth);
            }

            internal override string Describe() => target.ToString("F2", CultureInfo.InvariantCulture);
        }

        private sealed class ThrottleLever : GhostCabinInstrument
        {
            internal Transform Hand;
            internal Quaternion Initial;
            internal Vector3 Axis;
            internal float Min, Max;
            private float shown;

            internal override void Show(ref GhostCabinReadings readings, bool first)
            {
                shown = readings.Throttle;
                Hand.localRotation = Initial * Quaternion.AngleAxis(Mathf.Lerp(Min, Max, shown), Axis);
            }

            internal override string Describe() => shown.ToString("F2", CultureInfo.InvariantCulture);
        }

        private sealed class Altimeter : GhostCabinInstrument
        {
            private static readonly double[] MetersPerTurn = { 1000.0, 10000.0, 100000.0 };
            private readonly Transform[] hands = new Transform[3];
            private readonly Quaternion[] initial = new Quaternion[3];
            private Vector3 axis;
            private float smooth;
            private double shown;

            internal static Altimeter Read(InternalAltimeterThreeHands module)
            {
                if (module.hand100 == null || module.hand1000 == null || module.hand10000 == null) return null;
                var altimeter = new Altimeter { axis = module.handAxis, smooth = module.smoothing };
                altimeter.hands[0] = module.hand100;
                altimeter.hands[1] = module.hand1000;
                altimeter.hands[2] = module.hand10000;
                altimeter.initial[0] = module.hand100Initial;
                altimeter.initial[1] = module.hand1000Initial;
                altimeter.initial[2] = module.hand10000Initial;
                return altimeter;
            }

            internal override void Show(ref GhostCabinReadings readings, bool first)
            {
                shown = first ? readings.Altitude
                    : shown + (readings.Altitude - shown) * Mathf.Clamp01(smooth * Time.deltaTime);
                for (int i = 0; i < hands.Length; i++)
                    hands[i].localRotation = initial[i] * Quaternion.AngleAxis(
                        GhostCabinRules.AltimeterHandDegrees(shown, MetersPerTurn[i]), axis);
            }

            internal override string Describe() => Number(shown);
        }

        private sealed class SpeedText : GhostCabinInstrument
        {
            private string font, align;
            private float size;
            private bool wrap;
            private Color color;
            private Transform place;
            private InternalText display;
            private string surfaceWord, orbitWord;
            private string[] units;

            internal static SpeedText Read(InternalSpeed module)
            {
                if (module.textObjectTransform == null) return null;
                return new SpeedText
                {
                    font = module.textFont, align = module.textAlign, size = module.textSize,
                    wrap = module.textWrapping, color = module.textColor, place = module.textObjectTransform
                };
            }

            // InternalSpeed.OnAwake: the display does not exist on the prefab, which is loaded
            // before InternalComponents.
            internal override void Start()
            {
                if (InternalComponents.Instance == null) return;
                display = InternalComponents.Instance.CreateText(font, size, place, "", color, wrap, align);
                orbitWord = Localizer.Format("#autoLOC_7003235");
                surfaceWord = Localizer.Format("#autoLOC_7003236");
                units = new[]
                {
                    Localizer.Format("#autoLOC_180095"), Localizer.Format("#autoLOC_180103"), Localizer.Format("#autoLOC_180098")
                };
            }

            internal override void Show(ref GhostCabinReadings readings, bool first)
            {
                if (display == null || display.text == null) return;
                double speed = !readings.HasVelocity ? 0.0
                    : (readings.OrbitSpeed ? readings.OrbitVelocity : readings.SurfaceVelocity).magnitude;
                double number = GhostCabinRules.SpeedNumber(speed, out string format, out GhostCabinRules.SpeedUnit unit);
                display.text.text = (readings.OrbitSpeed ? orbitWord : surfaceWord) + ": "
                    + KSPUtil.LocalizeNumber(number, format) + " " + units[(int)unit];
            }

            internal override string Describe() => display != null && display.text != null ? "'" + display.text.text + "'" : "'no display'";
        }

        private sealed class NavBall : GhostCabinInstrument
        {
            private Transform ball, frame;
            private Vector3 iconUp;
            private float threshold;
            private Quaternion vesselTurn, gaugeTurn;
            private Transform prograde, retrograde, normal, antiNormal, radialIn, radialOut;
            private float heading;

            internal static NavBall Read(InternalNavBall module)
            {
                if (module.navBall == null) return null;
                // No target, waypoint or maneuver node is recorded.
                var hidden = new List<Transform>
                {
                    module.progradeWaypoint, module.retrogradeWaypoint, module.progradeDeltaV, module.retrogradeDeltaV,
                    module.navWaypointVector, module.maneuverArrowVector
                };
                foreach (Transform marker in hidden)
                    if (marker != null) marker.gameObject.SetActive(false);
                return new NavBall
                {
                    ball = module.navBall, frame = module.transform, iconUp = module.iconUp, threshold = module.vectorVelocityThreshold,
                    vesselTurn = Quaternion.Euler(module.vesselOffset), gaugeTurn = Quaternion.Euler(module.gaugeOffset),
                    prograde = module.progradeVector, retrograde = module.retrogradeVector,
                    normal = module.normalVector, antiNormal = module.antiNormalVector,
                    radialIn = module.radialInVector, radialOut = module.radialOutVector
                };
            }

            internal override void Show(ref GhostCabinReadings readings, bool first)
            {
                Quaternion orientation = ShipOrientation(ref readings, out Quaternion offset);
                heading = Quaternion.Inverse(orientation).eulerAngles.y;
                ball.localRotation = vesselTurn * orientation * gaugeTurn;
                Vector3 along = readings.OrbitSpeed ? readings.OrbitVelocity : readings.SurfaceVelocity;
                bool moving = readings.HasVelocity && along.magnitude >= threshold;
                bool orbit = moving && readings.OrbitSpeed;
                Vector3 radial = Vector3.zero, across = Vector3.zero;
                if (orbit)
                {
                    radial = Vector3.ProjectOnPlane(readings.Up, readings.OrbitVelocity).normalized;
                    across = Vector3.Cross(radial, readings.OrbitVelocity.normalized);
                }
                Mark(prograde, along, moving, offset);
                Mark(retrograde, -along, moving, offset);
                Mark(normal, -across, orbit, offset);
                Mark(antiNormal, across, orbit, offset);
                Mark(radialIn, -radial, orbit, offset);
                Mark(radialOut, radial, orbit, offset);
            }

            private void Mark(Transform marker, Vector3 direction, bool shown, Quaternion offset)
            {
                if (marker == null) return;
                if (marker.gameObject.activeSelf != shown) marker.gameObject.SetActive(shown);
                if (!shown) return;
                marker.localRotation = vesselTurn * offset * Quaternion.FromToRotation(iconUp, direction) * gaugeTurn;
                Vector3 forward = marker.forward;
                marker.rotation = Quaternion.AngleAxis(-90f, forward) * Quaternion.LookRotation(forward, -frame.forward);
            }

            internal override string Describe() => "heading:" + Number(heading);
        }
    }
}
