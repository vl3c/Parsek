using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Sweep-only diagnostic (todo GHOST-WATERFALL-LEGACY-SPOTLIGHT2-UNBUILT): what Waterfall's
    /// <c>ModuleWaterfallFX</c> on a state case's real part built, read by reflection (Parsek
    /// does not reference Waterfall). One Verbose line per module, only on a part that carries
    /// one, so a stock install never logs it. The fields are the decompiled ones: public
    /// <c>moduleID</c>, protected <c>started</c> / <c>config</c> / <c>allFX</c> /
    /// <c>activeFX</c> / <c>allTemplates</c>, private <c>isAwake</c>; per effect public
    /// <c>name</c> / <c>parentName</c> / <c>SavedNode</c> (the template library's own node,
    /// shared by every part using the template) and protected <c>effectTransforms</c>; per
    /// template public <c>templateName</c> / <c>overrideParentTransform</c>.
    /// Not wired into the sweep: every PP-4 flight with the two driver calls drifted an
    /// animated part's end pose (todo PARTPARITY-MAGNETOMETER-SIDEB-IOU-DRIFT). To debug a
    /// Waterfall part, call <see cref="LogRealPart"/> from <c>PartParityStateDriver</c> on a
    /// local build only.
    /// </summary>
    internal static class PartParityWaterfallProbe
    {
        internal const string ModuleName = "ModuleWaterfallFX";
        private const BindingFlags AnyInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Logs every ModuleWaterfallFX of the part; returns how many it logged.</summary>
        internal static int LogRealPart(string caseId, Part part, string when)
        {
            if (part == null || part.Modules == null) return 0;
            int logged = 0;
            for (int i = 0; i < part.Modules.Count; i++)
            {
                PartModule m = part.Modules[i];
                if (m == null || m.GetType().Name != ModuleName) continue;
                string line;
                try
                {
                    line = Describe(m, parent => DescribeParent(part, parent));
                }
                catch (Exception ex)
                {
                    line = "read threw " + ex.GetType().Name + ": " + ex.Message;
                }
                ParsekLog.Verbose(PartParitySweepRunner.Tag,
                    $"case {caseId}: waterfall probe {when} part='{part.partInfo?.name}' " +
                    $"module[{i.ToString(CultureInfo.InvariantCulture)}] {line}");
                logged++;
            }
            return logged;
        }

        // How many transforms of that name the live part has, and how many are active
        // (Waterfall attaches an effect only under an active one).
        private static string DescribeParent(Part part, string parentName)
        {
            UnityEngine.Transform[] found = part.FindModelTransforms(parentName);
            int active = 0;
            if (found != null)
                for (int i = 0; i < found.Length; i++)
                    if (found[i] != null && found[i].gameObject.activeInHierarchy) active++;
            return "found=" + (found?.Length ?? 0).ToString(CultureInfo.InvariantCulture)
                + " active=" + active.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Pure over reflection: one module's state as
        /// <c>moduleID=.. started=.. isAwake=.. config=.. allFX=N activeFX=N templates=[..] effects=[..]</c>.
        /// <paramref name="describeParent"/> adds the live part's view of each effect's parent
        /// (null leaves it out).
        /// </summary>
        internal static string Describe(object module, Func<string, string> describeParent)
        {
            if (module == null) return "module=null";
            var sb = new StringBuilder();
            sb.Append("moduleID='").Append(ReadField(module, "moduleID") as string ?? "").Append('\'');
            sb.Append(" started=").Append(Bool(ReadField(module, "started")));
            sb.Append(" isAwake=").Append(Bool(ReadField(module, "isAwake")));
            sb.Append(" config=").Append(ReadField(module, "config") != null ? "set" : "null");
            IList allFx = ReadField(module, "allFX") as IList;
            IList activeFx = ReadField(module, "activeFX") as IList;
            sb.Append(" allFX=").Append(Count(allFx));
            sb.Append(" activeFX=").Append(Count(activeFx));

            sb.Append(" templates=[");
            IList templates = ReadField(module, "allTemplates") as IList;
            if (templates != null)
                for (int i = 0; i < templates.Count; i++)
                {
                    if (i > 0) sb.Append("; ");
                    object t = templates[i];
                    string over = ReadField(t, "overrideParentTransform") as string;
                    sb.Append(ReadField(t, "templateName") as string ?? "?")
                        .Append(" override=").Append(string.IsNullOrEmpty(over) ? "-" : "'" + over + "'");
                }
            sb.Append(']');

            sb.Append(" effects=[");
            if (allFx != null)
                for (int i = 0; i < allFx.Count; i++)
                {
                    if (i > 0) sb.Append("; ");
                    object fx = allFx[i];
                    string parent = ReadField(fx, "parentName") as string ?? "";
                    ConfigNode saved = ReadProperty(fx, "SavedNode") as ConfigNode;
                    sb.Append(ReadField(fx, "name") as string ?? "?")
                        .Append(" parent='").Append(parent).Append('\'')
                        .Append(" transforms=").Append(Count(ReadField(fx, "effectTransforms") as IList))
                        .Append(" active=").Append(activeFx != null && activeFx.Contains(fx) ? "true" : "false")
                        .Append(" sharedParent='").Append(saved?.GetValue("parentName") ?? "-").Append('\'');
                    if (describeParent != null && parent.Length > 0)
                        sb.Append(' ').Append(describeParent(parent));
                }
            sb.Append(']');
            return sb.ToString();
        }

        private static string Bool(object v) => v is bool b ? (b ? "true" : "false") : "?";

        private static string Count(IList list)
            => list != null ? list.Count.ToString(CultureInfo.InvariantCulture) : "?";

        // A field of the type or any base type (private fields are per declaring type).
        private static object ReadField(object o, string name)
        {
            for (Type t = o?.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }

        private static object ReadProperty(object o, string name)
        {
            PropertyInfo p = o?.GetType().GetProperty(name, AnyInstance);
            return p != null && p.GetIndexParameters().Length == 0 ? p.GetValue(o, null) : null;
        }
    }
}
