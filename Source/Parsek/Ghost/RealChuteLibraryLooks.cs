using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One <c>CASE_TEXTURE</c> of a RealChute texture library.</summary>
    internal sealed class RealChuteCaseTexture
    {
        public string name = string.Empty;
        public string[] types = new string[0];
        public string textureURL = string.Empty;
    }

    /// <summary>One <c>CANOPY_TEXTURE</c> of a RealChute texture library.</summary>
    internal sealed class RealChuteCanopyTexture
    {
        public string name = string.Empty;
        public string textureURL = string.Empty;
    }

    /// <summary>One <c>PARAMETERS</c> node of a <c>CANOPY_MODEL</c>: the model one canopy index uses.</summary>
    internal sealed class RealChuteModelParameters
    {
        public string modelURL = string.Empty;
        public string transformName = string.Empty;
        public string preDepAnim = string.Empty;
        public string depAnim = string.Empty;
    }

    /// <summary>One <c>CANOPY_MODEL</c> of a RealChute texture library, with RealChute's field defaults.</summary>
    internal sealed class RealChuteCanopyModel
    {
        public string name = string.Empty;
        public float diameter = 10f;
        public int count = 1;
        public List<RealChuteModelParameters> parameters = new List<RealChuteModelParameters>();
    }

    /// <summary>A RealChute <c>TEXTURE_LIBRARY</c> config node, its entries in config order.</summary>
    internal sealed class RealChuteTextureLibrary
    {
        public string name = string.Empty;
        public List<RealChuteCaseTexture> cases = new List<RealChuteCaseTexture>();
        public List<RealChuteCanopyTexture> canopies = new List<RealChuteCanopyTexture>();
        public List<RealChuteCanopyModel> models = new List<RealChuteCanopyModel>();
    }

    /// <summary>What a RealChute canopy shows in flight: its texture and the library model swapped in.</summary>
    internal sealed class RealChuteCanopyLook
    {
        public int index;
        public int chuteId = -1;
        public int modelId = -1;

        /// <summary>The canopy texture to draw; null keeps the canopy's own.</summary>
        public RealChuteCanopyTexture texture;
        public string textureOutcome = "none";

        /// <summary>The library model swapped in for the canopy; null keeps the prefab canopy.</summary>
        public RealChuteCanopyModel model;
        public RealChuteModelParameters parameters;
        public string modelOutcome = "none";

        /// <summary>The library model root's world scale (<see cref="RealChuteLibraryLooks.LibraryModelScale"/>), NaN with no swap.</summary>
        public float modelScale = float.NaN;
    }

    /// <summary>The library looks of one RealChute part, as RealChute's flight start draws them.</summary>
    internal sealed class RealChuteLookPlan
    {
        public string libraryName = string.Empty;
        public string chuteType = string.Empty;
        public int caseId = -1;

        /// <summary>The case texture to draw; null keeps the part's own.</summary>
        public RealChuteCaseTexture caseTexture;
        public string caseOutcome = "none";
        public List<RealChuteCanopyLook> canopies = new List<RealChuteCanopyLook>();

        /// <summary>
        /// The canopy index where RealChute's flight start throws (a <c>CHUTE</c> past the
        /// module's canopies, a model with too few <c>PARAMETERS</c>), -1 when it does not. From
        /// there no canopy is looked after and the case keeps its own texture.
        /// </summary>
        public int abortedAtCanopy = -1;
    }

    /// <summary>One canopy's <c>CHUTE</c> choice as the VAB first leaves it.</summary>
    internal sealed class RealChuteEditorChute
    {
        public int chuteId = -1;
        public int modelId = -1;
        public int typeId;
    }

    /// <summary>
    /// What RealChute's editor writes into a freshly placed part's <c>ProceduralChute</c> before
    /// the player touches it (<see cref="RealChuteEditorDefaults"/>).
    /// </summary>
    internal sealed class RealChuteEditorState
    {
        public int caseId = -1;
        public int sizeIndex;
        public List<RealChuteEditorChute> chutes = new List<RealChuteEditorChute>();
    }

    /// <summary>
    /// Pure reproduction of RealChute's flight-start looks (v1.4.10.1 <c>ProceduralChute.OnStart</c>
    /// / <c>UpdateCaseTexture</c>, <c>ChuteTemplate.Initialize</c> / <c>UpdateCanopy</c> /
    /// <c>UpdateCanopyTexture</c>, <c>Libraries/TextureLibrary</c>) from the part's texture
    /// library and the snapshot's persisted ids. The flight path only reads the ids: the editor's
    /// defaults from <c>currentCase</c> / <c>currentCanopies</c> / <c>currentCanopyModels</c> fill
    /// an id of -1 when the part loads in the VAB, and a part that never did keeps -1, which in
    /// flight leaves the prefab's own look. Nyan mode is not read.
    /// </summary>
    internal static class RealChuteLibraryLooks
    {
        internal const string TextureLibraryNodeName = "TEXTURE_LIBRARY";

        /// <summary>
        /// Parses one <c>TEXTURE_LIBRARY</c> node. A name repeated within one list keeps its first
        /// entry (RealChute's dictionaries refuse a repeat). Null for a null node.
        /// </summary>
        internal static RealChuteTextureLibrary ParseLibrary(ConfigNode node)
        {
            if (node == null) return null;
            var lib = new RealChuteTextureLibrary { name = Str(node, "name") };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode n in node.GetNodes("CASE_TEXTURE"))
            {
                var c = new RealChuteCaseTexture
                {
                    name = Str(n, "name"),
                    types = n.HasValue("types") ? ParseArray(n.GetValue("types")) : new string[0],
                    textureURL = Str(n, "textureURL")
                };
                if (seen.Add(c.name)) lib.cases.Add(c);
            }
            seen.Clear();
            foreach (ConfigNode n in node.GetNodes("CANOPY_TEXTURE"))
            {
                var c = new RealChuteCanopyTexture { name = Str(n, "name"), textureURL = Str(n, "textureURL") };
                if (seen.Add(c.name)) lib.canopies.Add(c);
            }
            seen.Clear();
            foreach (ConfigNode n in node.GetNodes("CANOPY_MODEL"))
            {
                var m = new RealChuteCanopyModel { name = Str(n, "name") };
                if (float.TryParse(n.GetValue("diameter"), NumberStyles.Float, CultureInfo.InvariantCulture, out float d))
                    m.diameter = d;
                if (int.TryParse(n.GetValue("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
                    m.count = count;
                foreach (ConfigNode p in n.GetNodes("PARAMETERS"))
                {
                    m.parameters.Add(new RealChuteModelParameters
                    {
                        modelURL = Str(p, "modelURL"),
                        transformName = Str(p, "transformName"),
                        preDepAnim = Str(p, "preDepAnim"),
                        depAnim = Str(p, "depAnim")
                    });
                }
                if (seen.Add(m.name)) lib.models.Add(m);
            }
            return lib;
        }

        /// <summary>The first library of this name (RealChute's <c>TextureLibrary.TryGetConfig</c>), null when none.</summary>
        internal static RealChuteTextureLibrary FindLibrary(IList<ConfigNode> libraries, string name)
        {
            if (libraries == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < libraries.Count; i++)
            {
                if (libraries[i] != null && string.Equals(libraries[i].GetValue("name"), name, StringComparison.Ordinal))
                    return ParseLibrary(libraries[i]);
            }
            return null;
        }

        /// <summary>
        /// The cases of one chute type, in config order (<c>TextureConfig.Types</c>): the index
        /// space of <c>caseId</c>, both in the VAB's case selector and in flight.
        /// </summary>
        internal static List<RealChuteCaseTexture> CasesOfType(RealChuteTextureLibrary lib, string type)
        {
            var list = new List<RealChuteCaseTexture>();
            if (lib == null || type == null) return list;
            for (int i = 0; i < lib.cases.Count; i++)
            {
                string[] types = lib.cases[i].types;
                for (int t = 0; t < types.Length; t++)
                {
                    if (string.Equals(types[t], type, StringComparison.Ordinal))
                    {
                        list.Add(lib.cases[i]);
                        break;
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// The case texture <c>UpdateCaseTexture</c> draws: <c>TryGetCase(caseId, type)</c>, the
        /// caseId-th case of the part's type. Null (with the reason) when RealChute leaves the
        /// case alone: no such case, or the case names no texture.
        /// </summary>
        internal static RealChuteCaseTexture ResolveCase(RealChuteTextureLibrary lib, string type, int caseId,
            out string outcome)
        {
            List<RealChuteCaseTexture> cases = CasesOfType(lib, type);
            if (caseId < 0 || caseId >= cases.Count)
            {
                outcome = "no case " + caseId.ToString(CultureInfo.InvariantCulture) + " of type '" + type + "' ("
                    + cases.Count.ToString(CultureInfo.InvariantCulture) + " cases)";
                return null;
            }
            RealChuteCaseTexture c = cases[caseId];
            if (string.IsNullOrEmpty(c.textureURL))
            {
                outcome = "case '" + c.name + "' has no textureURL";
                return null;
            }
            outcome = "case '" + c.name + "'";
            return c;
        }

        /// <summary>
        /// The canopy texture <c>UpdateCanopyTexture</c> draws: the chuteId-th canopy texture of
        /// the library. Null (with the reason) when there is none or it names no texture.
        /// </summary>
        internal static RealChuteCanopyTexture ResolveCanopyTexture(RealChuteTextureLibrary lib, int chuteId,
            out string outcome)
        {
            if (lib == null || chuteId < 0 || chuteId >= lib.canopies.Count)
            {
                outcome = "no canopy texture " + chuteId.ToString(CultureInfo.InvariantCulture);
                return null;
            }
            RealChuteCanopyTexture c = lib.canopies[chuteId];
            if (string.IsNullOrEmpty(c.textureURL))
            {
                outcome = "canopy texture '" + c.name + "' has no textureURL";
                return null;
            }
            outcome = "canopy texture '" + c.name + "'";
            return c;
        }

        /// <summary>
        /// The library's modelId-th canopy model (<c>TextureConfig.TryGetModel(int)</c>: the
        /// index runs over EVERY model in config order, in flight as in the selector of a library
        /// whose models all carry enough <c>PARAMETERS</c>). Null when there is none.
        /// </summary>
        internal static RealChuteCanopyModel ResolveModel(RealChuteTextureLibrary lib, int modelId)
        {
            if (lib == null || modelId < 0 || modelId >= lib.models.Count) return null;
            return lib.models[modelId];
        }

        /// <summary>
        /// RealChute's library canopy size (<c>UpdateCanopyScale(model root, model.Count,
        /// model.Diameter)</c>): <c>GetDiameter(DeployedArea / count) / diameter</c>, the world
        /// scale of the instantiated model root. NaN where RealChute's arithmetic has no finite answer.
        /// </summary>
        internal static float LibraryModelScale(float deployedDiameter, RealChuteCanopyModel model)
        {
            if (model == null || model.count <= 0 || !(model.diameter > 0f)) return float.NaN;
            float s = RealChuteGhostSpecReader.CanopyScale(deployedDiameter, model.count, model.diameter);
            return float.IsNaN(s) || float.IsInfinity(s) ? float.NaN : s;
        }

        /// <summary>
        /// The local scale of a library model root as RealChute's <c>ChuteTemplate.UpdateCanopy</c>
        /// leaves it: the unparented model takes the uniform scale <paramref name="worldScale"/>,
        /// <c>Object.Instantiate(model, canopy.parent, true)</c> keeps its world rotation and
        /// scale, and its rotation is then set to the old canopy's (the local rotation becomes
        /// <paramref name="rootLocalRotation"/>, the local scale stays). Unity's world-stays
        /// reparent sets <c>localScale</c> to the diagonal of
        /// <c>inverse(parentRS * localRotation) * worldRS</c>; this is that operation with the
        /// unparented model facing the way the root ends up (<c>parentRotation * rootLocalRotation</c>),
        /// so the root's three axes come out <paramref name="worldScale"/> long under a parent
        /// scaled unevenly (a part's MODEL <c>scale</c>) and turned against it. Dividing by the
        /// parent's own scale per axis is wrong whenever the canopy is turned inside its parent
        /// (RealChute's canopies sit at -90 degrees about X in theirs): it trades the parent's
        /// Y and Z scales. Live RealChute reparents the model as it came from the game database
        /// (unturned in the world), so the real part's root picks up a share of the parent's
        /// unevenness that depends on how the part faces in the Unity world at flight start;
        /// no recording carries that, and this is the orientation-free value the diameter math
        /// asks for. Inputs are in the part's frame: the parent's three scaled axes
        /// (its world rotation-and-scale columns), the parent's rotation (the product of the
        /// local rotations) and the canopy's local rotation. False when the scale is not a
        /// positive number or the parent squashes an axis to nothing.
        /// </summary>
        internal static bool TryLibraryRootLocalScale(float worldScale,
            Vector3 parentAxisX, Vector3 parentAxisY, Vector3 parentAxisZ,
            Quaternion parentRotation, Quaternion rootLocalRotation, out Vector3 local)
        {
            local = Vector3.one;
            if (!(worldScale > 0f) || float.IsInfinity(worldScale)) return false;
            if (!FiniteVector(parentAxisX) || !FiniteVector(parentAxisY) || !FiniteVector(parentAxisZ)) return false;
            Quaternion rl = NormalizedOrNull(rootLocalRotation, out bool rlOk);
            Quaternion rp = NormalizedOrNull(parentRotation, out bool rpOk);
            if (!rlOk || !rpOk) return false;

            // M = parentRS * R(rootLocalRotation): column j is parentRS applied to R(rl) e_j.
            Vector3 c0 = ApplyColumns(parentAxisX, parentAxisY, parentAxisZ, Rotate(rl, new Vector3(1f, 0f, 0f)));
            Vector3 c1 = ApplyColumns(parentAxisX, parentAxisY, parentAxisZ, Rotate(rl, new Vector3(0f, 1f, 0f)));
            Vector3 c2 = ApplyColumns(parentAxisX, parentAxisY, parentAxisZ, Rotate(rl, new Vector3(0f, 0f, 1f)));
            double det = Det(c0, c1, c2);
            double size = Math.Abs(Det(parentAxisX, parentAxisY, parentAxisZ));
            if (!(size > 1e-12) || !(Math.Abs(det) > 1e-12) || double.IsInfinity(det)) return false;

            // worldRS = worldScale * R(parentRotation * rootLocalRotation); local_i = (M^-1 worldRS e_i)_i.
            Quaternion rc = Multiply(rp, rl);
            double lx = SolveComponent(c0, c1, c2, det, Rotate(rc, new Vector3(1f, 0f, 0f)), 0);
            double ly = SolveComponent(c0, c1, c2, det, Rotate(rc, new Vector3(0f, 1f, 0f)), 1);
            double lz = SolveComponent(c0, c1, c2, det, Rotate(rc, new Vector3(0f, 0f, 1f)), 2);
            local = new Vector3((float)(worldScale * lx), (float)(worldScale * ly), (float)(worldScale * lz));
            return FiniteVector(local) && Math.Abs(local.x) > 0f && Math.Abs(local.y) > 0f && Math.Abs(local.z) > 0f;
        }

        /// <summary>
        /// The library model root's three axes in the part's frame (the columns of
        /// <c>parentRS * R(rootLocalRotation) * diag(localScale)</c>): what the root draws at.
        /// </summary>
        internal static void LibraryRootAxesInPart(
            Vector3 parentAxisX, Vector3 parentAxisY, Vector3 parentAxisZ,
            Quaternion rootLocalRotation, Vector3 localScale, out Vector3 axisX, out Vector3 axisY, out Vector3 axisZ)
        {
            Quaternion rl = NormalizedOrNull(rootLocalRotation, out _);
            axisX = ApplyColumns(parentAxisX, parentAxisY, parentAxisZ, Rotate(rl, new Vector3(localScale.x, 0f, 0f)));
            axisY = ApplyColumns(parentAxisX, parentAxisY, parentAxisZ, Rotate(rl, new Vector3(0f, localScale.y, 0f)));
            axisZ = ApplyColumns(parentAxisX, parentAxisY, parentAxisZ, Rotate(rl, new Vector3(0f, 0f, localScale.z)));
        }

        private static bool FiniteVector(Vector3 v)
            => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
               && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

        private static Quaternion NormalizedOrNull(Quaternion q, out bool ok)
        {
            double n = Math.Sqrt((double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w);
            ok = n > 1e-6 && !double.IsNaN(n) && !double.IsInfinity(n);
            if (!ok) return new Quaternion(0f, 0f, 0f, 1f);
            return new Quaternion((float)(q.x / n), (float)(q.y / n), (float)(q.z / n), (float)(q.w / n));
        }

        // Quaternion arithmetic written out: Unity's own operators are not all managed code,
        // and the headless tests call these.
        private static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            double qx = q.x, qy = q.y, qz = q.z, qw = q.w;
            double tx = 2.0 * (qy * v.z - qz * v.y);
            double ty = 2.0 * (qz * v.x - qx * v.z);
            double tz = 2.0 * (qx * v.y - qy * v.x);
            return new Vector3(
                (float)(v.x + qw * tx + (qy * tz - qz * ty)),
                (float)(v.y + qw * ty + (qz * tx - qx * tz)),
                (float)(v.z + qw * tz + (qx * ty - qy * tx)));
        }

        private static Quaternion Multiply(Quaternion a, Quaternion b)
            => new Quaternion(
                a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
                a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
                a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
                a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        private static Vector3 ApplyColumns(Vector3 cx, Vector3 cy, Vector3 cz, Vector3 v)
            => new Vector3(
                (float)((double)cx.x * v.x + (double)cy.x * v.y + (double)cz.x * v.z),
                (float)((double)cx.y * v.x + (double)cy.y * v.y + (double)cz.y * v.z),
                (float)((double)cx.z * v.x + (double)cy.z * v.y + (double)cz.z * v.z));

        private static double Det(Vector3 a, Vector3 b, Vector3 c)
            => (double)a.x * ((double)b.y * c.z - (double)b.z * c.y)
               - (double)b.x * ((double)a.y * c.z - (double)a.z * c.y)
               + (double)c.x * ((double)a.y * b.z - (double)a.z * b.y);

        /// <summary>Component <paramref name="index"/> of x solving [c0 c1 c2] x = rhs (Cramer's rule).</summary>
        private static double SolveComponent(Vector3 c0, Vector3 c1, Vector3 c2, double det, Vector3 rhs, int index)
        {
            if (index == 0) return Det(rhs, c1, c2) / det;
            if (index == 1) return Det(c0, rhs, c2) / det;
            return Det(c0, c1, rhs) / det;
        }

        /// <summary>
        /// The flight-start looks of one RealChute part: per snapshot <c>CHUTE</c> (in order, as
        /// RealChute initializes them) the model and texture, then the case. A CHUTE past the
        /// module's canopies, or a model with no <c>PARAMETERS</c> for the canopy's index, makes
        /// RealChute throw there: that canopy and the rest get no look, nor does the case. Null
        /// when the part has no library.
        /// </summary>
        internal static RealChuteLookPlan Plan(RealChuteGhostSpec spec, RealChuteTextureLibrary lib)
        {
            if (spec == null || lib == null) return null;
            var plan = new RealChuteLookPlan
            {
                libraryName = lib.name,
                chuteType = spec.chuteType ?? string.Empty,
                caseId = spec.caseId
            };
            for (int i = 0; i < spec.chuteSelections.Count; i++)
            {
                if (i >= spec.canopies.Count)
                {
                    plan.abortedAtCanopy = i;
                    break;
                }
                RealChuteChuteSelection sel = spec.chuteSelections[i];
                var look = new RealChuteCanopyLook { index = i, chuteId = sel.chuteId, modelId = sel.modelId };
                RealChuteCanopyModel model = ResolveModel(lib, sel.modelId);
                if (model == null)
                {
                    look.modelOutcome = "no model " + sel.modelId.ToString(CultureInfo.InvariantCulture);
                }
                else if (i >= model.parameters.Count)
                {
                    look.modelOutcome = "model '" + model.name + "' has no PARAMETERS for canopy "
                        + i.ToString(CultureInfo.InvariantCulture);
                    plan.abortedAtCanopy = i;
                    plan.canopies.Add(look);
                    break;
                }
                else if (string.IsNullOrEmpty(model.parameters[i].modelURL))
                {
                    // RealChute returns before the texture too.
                    look.modelOutcome = "model '" + model.name + "' has no modelURL for canopy "
                        + i.ToString(CultureInfo.InvariantCulture);
                    look.textureOutcome = "skipped (model has no modelURL)";
                    plan.canopies.Add(look);
                    continue;
                }
                else
                {
                    look.model = model;
                    look.parameters = model.parameters[i];
                    look.modelScale = LibraryModelScale(spec.canopies[i].deployedDiameter, model);
                    look.modelOutcome = "model '" + model.name + "' url='" + look.parameters.modelURL + "'";
                }
                look.texture = ResolveCanopyTexture(lib, sel.chuteId, out look.textureOutcome);
                plan.canopies.Add(look);
            }
            if (plan.abortedAtCanopy >= 0)
                plan.caseOutcome = "skipped (RealChute's start stops at canopy "
                    + plan.abortedAtCanopy.ToString(CultureInfo.InvariantCulture) + ")";
            else
                plan.caseTexture = ResolveCase(lib, plan.chuteType, plan.caseId, out plan.caseOutcome);
            return plan;
        }

        /// <summary>The look planned for one canopy index, null when none.</summary>
        internal static RealChuteCanopyLook LookFor(RealChuteLookPlan plan, int canopyIndex)
        {
            if (plan == null) return null;
            for (int i = 0; i < plan.canopies.Count; i++)
                if (plan.canopies[i].index == canopyIndex) return plan.canopies[i];
            return null;
        }

        /// <summary>RCUtils.ParseArray: split on commas, each entry trimmed.</summary>
        internal static string[] ParseArray(string text)
        {
            if (text == null) return new string[0];
            string[] array = text.Split(',');
            for (int i = 0; i < array.Length; i++) array[i] = array[i].Trim();
            return array;
        }

        private static string Str(ConfigNode node, string key) => node.GetValue(key) ?? string.Empty;
    }

    /// <summary>
    /// Pure reproduction of the state RealChute's editor gives a part the first time it loads in
    /// the VAB (v1.4.10.1 <c>ProceduralChute.OnStart</c> editor branch, <c>LoadChutes</c>,
    /// <c>ChuteTemplate.Initialize</c> / <c>Save</c>, <c>TemplateGUI.SwitchType</c>,
    /// <c>TextureConfig</c>), so a test rig can author a craft node the way a VAB-built craft
    /// is saved. The editor fills, once per part: <c>caseId</c> (only while -1) as the index of
    /// <c>currentCase</c> among ALL the library's cases (RealChute's own <c>GetCaseIndex</c>,
    /// which flight then reads among the cases of the part's type), and per canopy
    /// <c>chuteID</c> (the canopy texture named by <c>currentCanopies</c>, else 0),
    /// <c>modelID</c> (the model named by <c>currentCanopyModels</c>, else the model one of
    /// whose PARAMETERS names the canopy's <c>parachuteName</c>, else 0) and <c>typeID</c> (the
    /// <c>currentTypes</c> entry matched ordinally against <c>MAIN</c> / <c>DROGUE</c> /
    /// <c>DRAG</c>, else 0); with no library none of these is filled. It also sets
    /// <c>originalSize</c> to the model root's scale and <c>initiated</c>, which the caller
    /// supplies and <see cref="AuthorModuleNode"/> writes.
    /// </summary>
    internal static class RealChuteEditorDefaults
    {
        internal const string ProceduralChuteModuleName = "ProceduralChute";
        internal const string ChuteNodeName = "CHUTE";

        /// <summary>
        /// Whether a test rig authors the editor state for this part: its <c>ProceduralChute</c>
        /// config declares SIZE nodes (RealChute's own case parts; a part with several sizes
        /// collapses to nothing in flight while <c>originalSize</c> is unset) or names a texture
        /// library (the stock chutes RealChute's patch converts: the VAB saves library ids for
        /// them too, so in flight RealChute swaps in the library canopy model and texture).
        /// </summary>
        internal static bool RigAuthorsEditorState(ConfigNode configProcedural)
            => configProcedural != null
               && (configProcedural.GetNodes("SIZE").Length > 0
                   || !string.IsNullOrEmpty((configProcedural.GetValue("textureLibrary") ?? string.Empty).Trim()));

        /// <summary>The editor's first state for a part whose prefab config carries
        /// <paramref name="configProcedural"/> and <paramref name="configRealChute"/>, over the
        /// part's texture library (null when RealChute found none).</summary>
        internal static RealChuteEditorState Resolve(ConfigNode configProcedural, ConfigNode configRealChute,
            RealChuteTextureLibrary lib)
        {
            var state = new RealChuteEditorState
            {
                caseId = ReadInt(configProcedural, "caseId") ?? -1,
                sizeIndex = ReadInt(configProcedural, "size") ?? 0
            };
            string[] canopyNames = RealChuteLibraryLooks.ParseArray(configProcedural?.GetValue("currentCanopies") ?? string.Empty);
            string[] modelNames = RealChuteLibraryLooks.ParseArray(configProcedural?.GetValue("currentCanopyModels") ?? string.Empty);
            string[] typeNames = RealChuteLibraryLooks.ParseArray(configProcedural?.GetValue("currentTypes") ?? "Main");
            if (lib != null && state.caseId == -1)
                state.caseId = CaseIndex(lib, configProcedural?.GetValue("currentCase") ?? string.Empty);

            ConfigNode[] canopies = configRealChute != null
                ? configRealChute.GetNodes(ParachuteProtoModuleRead.RealChuteCanopyNodeName) : new ConfigNode[0];
            for (int i = 0; i < canopies.Length; i++)
            {
                var chute = new RealChuteEditorChute();
                if (lib != null)
                {
                    chute.chuteId = Math.Max(0, CanopyIndex(lib, At(canopyNames, i)));
                    int model = ModelIndex(lib, At(modelNames, i));
                    if (model < 0)
                        model = ModelIndexByTransform(lib, canopies[i].GetValue("parachuteName") ?? "parachute");
                    chute.modelId = Math.Max(0, model);
                    chute.typeId = Math.Max(0, TypeIndex(At(typeNames, i)));
                }
                state.chutes.Add(chute);
            }
            return state;
        }

        /// <summary>
        /// Writes the editor state into a <c>ProceduralChute</c> MODULE node: <c>initiated</c>,
        /// <c>originalSize</c>, <c>size</c> / <c>lastSize</c>, <c>caseId</c> /
        /// <c>lastCaseId</c>, and one <c>CHUTE</c> per canopy (<c>chuteID</c>, <c>modelID</c>,
        /// <c>typeID</c>, <c>lastTypeID</c>; any CHUTE already there is replaced). Returns the
        /// CHUTE count.
        /// </summary>
        internal static int AuthorModuleNode(ConfigNode moduleNode, RealChuteEditorState state, Vector3 originalSize)
        {
            if (moduleNode == null || state == null) return 0;
            CultureInfo ic = CultureInfo.InvariantCulture;
            moduleNode.SetValue("initiated", "True", true);
            // Brackets, as stock saves the field.
            moduleNode.SetValue("originalSize", "(" + originalSize.x.ToString("R", ic) + ", " + originalSize.y.ToString("R", ic)
                + ", " + originalSize.z.ToString("R", ic) + ")", true);
            moduleNode.SetValue("size", state.sizeIndex.ToString(ic), true);
            moduleNode.SetValue("lastSize", state.sizeIndex.ToString(ic), true);
            moduleNode.SetValue("caseId", state.caseId.ToString(ic), true);
            moduleNode.SetValue("lastCaseId", state.caseId.ToString(ic), true);
            moduleNode.RemoveNodes(ChuteNodeName);
            for (int i = 0; i < state.chutes.Count; i++)
            {
                RealChuteEditorChute c = state.chutes[i];
                ConfigNode n = moduleNode.AddNode(ChuteNodeName);
                n.AddValue("chuteID", c.chuteId.ToString(ic));
                n.AddValue("modelID", c.modelId.ToString(ic));
                n.AddValue("typeID", c.typeId.ToString(ic));
                n.AddValue("lastTypeID", c.typeId.ToString(ic));
            }
            return state.chutes.Count;
        }

        /// <summary>One line for the log: the authored ids.</summary>
        internal static string Describe(RealChuteEditorState state)
        {
            if (state == null) return "none";
            CultureInfo ic = CultureInfo.InvariantCulture;
            var b = new System.Text.StringBuilder();
            b.Append("caseId=").Append(state.caseId.ToString(ic)).Append(" size=").Append(state.sizeIndex.ToString(ic));
            for (int i = 0; i < state.chutes.Count; i++)
            {
                RealChuteEditorChute c = state.chutes[i];
                b.Append(" chute").Append(i.ToString(ic)).Append("=(chuteID=").Append(c.chuteId.ToString(ic))
                    .Append(" modelID=").Append(c.modelId.ToString(ic)).Append(" typeID=").Append(c.typeId.ToString(ic)).Append(')');
            }
            return b.ToString();
        }

        private static int CaseIndex(RealChuteTextureLibrary lib, string name)
        {
            for (int i = 0; i < lib.cases.Count; i++)
                if (string.Equals(lib.cases[i].name, name, StringComparison.Ordinal)) return i;
            return -1;
        }

        private static int CanopyIndex(RealChuteTextureLibrary lib, string name)
        {
            for (int i = 0; i < lib.canopies.Count; i++)
                if (string.Equals(lib.canopies[i].name, name, StringComparison.Ordinal)) return i;
            return -1;
        }

        private static int ModelIndex(RealChuteTextureLibrary lib, string name)
        {
            for (int i = 0; i < lib.models.Count; i++)
                if (string.Equals(lib.models[i].name, name, StringComparison.Ordinal)) return i;
            return -1;
        }

        private static int ModelIndexByTransform(RealChuteTextureLibrary lib, string transformName)
        {
            for (int i = 0; i < lib.models.Count; i++)
            {
                List<RealChuteModelParameters> ps = lib.models[i].parameters;
                for (int p = 0; p < ps.Count; p++)
                    if (string.Equals(ps[p].transformName, transformName, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        // EnumUtils.IndexOf<ParachuteType>: an ordinal match on the enum's names.
        private static int TypeIndex(string name)
        {
            switch (name)
            {
                case "MAIN": return 0;
                case "DROGUE": return 1;
                case "DRAG": return 2;
                default: return -1;
            }
        }

        private static string At(string[] array, int i) => i >= 0 && i < array.Length ? array[i] : string.Empty;

        private static int? ReadInt(ConfigNode node, string key)
        {
            string raw = node?.GetValue(key);
            if (string.IsNullOrEmpty(raw)) return null;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v : (int?)null;
        }
    }
}
