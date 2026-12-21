using System;
using System.Collections.Generic;
using System.Reflection;

namespace Parsek
{
    /// <summary>
    /// Reads EVE's (EnvironmentalVisualEnhancements) cloud layer state by reflection for
    /// the render probe. EVE is not a compile-time reference: the layer type is found by
    /// name once, and each member goes through the shared
    /// <see cref="RenderProbeMemberReader"/> (resolved on first use and cached; a member
    /// that cannot be resolved or read is reported by ONE Warn naming it, then skipped and
    /// read as unknown).
    ///
    /// <para>Members used, from EVE as decompiled 2026-12-03 (the StockVolumetricClouds
    /// build): one <c>Atmosphere.CloudsPQS</c> MonoBehaviour per cloud layer, on a
    /// GameObject named <c>EVE Clouds: &lt;layer&gt;</c> parented to the body's PQS;
    /// its private fields <c>celestialBody</c> (CelestialBody), <c>body</c> (the body
    /// name), <c>sphere</c> (the PQS the layer follows), <c>scaled</c> (true while EVE
    /// draws the layer for scaled space: <c>OnSphereActive</c> clears it,
    /// <c>OnSphereInactive</c> sets it), <c>layerRaymarchedVolume</c>
    /// (CloudsRaymarchedVolume, the volumetric layer, null for a 2D-only layer) and
    /// <c>layer2D</c> (Clouds2D); stock <c>PQS.isActive</c> on the sphere;
    /// <c>CloudsRaymarchedVolume.enabled</c> and <c>VolumetricLayerScaledFade</c>
    /// (properties) and its private <c>scaledFadeStartAltitude</c> /
    /// <c>scaledFadeEndAltitude</c>. <c>CloudsPQS.Update</c> enables the volume only while
    /// <c>checkVisible</c> finds the flight camera below <c>scaledFadeEndAltitude</c>
    /// (camera distance from the body's transform minus the planet radius), and sets the
    /// fade from 1 at <c>scaledFadeStartAltitude</c> to 0 at the end altitude.</para>
    ///
    /// <para>The GameObject name, the sphere's position and the live object list are
    /// Unity reads the caller makes; nothing in this class calls Unity.</para>
    /// </summary>
    internal sealed class RenderProbeEveReader
    {
        /// <summary>The cloud layer type's full names, tried in order.</summary>
        internal static readonly string[] CloudsPqsTypeNames = { "Atmosphere.CloudsPQS" };

        private readonly Type cloudsPqsType;
        private readonly RenderProbeMemberReader members;

        internal RenderProbeEveReader(Type cloudsPqsType, Action<string> warn)
        {
            this.cloudsPqsType = cloudsPqsType;
            members = new RenderProbeMemberReader("EVE", warn);
        }

        internal bool Installed => cloudsPqsType != null;

        internal Type CloudsPqsType => cloudsPqsType;

        internal static Type FindType(IList<Assembly> assemblies)
        {
            return RenderProbeMemberReader.FindType(assemblies, CloudsPqsTypeNames);
        }

        /// <summary>
        /// One layer's state, without the two distances (the caller measures them from
        /// <see cref="RenderProbe.EveLayerState.Sphere"/> and <see cref="RenderProbe.EveLayerState.Body"/>).
        /// </summary>
        internal RenderProbe.EveLayerState ReadLayer(object cloudsPqs)
        {
            var s = new RenderProbe.EveLayerState
            {
                SphereOffsetMeters = double.NaN,
                CameraAltitudeMeters = double.NaN,
            };
            if (cloudsPqs == null)
                return s;
            s.Body = members.Read(cloudsPqs, "celestialBody");
            s.BodyName = members.Read(cloudsPqs, "body") as string;
            s.Sphere = members.Read(cloudsPqs, "sphere");
            s.SphereActive = members.ReadBool(s.Sphere, "isActive");
            s.Scaled = members.ReadBool(cloudsPqs, "scaled");

            if (members.TryRead(cloudsPqs, "layerRaymarchedVolume", out object volume))
            {
                s.VolumePresent = volume != null;
                if (volume != null)
                {
                    s.VolumeEnabled = members.ReadBool(volume, "enabled");
                    s.VolumetricFade = members.ReadFloat(volume, "VolumetricLayerScaledFade");
                    s.FadeStartAltitude = members.ReadFloat(volume, "scaledFadeStartAltitude");
                    s.FadeEndAltitude = members.ReadFloat(volume, "scaledFadeEndAltitude");
                }
            }
            if (members.TryRead(cloudsPqs, "layer2D", out object layer2D))
                s.Layer2DPresent = layer2D != null;
            return s;
        }
    }
}
