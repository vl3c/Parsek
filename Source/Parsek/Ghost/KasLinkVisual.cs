using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>Where an end of a KAS link is: a node of its part (forward leads out of the part), or a kerbal's back.</summary>
    internal struct KasNodePose
    {
        internal Vector3 position;
        internal Quaternion rotation;

        // The equipBoneName and equipPosAndRot of KASLinkTargetKerbal (KAS Patches/MM-Kerbals.cfg).
        private static readonly Vector3 BackOffset = new Vector3(0f, 0.049f, -0.09f);
        private static readonly Vector3 BackTurn = new Vector3(190f, 0f, 0f);

        internal Vector3 Forward => rotation * Vector3.forward;
        internal Vector3 Up => rotation * Vector3.up;

        internal static KasNodePose Of(CableEnd end, Transform part, Transform bone)
        {
            if (end.backpack)
            {
                Transform on = bone != null ? bone : part;
                return new KasNodePose { position = on.TransformPoint(BackOffset), rotation = on.rotation * Quaternion.Euler(BackTurn) };
            }
            return new KasNodePose
            {
                position = part.TransformPoint(end.pos),
                rotation = part.rotation * Quaternion.LookRotation(end.normal.sqrMagnitude > 1e-6f ? end.normal : Vector3.up),
            };
        }
    }

    /// <summary>
    /// The object that draws one replayed KAS link, built from the prefab of the part it comes from: the
    /// telescopic pipe that is in that part's model, or a straight tube with the part's connector at its
    /// far end. The part's own parked pipe or connector is hidden meanwhile, on a ghost only. The poses
    /// are those of KASRendererTelescopicPipe and KASRendererPipe (KAS 1.12).
    /// </summary>
    internal sealed class KasLinkVisual
    {
        private const string Tag = "GhostCables";
        private const string PistonPipe = "srcPartJoint";
        private const string Pivot = "PivotAxle";

        private readonly GameObject root;
        private readonly KasLinkConfig config;
        private readonly string parkedName;

        // The pipe: srcPartJoint > its pivot > srcStrutJoint and tgtStrutJoint > the pivot of the latter.
        private readonly Transform partJoint, partPivot, nearStrut, nearStrutPivot, farStrut, farStrutPivot;
        private readonly Transform[] pistons;
        private readonly Vector3 plugPosition;
        private readonly Quaternion plugRotation;

        // The tube.
        private readonly CableMesh tube;
        private readonly CableLook tubeLook;
        private readonly Transform connector, connectorPart, connectorPipe;
        private readonly Vector3[] ends = new Vector3[2];

        private Transform parkedOn, parked;

        /// <summary>Null, with one line in the log, when the part is not installed or not built as expected.</summary>
        internal static KasLinkVisual Build(string look)
        {
            string[] names = (look ?? "").Split('/');
            Part prefab = names.Length == 2 ? PartLoader.getPartInfoByName(names[0])?.partPrefab : null;
            KasLinkConfig config = prefab != null ? KasLinkConfig.Read(prefab.partInfo.partConfig, names[1]) : null;
            KasLinkVisual made = null;
            if (config != null)
            {
                made = new KasLinkVisual(prefab, config, names[1]);
                if (config.telescope && made.pistons == null)
                {
                    made.Destroy();
                    made = null;
                }
            }
            if (made == null)
                ParsekLog.Warn(Tag, $"KAS link not drawn: look={look} part={(prefab != null ? "found" : "missing")} renderer={(config != null ? "not as expected" : "missing")}");
            return made;
        }

        private KasLinkVisual(Part prefab, KasLinkConfig config, string rendererName)
        {
            this.config = config;
            root = new GameObject("Parsek_GhostKasLink");
            if (config.telescope)
            {
                parkedName = PistonPipe;
                Transform original = GhostKerbalRig.FindBelow(prefab.transform, PistonPipe);
                if (original == null) return;
                Transform plug = original.parent;
                plugPosition = prefab.transform.InverseTransformPoint(plug.position);
                plugRotation = Quaternion.Inverse(prefab.transform.rotation) * plug.rotation;
                root.transform.localScale = plug.lossyScale;
                partJoint = Copy(original);
                partPivot = partJoint.Find(Pivot);
                nearStrut = partPivot != null ? partPivot.Find("srcStrutJoint") : null;
                farStrut = partPivot != null ? partPivot.Find("tgtStrutJoint") : null;
                nearStrutPivot = nearStrut != null ? nearStrut.Find(Pivot) : null;
                farStrutPivot = farStrut != null ? farStrut.Find(Pivot) : null;
                if (nearStrutPivot == null || farStrutPivot == null) return;
                int count = 0;
                while (nearStrut.Find("piston" + count) != null) count++;
                // The last piston is on the far joint.
                Transform last = farStrut.Find("piston" + count);
                if (last == null) return;
                pistons = new Transform[count + 1];
                for (int i = 0; i < count; i++) pistons[i] = nearStrut.Find("piston" + i);
                pistons[count] = last;
                return;
            }

            parkedName = "$rendererRoot-" + rendererName + "-pipeNodeTarget";
            tube = new CableMesh("Parsek_GhostKasTube");
            tubeLook = new CableLook { rope = TubeMaterial(config), radius = config.diameter * 0.5f, bare = true };
            Transform node = GhostKerbalRig.FindBelow(prefab.transform, parkedName);
            Transform onPart = node != null ? node.Find("partAttach") : null;
            if (onPart == null || node.Find("pipeAttach") == null) return;
            root.transform.localScale = node.parent != null ? node.parent.lossyScale : Vector3.one;
            connector = Copy(node);
            connectorPart = connector.Find("partAttach");
            connectorPipe = connector.Find("pipeAttach");
        }

        private Transform Copy(Transform original)
        {
            GameObject copy = UnityEngine.Object.Instantiate(original.gameObject, root.transform, false);
            copy.name = original.name;
            foreach (Collider collider in copy.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);
            copy.SetActive(true);
            return copy.transform;
        }

        private static Material TubeMaterial(KasLinkConfig config)
        {
            var material = new Material(Shader.Find(config.shader) ?? Shader.Find("KSP/Diffuse")) { name = "ParsekKasTube", color = config.color };
            Texture2D main = GameDatabase.Instance.GetTexture(config.texture, false);
            Texture2D bump = config.normals.Length > 0 ? GameDatabase.Instance.GetTexture(config.normals, true) : null;
            if (main != null) material.mainTexture = main;
            if (bump != null)
            {
                material.EnableKeyword("_NORMALMAP");
                material.SetTexture(config.bumpSpecMap ? "_BumpSpecMap" : "_BumpMap", bump);
            }
            if (config.shininess >= 0f) material.SetFloat("_Shininess", config.shininess);
            return material;
        }

        /// <param name="sourcePart">The part the pipe or cable comes from, on a ghost or a real ship.</param>
        /// <param name="onGhost">Its parked pipe or connector may be hidden: it is a ghost's.</param>
        internal void Show(Transform sourcePart, bool onGhost, KasNodePose source, KasNodePose target)
        {
            if (root == null) return;
            if (!root.activeSelf) root.SetActive(true);
            if (config.telescope) PosePipe(sourcePart, source, target);
            else PoseTube(source, target);

            if (parkedOn == sourcePart) return;
            ShowParked();
            parkedOn = sourcePart;
            parked = onGhost ? GhostKerbalRig.FindBelow(sourcePart, parkedName) : null;
        }

        /// <summary>
        /// After the links that ended have shown theirs again: a connector handed from a kerbal to a part
        /// ends one link of a winch and begins the next at the same moment.
        /// </summary>
        internal void HideParked()
        {
            if (parked != null && parked.gameObject.activeSelf) parked.gameObject.SetActive(false);
        }

        private void PosePipe(Transform sourcePart, KasNodePose source, KasNodePose target)
        {
            root.transform.SetPositionAndRotation(sourcePart.TransformPoint(plugPosition), sourcePart.rotation * plugRotation);
            float scale = root.transform.lossyScale.x;
            float nearHandle = (nearStrut.position - nearStrutPivot.position).magnitude;
            float farHandle = (farStrut.position - farStrutPivot.position).magnitude;
            Vector3 link = target.position + target.Forward * farHandle - source.position - source.Forward * nearHandle;
            if (link.sqrMagnitude < 1e-6f) return;

            // Each joint turns about its own axis until its pivot can point along the pipe.
            partJoint.rotation = Quaternion.LookRotation(partJoint.forward, -link);
            partPivot.localRotation = Quaternion.Euler(Vector3.Angle(link, partJoint.forward), 0f, 0f);
            farStrut.localPosition = new Vector3(0f, 0f, (link.magnitude - farHandle) / scale);
            farStrut.rotation = Quaternion.LookRotation(farStrut.forward, target.Forward);
            farStrutPivot.localRotation = Quaternion.Euler(Vector3.Angle(farStrut.forward, -target.Forward), 0f, 0f);

            int last = pistons.Length - 1;
            float step = (pistons[last].position - pistons[0].position).magnitude / scale / last;
            for (int i = 1; i < last; i++)
                pistons[i].localPosition = new Vector3(0f, 0f, pistons[0].localPosition.z - step * i);
        }

        private void PoseTube(KasNodePose source, KasNodePose target)
        {
            float scale = root.transform.lossyScale.x;
            Vector3 from = source.position + source.Forward * (config.sourceOffset * scale);
            Vector3 to = target.position + target.Forward * (config.targetOffset * scale);
            if (connector != null)
            {
                // The connector's part side looks into the node.
                connector.rotation = Quaternion.LookRotation(-target.Forward, -target.Up) * Quaternion.Inverse(connectorPart.localRotation);
                connector.position += target.position - connectorPart.position;
                to = connectorPipe.position + target.Forward * (config.targetOffset * scale);
            }
            float length = (to - from).magnitude;
            if (length < 0.005f)
            {
                tube.Hide();
                return;
            }
            tubeLook.radius = config.diameter * 0.5f * scale;
            tubeLook.tilesPerMeter = config.TilesPerMeter(length);
            Vector3 origin = config.fromTarget ? to : from;
            ends[0] = Vector3.zero;
            ends[1] = config.fromTarget ? from - to : to - from;
            Vector3 along = ends[1] / length;
            tube.Show(origin, ends, 2, along, -along, config.fromTarget ? target.Up : source.Up, false, false, tubeLook);
        }

        internal void Hide()
        {
            ShowParked();
            if (root != null && root.activeSelf) root.SetActive(false);
            tube?.Hide();
        }

        internal void Destroy()
        {
            ShowParked();
            if (root != null) UnityEngine.Object.Destroy(root);
            if (tube == null) return;
            tube.Destroy();
            UnityEngine.Object.Destroy(tubeLook.rope);
        }

        private void ShowParked()
        {
            if (parked != null) parked.gameObject.SetActive(true);
            parked = parkedOn = null;
        }
    }
}
