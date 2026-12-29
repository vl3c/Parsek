using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Reads the links of the mod KAS (Kerbal Attachment System, 1.12) by name: pipes, winch cables and
    /// hoses between two parts, or from a part to a kerbal who carries the connector. Only a link its
    /// mod draws now is read: a connector locked in its winch with a ship on it has no cable. A loose
    /// connector, which swings from its winch or lies on the ground, has no part at its end and is not read.
    /// </summary>
    internal static class KasRead
    {
        internal const string AssemblyName = "KAS";
        private const string Tag = "KasLinks";
        /// <summary>For a joint without a limit; <see cref="CableState.length"/> only bounds what is believed.</summary>
        private const float NoLimitMeters = 100f;

        private const BindingFlags Members = BindingFlags.Public | BindingFlags.Instance;

        private static bool looked;
        private static Type sourceType, kerbalTargetType;
        private static PropertyInfo isLinked, linkTarget, linkRenderer, linkJoint, isStarted, rendererName, nodeTransform;
        private static FieldInfo maxLinkLength;

        // The link sources of the loaded ships, found again when a ship loads, leaves or changes its parts.
        private static readonly List<PartModule> sources = new List<PartModule>();
        private static long shipsSeen = -1;

        internal static bool Installed
        {
            get
            {
                if (!looked) Bind();
                return sourceType != null;
            }
        }

        internal static void GiveUp()
        {
            sourceType = null;
            sources.Clear();
        }

        /// <summary>Adds what holds now.</summary>
        internal static void ReadInto(List<LiveCable> cables)
        {
            FindSources();
            for (int i = 0; i < sources.Count; i++)
            {
                PartModule source = sources[i];
                if (source == null || source.vessel == null || !(bool)isLinked.GetValue(source, null)) continue;
                var target = linkTarget.GetValue(source, null) as PartModule;
                object renderer = linkRenderer.GetValue(source, null);
                if (target == null || target.vessel == null || renderer == null || !(bool)isStarted.GetValue(renderer, null)) continue;
                object joint = linkJoint.GetValue(source, null);
                float limit = joint != null && maxLinkLength.DeclaringType.IsInstanceOfType(joint)
                    ? (float)maxLinkLength.GetValue(joint) : 0f;
                cables.Add(new LiveCable
                {
                    mod = CableTrack.Kas,
                    length = limit > 0f ? limit : NoLimitMeters,
                    shipA = source.vessel,
                    shipB = target.vessel,
                    a = EndOf(source),
                    b = EndOf(target),
                    look = source.part.partInfo.name + "/" + (string)rendererName.GetValue(renderer, null),
                });
            }
        }

        private static void FindSources()
        {
            List<Vessel> ships = FlightGlobals.VesselsLoaded;
            // The root part's object, not its id: after a quickload every id is back and every module is new.
            long seen = 17;
            for (int i = 0; ships != null && i < ships.Count; i++)
                if (ships[i] != null && ships[i].parts != null)
                    seen = unchecked(seen * 31 + (ships[i].rootPart != null ? ships[i].rootPart.GetInstanceID() : 0) * 7L + ships[i].parts.Count);
            if (seen == shipsSeen) return;
            shipsSeen = seen;
            sources.Clear();
            for (int i = 0; ships != null && i < ships.Count; i++)
            {
                List<Part> parts = ships[i]?.parts;
                for (int p = 0; parts != null && p < parts.Count; p++)
                    for (int m = 0; parts[p] != null && m < parts[p].Modules.Count; m++)
                        if (sourceType.IsInstanceOfType(parts[p].Modules[m])) sources.Add(parts[p].Modules[m]);
            }
        }

        private static CableEnd EndOf(PartModule peer)
        {
            var end = new CableEnd { partPid = peer.part.persistentId, backpack = kerbalTargetType.IsInstanceOfType(peer) };
            if (end.backpack) return end;
            // Up through the local frames, which never change: world positions would give other last
            // digits each time, and an end that differs is another cable.
            var node = (Transform)nodeTransform.GetValue(peer, null);
            Transform root = peer.part.transform;
            Vector3 at = Vector3.zero, along = Vector3.forward;
            for (Transform t = node; t != null && t != root; t = t.parent)
            {
                at = t.localPosition + t.localRotation * Vector3.Scale(t.localScale, at);
                along = t.localRotation * along;
            }
            end.pos = at;
            end.normal = along;
            return end;
        }

        private static void Bind()
        {
            looked = true;
            Assembly mod = LoadedMods.Find(AssemblyName)?.assembly;
            if (mod == null) return;
            Type source = mod.GetType("KAS.KASLinkSourceBase");
            kerbalTargetType = mod.GetType("KAS.KASLinkTargetKerbal");
            isLinked = source?.GetProperty("isLinked", Members);
            linkTarget = source?.GetProperty("linkTarget", Members);
            linkRenderer = source?.GetProperty("linkRenderer", Members);
            linkJoint = source?.GetProperty("linkJoint", Members);
            nodeTransform = mod.GetType("KAS.AbstractLinkPeer")?.GetProperty("nodeTransform", Members);
            // The interface is in another assembly of the mod.
            isStarted = linkRenderer?.PropertyType.GetProperty("isStarted", Members);
            rendererName = linkRenderer?.PropertyType.GetProperty("cfgRendererName", Members);
            maxLinkLength = mod.GetType("KAS.AbstractJoint")?.GetField("maxLinkLength", Members);
            if (kerbalTargetType == null || isLinked == null || linkTarget == null || linkRenderer == null || linkJoint == null
                || nodeTransform == null || isStarted == null || rendererName == null || maxLinkLength == null)
            {
                ParsekLog.Warn(Tag, "KAS is installed but its links can not be read; pipes and cables are not recorded");
                return;
            }
            sourceType = source;
            ParsekLog.Info(Tag, "KAS found: pipes, cables and hoses are recorded");
        }
    }
}
