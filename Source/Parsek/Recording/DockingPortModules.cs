using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Parsek
{
    // ==========================================================================================
    // THE ONE PLACE that knows which part modules are docking ports: stock's ModuleDockingNode,
    // Flexible Docking's tube FlexoTube (a subclass of it with the same save keys, so only its saved
    // name needs a line here) and the three of IR ConnectionSystem (1.0.13, with DockingFunctions 1.0.11; read from source,
    // docs/dev/mod-compatibility-notes.md, "Infernal Robotics"):
    //   ModuleIRLEE  the latching end of an arm (docks with a ModuleIRGF),
    //   ModuleIRGF   the grapple fixture it takes hold of,
    //   ModuleIRBM   the berthing ring (docks with another ModuleIRBM).
    //
    // None of the three derives from the stock module, but a dock of theirs is an ordinary one: stock
    // Part.Couple, a DockedVesselInfo per side in the public field `vesselInfo`, the partner's
    // flightID in `dockedPartUId`, and the same save keys (dockUId, DOCKEDVESSEL). Only "Docked"
    // makes one vessel; "Captured" and "Latched" hold two vessels together with a physics joint.
    //
    // ModuleIRAttachment (magnet and grasper) is deliberately not here: it takes hold of any part,
    // and the mod itself forgets the docked vessel on the next load.
    // ==========================================================================================
    internal static class DockingPortModules
    {
        internal const string StockModuleName = "ModuleDockingNode";
        internal const string LatchingEndModuleName = "ModuleIRLEE";
        internal const string GrappleFixtureModuleName = "ModuleIRGF";
        internal const string BerthingModuleName = "ModuleIRBM";

        internal const string PartnerKey = "dockUId";
        internal const string DockedVesselNode = "DOCKEDVESSEL";
        internal const string StateKey = "state";

        private const string Tag = "DockingPorts";

        /// <summary>One port module: whether it holds a dock record, and the partner's flightID.</summary>
        internal readonly struct PortState
        {
            internal readonly DockedVesselInfo VesselInfo;
            internal readonly uint DockedPartUId;

            internal PortState(DockedVesselInfo vesselInfo, uint dockedPartUId)
            {
                VesselInfo = vesselInfo;
                DockedPartUId = dockedPartUId;
            }
        }

        internal static bool IsConnectionSystemPortName(string moduleName)
        {
            return string.Equals(moduleName, LatchingEndModuleName, StringComparison.Ordinal)
                || string.Equals(moduleName, GrappleFixtureModuleName, StringComparison.Ordinal)
                || string.Equals(moduleName, BerthingModuleName, StringComparison.Ordinal);
        }

        internal static bool IsDockingPortName(string moduleName)
        {
            return string.Equals(moduleName, StockModuleName, StringComparison.Ordinal)
                || string.Equals(moduleName, ModPartModuleTable.FlexoTubeModuleName, StringComparison.Ordinal)
                || IsConnectionSystemPortName(moduleName);
        }

        /// <summary>
        /// The states in which a ConnectionSystem port pulls at another one. "Latched" and "Docked"
        /// are at rest.
        /// </summary>
        internal static bool IsConnectionSystemCaptureState(string state)
        {
            return string.Equals(state, "Capturing", StringComparison.Ordinal)
                || string.Equals(state, "Captured", StringComparison.Ordinal)
                || string.Equals(state, "Latching", StringComparison.Ordinal)
                || string.Equals(state, "Pre Latched", StringComparison.Ordinal);
        }

        /// <summary>
        /// Reads a live port. False when <paramref name="module"/> is not a docking port, or is one
        /// of the mod's whose fields no longer have the names read here (logged once per type).
        /// </summary>
        internal static bool TryRead(PartModule module, out PortState port)
        {
            port = default(PortState);
            if (module is ModuleDockingNode stock)
            {
                port = new PortState(stock.vesselInfo, stock.dockedPartUId);
                return true;
            }
            if (module == null || !IsConnectionSystemPortName(module.moduleName)) return false;
            return TryReadFields(module, module.moduleName, out port);
        }

        /// <summary>The public fields of one of the mod's port modules, by name.</summary>
        internal static bool TryReadFields(object module, string moduleName, out PortState port)
        {
            port = default(PortState);
            if (module == null) return false;
            PortFields fields = FieldsOf(module.GetType(), moduleName);
            if (fields.vesselInfo == null || fields.dockedPartUId == null) return false;
            port = new PortState(
                (DockedVesselInfo)fields.vesselInfo.GetValue(module),
                (uint)fields.dockedPartUId.GetValue(module));
            return true;
        }

        /// <summary>The live state name of a ConnectionSystem port (its public <c>DockStatus</c>).</summary>
        internal static bool TryReadConnectionSystemState(PartModule module, out string state)
        {
            state = null;
            if (module == null || !IsConnectionSystemPortName(module.moduleName)) return false;
            state = FieldsOf(module.GetType(), module.moduleName).dockStatus?.GetValue(module) as string;
            return state != null;
        }

        /// <summary>True when the part carries a docking port, stock or ConnectionSystem.</summary>
        internal static bool PartHasPort(Part part)
        {
            if (part == null || part.Modules == null) return false;
            for (int m = 0; m < part.Modules.Count; m++)
            {
                PartModule module = part.Modules[m];
                if (module is ModuleDockingNode
                    || (module != null && IsConnectionSystemPortName(module.moduleName)))
                    return true;
            }
            return false;
        }

        private struct PortFields
        {
            internal FieldInfo vesselInfo;
            internal FieldInfo dockedPartUId;
            internal FieldInfo dockStatus;
        }

        // The mod's module types are fixed for the life of the process.
        private static readonly Dictionary<Type, PortFields> fieldsByType = new Dictionary<Type, PortFields>();

        private static PortFields FieldsOf(Type type, string moduleName)
        {
            if (fieldsByType.TryGetValue(type, out PortFields fields)) return fields;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            fields.vesselInfo = type.GetField("vesselInfo", flags);
            fields.dockedPartUId = type.GetField("dockedPartUId", flags);
            fields.dockStatus = type.GetField("DockStatus", flags);
            if (fields.vesselInfo != null && fields.vesselInfo.FieldType != typeof(DockedVesselInfo))
                fields.vesselInfo = null;
            if (fields.dockedPartUId != null && fields.dockedPartUId.FieldType != typeof(uint))
                fields.dockedPartUId = null;
            fieldsByType[type] = fields;
            bool ok = fields.vesselInfo != null && fields.dockedPartUId != null;
            string line = $"Docking port module {moduleName}: dock record fields " +
                (ok ? "found" : "NOT found, its docks are not read as docks");
            if (ok) ParsekLog.Verbose(Tag, line);
            else ParsekLog.Warn(Tag, line);
            return fields;
        }

        // ------------------------------------------------------------------ spawn nodes

        /// <summary>
        /// Lets go of every ConnectionSystem port of <paramref name="vesselNode"/> whose partner
        /// part is not aboard: partner id 0, no dock record, and the resting state. A snapshot taken
        /// while an arm held another ship names a part of that ship; the mod waits for it without
        /// end on load (<c>WaitAndInitialize</c>), which leaves the port dead, or joins the two
        /// ships over any distance. A part number must already be the spawned one. Pure. Returns
        /// the ports released.
        /// </summary>
        internal static int ReleasePortsWithAbsentPartner(ConfigNode vesselNode)
        {
            if (vesselNode == null) return 0;
            ConfigNode[] parts = vesselNode.GetNodes("PART");
            HashSet<uint> aboard = null;
            int released = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                ConfigNode[] modules = parts[i].GetNodes("MODULE");
                for (int m = 0; m < modules.Length; m++)
                {
                    ConfigNode module = modules[m];
                    string name = module.GetValue("name");
                    if (!IsConnectionSystemPortName(name)) continue;
                    if (!TryParseUid(module.GetValue(PartnerKey), out uint partner) || partner == 0) continue;
                    if (aboard == null) aboard = CollectFlightIds(parts);
                    if (aboard.Contains(partner)) continue;
                    module.SetValue(PartnerKey, "0", true);
                    module.RemoveNodes(DockedVesselNode);
                    module.SetValue(StateKey, RestingState(name, module.GetValue(StateKey)), true);
                    released++;
                }
            }
            return released;
        }

        /// <summary>The state a port of this module rests in with nothing near it.</summary>
        internal static string RestingState(string moduleName, string state)
        {
            if (!string.Equals(moduleName, BerthingModuleName, StringComparison.Ordinal)) return "Ready";
            // The reaching half of a pair rests in "Active". Everything else ("... (passive)", and
            // "Docked", which does not say which half it was) rests in "Passive", the one state a
            // passive-only ring has and any other ring is switched out of from its menu.
            switch (state)
            {
                case "Active":
                case "Approaching":
                case "Latching":
                case "Pre Latched":
                case "Latch Failed":
                case "Latched":
                    return "Active";
                default:
                    return "Passive";
            }
        }

        private static HashSet<uint> CollectFlightIds(ConfigNode[] parts)
        {
            var ids = new HashSet<uint>();
            for (int i = 0; i < parts.Length; i++)
                if (TryParseUid(parts[i].GetValue("uid"), out uint uid) && uid != 0) ids.Add(uid);
            return ids;
        }

        private static bool TryParseUid(string raw, out uint uid)
            => uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uid);
    }
}
