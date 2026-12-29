using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The turning of one Firespitter propeller (<c>FSplanePropellerSpinner</c>, Firespitter 7.17,
    /// decompiled). One number, the share of full speed, goes to 1 while the engine runs and to 0 when
    /// it stops: along an exponential curve beside a stock engine module, and in a straight line
    /// beside Firespitter's own. Up to <see cref="discFrom"/> the propeller turns by that share;
    /// above it the propeller stands, its blades are hidden and the disc is shown and turns.
    /// Everything is a closed form of the playback UT over one segment, as in <see cref="ModSpinBody"/>.
    /// </summary>
    internal sealed class PropellerMotion
    {
        /// <summary>Degrees per second at full speed, and of the disc.</summary>
        public float bladeRate;
        public float discRate;
        /// <summary>The share above which the disc stands for the blades; above 1 for a propeller without one.</summary>
        public float discFrom = 2f;
        /// <summary>The disc is part of the propeller, which then turns on at the disc's rate.</summary>
        public bool discTurnsPropeller;
        /// <summary>The exponential curve's rate per second; 0 for the straight lines below.</summary>
        public float response;
        /// <summary>Shares per second gained and lost.</summary>
        public float gain;
        public float loss;
        /// <summary>The share turns with the engine's power, from <see cref="idleShare"/> at none to 1.</summary>
        public bool followsPower;
        public float idleShare;

        public double startUT;
        public double startShare;
        public double target;
        public double startBladeAngle;
        public double startDiscAngle;

        /// <summary>Pure: the share of full speed, both angles in degrees and whether the disc is shown.</summary>
        internal void At(double ut, out double share, out double bladeAngle, out double discAngle, out bool disc)
        {
            double t = ut - startUT;
            if (double.IsNaN(t) || double.IsInfinity(t) || t < 0.0) t = 0.0;
            share = ShareAfter(t);
            disc = share > discFrom;
            bool startsOnDisc = startShare > discFrom;
            double split = Math.Min(t, CrossingTime());
            double bladeTurn = startsOnDisc ? TurnAfter(t) - TurnAfter(split) : TurnAfter(split);
            double discTurn = discRate * (startsOnDisc ? split : t - split);
            bladeAngle = Wrap(startBladeAngle + bladeRate * bladeTurn + (discTurnsPropeller ? discTurn : 0.0));
            discAngle = Wrap(startDiscAngle + (discTurnsPropeller ? 0.0 : discTurn));
        }

        /// <summary>Starts or stops at <paramref name="ut"/>. Without <paramref name="ramped"/> it is at the new
        /// speed at once, and a start counts its angle from UT 0, so two pieces of one flight agree.</summary>
        internal void Set(bool on, double ut, bool ramped) => SetShare(on ? 1.0 : 0.0, ut, ramped);

        /// <summary>The same to any share of full speed.</summary>
        internal void SetShare(double newTarget, double ut, bool ramped)
        {
            At(ut, out double share, out double blade, out double disc, out _);
            target = newTarget;
            startShare = ramped ? share : target;
            bool fromOrigin = target > 0.0 && !ramped;
            startUT = fromOrigin ? 0.0 : ut;
            startBladeAngle = fromOrigin ? 0.0 : blade;
            startDiscAngle = fromOrigin ? 0.0 : disc;
        }

        /// <summary>Pure: the share a running engine of this power turns it at.</summary>
        internal double ShareAtPower(double power)
            => idleShare + (1.0 - idleShare) * Math.Min(Math.Max(power, 0.0), 1.0);

        internal void Reset()
        {
            startUT = startShare = target = startBladeAngle = startDiscAngle = 0.0;
        }

        private double LineRate => target >= startShare ? gain : loss;

        private double RampTime => LineRate > 0.0 ? Math.Abs(target - startShare) / LineRate : 0.0;

        private double ShareAfter(double t)
        {
            if (response > 0f) return target + (startShare - target) * Math.Exp(-response * t);
            double ramp = RampTime;
            return t >= ramp ? target : startShare + (target - startShare) * (t / ramp);
        }

        /// <summary>The integral of the share over the segment's first <paramref name="t"/> seconds.</summary>
        private double TurnAfter(double t)
        {
            if (response > 0f) return target * t + (startShare - target) * (1.0 - Math.Exp(-response * t)) / response;
            double ramp = RampTime;
            if (t >= ramp) return 0.5 * (startShare + target) * ramp + target * (t - ramp);
            return 0.5 * (startShare + ShareAfter(t)) * t;
        }

        /// <summary>When the segment passes <see cref="discFrom"/>; infinite when it does not.</summary>
        private double CrossingTime()
        {
            if ((startShare > discFrom) == (target > discFrom))
                return double.PositiveInfinity;
            double left = (discFrom - target) / (startShare - target);
            return response > 0f ? -Math.Log(left) / response : RampTime * (1.0 - left);
        }

        private static double Wrap(double angle)
        {
            angle %= 360.0;
            return angle < 0.0 ? angle + 360.0 : angle;
        }
    }

    /// <summary>One propeller on a ghost: its motion and what it moves and shows.</summary>
    internal sealed class PropellerGhostInfo
    {
        public PropellerMotion motion;
        /// <summary>Null when an earlier propeller module of the part turns the same transform.</summary>
        public Transform propeller;
        public Quaternion propellerRest = Quaternion.identity;
        public Transform disc;
        public Quaternion discRest = Quaternion.identity;
        public List<Renderer> blades = new List<Renderer>();
        public List<Renderer> discs = new List<Renderer>();
        public bool discShown;
    }

    internal static partial class GhostPlaybackLogic
    {
        // Unity's own calls stay in methods the test host never compiles.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WritePropeller(PropellerGhostInfo p, double bladeAngle, double discAngle, bool discShown)
        {
            if (p.propeller != null)
                p.propeller.localRotation = p.propellerRest * Quaternion.AngleAxis((float)bladeAngle, Vector3.forward);
            if (p.disc != null)
                p.disc.localRotation = p.discRest * Quaternion.AngleAxis((float)discAngle, Vector3.forward);
            if (discShown != p.discShown) ShowPropellerDisc(p, discShown);
        }

        /// <summary>Shows the disc or the blades. Their renderers, not their objects: a blade may hold
        /// the disc.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ShowPropellerDisc(PropellerGhostInfo p, bool discShown)
        {
            p.discShown = discShown;
            for (int i = 0; i < p.blades.Count; i++)
                if (p.blades[i] != null) p.blades[i].enabled = !discShown;
            for (int i = 0; i < p.discs.Count; i++)
                if (p.discs[i] != null) p.discs[i].enabled = discShown;
        }
    }
}
