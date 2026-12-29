using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A body of parts of a ghost whose joints alone no longer say where it stands: an arm that
    /// changed the end it hangs by (<see cref="DockedEndSwitch"/>), or what such an arm put down.
    /// Inside it everything keeps the poses the joints give; the whole body is moved so that
    /// <see cref="partPid"/> stands on <see cref="onPid"/> as recorded.
    /// </summary>
    internal sealed class GhostDockedPiece
    {
        internal HashSet<uint> partPids;
        /// <summary>The piece <see cref="onPid"/> is in; -1 for the ship itself, which never moves.</summary>
        internal int onPiece = -1;
        internal uint partPid;
        internal uint onPid;
        /// <summary>The part's pose in the frame of the part it stands on.</summary>
        internal Vector3 relPos;
        internal Quaternion relRot = Quaternion.identity;
        /// <summary>From where the joints put the piece to where it stands (container frame).</summary>
        internal Vector3 movePos;
        internal Quaternion moveRot = Quaternion.identity;

        // The ghost's objects, all direct children of the part container; the poses the joints gave them.
        internal Transform part;
        internal Transform on;
        internal List<Transform> members;
        internal Vector3[] jointPos;
        internal Quaternion[] jointRot;
    }

    /// <summary>
    /// The walked arms of one ghost: which links of its snapshot's part tree let go, which new ones
    /// hold now, and the pieces that follow from the two. Derived from the whole of both after every
    /// switch, so a second walk with fewer or more parts than the first needs nothing of its own.
    /// </summary>
    internal sealed class GhostDockedArms
    {
        /// <summary>Links of the snapshot's part tree that let go (<see cref="GhostPlaybackLogic.LinkKey"/>).</summary>
        internal readonly List<ulong> released = new List<ulong>();
        /// <summary>The recorded links that hold now.</summary>
        internal readonly List<DockedEndSwitch> links = new List<DockedEndSwitch>();
        /// <summary>From the ship outwards: a piece comes after the one it stands on.</summary>
        internal List<GhostDockedPiece> pieces = new List<GhostDockedPiece>();
        /// <summary>The parts stand where the pieces put them, not where the joints do.</summary>
        internal bool placed;
    }

    // An arm that hangs by its other end (DockedEndSwitch). The ghost keeps the part tree of its
    // snapshot: the joints go on moving the parts below them, and every body of parts that hangs by
    // another link than the snapshot's is then moved as one so that this link is as recorded. That is
    // the pose the game has, because turning the tree round changes no joint's value.
    //
    // The joints read and write part poses, so before the first joint write of a frame every part goes
    // back to its joint pose (LiftDockedArms), and after the last one the pieces are placed again
    // (PlaceDockedArms). Both cost nothing while no joint moves.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>The walk starts over: every arm hangs as in the snapshot until its event.</summary>
        internal static void RestartDockedArms(GhostPlaybackState state)
        {
            if (state == null) return;
            if (state.snapshotPartTree != null)
            {
                state.partTree = state.snapshotPartTree;
                state.snapshotPartTree = null;
            }
            LiftDockedArms(state);
            state.dockedArms = null;
        }

        internal static GhostPartEventOutcome ApplyDockedEndSwitchEvent(GhostPlaybackState state, PartEvent evt)
        {
            if (state?.ghost == null) return GhostPartEventOutcome.NoFamilyState;
            if (!DockedEndSwitch.TryParse(evt, out DockedEndSwitch s))
            {
                ParsekLog.VerboseRateLimited("GhostVisual", $"docked-end-unreadable-{evt.partPersistentId}",
                    $"Docked end switch unreadable: pid={evt.partPersistentId} details='{evt.partName ?? "(null)"}'");
                return GhostPartEventOutcome.NoResolvedVisual;
            }
            Dictionary<uint, List<uint>> rehung = RehangArm(state.partTree, s.ReleasedPid, s.HoldingPid, s.OnPid);
            if (rehung == null)
            {
                // A snapshot taken after the switch already hangs the arm by this end.
                ParsekLog.VerboseRateLimited("GhostVisual", $"docked-end-not-below-{s.HoldingPid}",
                    $"Docked end switch not drawn: holding pid={s.HoldingPid} is not below released " +
                    $"pid={s.ReleasedPid} in the ghost's part tree");
                return GhostPartEventOutcome.NoInfoForPart;
            }
            return ApplyDockedEndSwitchCore(state, s, rehung, evt.ut);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GhostPartEventOutcome ApplyDockedEndSwitchCore(
            GhostPlaybackState state, DockedEndSwitch s, Dictionary<uint, List<uint>> rehung, double eventUT)
        {
            LiftDockedArms(state);
            if (state.dockedArms == null) state.dockedArms = new GhostDockedArms();
            GhostDockedArms arms = state.dockedArms;
            SwitchLinks(arms, state.partTree, s);
            // What comes off with a part from here on goes by the arm's new end too.
            if (state.snapshotPartTree == null) state.snapshotPartTree = state.partTree;
            state.partTree = rehung;
            arms.pieces = BuildDockedPieces(state.snapshotPartTree, arms.released, arms.links);
            int undrawn = BindDockedPieces(state, arms.pieces);
            ParsekLog.Verbose("GhostVisual", string.Format(CultureInfo.InvariantCulture,
                "Docked end switched: holding pid={0} on pid={1} released pid={2} pieces={3} undrawnPieces={4} " +
                "parts={5} ut={6:F2} (vessel='{7}')", s.HoldingPid, s.OnPid, s.ReleasedPid, arms.pieces.Count,
                undrawn, CollectSubtree(rehung, s.HoldingPid).Count, eventUT, state.vesselName ?? "unknown"));
            return undrawn == 0 ? GhostPartEventOutcome.Applied : GhostPartEventOutcome.NoResolvedVisual;
        }

        /// <summary>A link between two parts, whichever of them is the parent.</summary>
        internal static ulong LinkKey(uint a, uint b)
            => a < b ? ((ulong)a << 32) | b : ((ulong)b << 32) | a;

        /// <summary>
        /// Books a switch: the link by which the released part hung in <paramref name="tree"/> (the
        /// part tree until now) lets go, the recorded one holds. Pure.
        /// </summary>
        internal static void SwitchLinks(GhostDockedArms arms, Dictionary<uint, List<uint>> tree, DockedEndSwitch s)
        {
            foreach (KeyValuePair<uint, List<uint>> kv in tree)
            {
                if (!kv.Value.Contains(s.ReleasedPid)) continue;
                ulong key = LinkKey(kv.Key, s.ReleasedPid);
                if (arms.links.RemoveAll(l => LinkKey(l.HoldingPid, l.OnPid) == key) == 0) arms.released.Add(key);
                break;
            }
            arms.links.Add(s);
        }

        /// <summary>
        /// The bodies of parts that stand on a recorded link, from the ship outwards: the snapshot's
        /// part tree without the released links falls into bodies, and the recorded links join them
        /// again. A link is followed either way round: an arm that turned round also turned the link
        /// by which it holds what it carries. Pure.
        /// </summary>
        internal static List<GhostDockedPiece> BuildDockedPieces(
            Dictionary<uint, List<uint>> snapshotTree, List<ulong> released, List<DockedEndSwitch> links)
        {
            var pieces = new List<GhostDockedPiece>();
            if (snapshotTree == null) return pieces;
            var joined = new Dictionary<uint, List<uint>>();
            var children = new HashSet<uint>();
            foreach (KeyValuePair<uint, List<uint>> kv in snapshotTree)
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    children.Add(kv.Value[i]);
                    if (released.Contains(LinkKey(kv.Key, kv.Value[i]))) continue;
                    AddChild(joined, kv.Key, kv.Value[i]);
                    AddChild(joined, kv.Value[i], kv.Key);
                }

            // The ship is what still hangs together with a root of the snapshot.
            var bodies = new List<HashSet<uint>> { new HashSet<uint>() };
            foreach (uint pid in snapshotTree.Keys)
                if (!children.Contains(pid)) bodies[0].UnionWith(CollectSubtree(joined, pid));
            var open = new List<DockedEndSwitch>(links);
            for (int b = 0; b < bodies.Count; b++)
                for (int i = 0; i < open.Count; i++)
                {
                    DockedEndSwitch link = open[i];
                    bool asRecorded = bodies[b].Contains(link.OnPid);
                    if (!asRecorded && !bodies[b].Contains(link.HoldingPid)) continue;
                    open.RemoveAt(i--);
                    var piece = new GhostDockedPiece
                    {
                        onPiece = b - 1,
                        partPid = asRecorded ? link.HoldingPid : link.OnPid,
                        onPid = asRecorded ? link.OnPid : link.HoldingPid,
                        relPos = link.Pos,
                        relRot = link.Rot,
                    };
                    if (bodies.Exists(body => body.Contains(piece.partPid))) continue;
                    if (!asRecorded)
                    {
                        piece.relRot = UnitQuaternionInverse(link.Rot);
                        piece.relPos = -(piece.relRot * link.Pos);
                    }
                    piece.partPids = CollectSubtree(joined, piece.partPid);
                    bodies.Add(piece.partPids);
                    pieces.Add(piece);
                }
            return pieces;
        }

        /// <summary>A part and everything below it in a parent -> children map. Pure.</summary>
        internal static HashSet<uint> CollectSubtree(Dictionary<uint, List<uint>> tree, uint topPid)
        {
            var found = new HashSet<uint>();
            var open = new Stack<uint>();
            open.Push(topPid);
            while (open.Count > 0)
            {
                uint pid = open.Pop();
                if (!found.Add(pid) || tree == null || !tree.TryGetValue(pid, out List<uint> children)) continue;
                for (int i = 0; i < children.Count; i++) open.Push(children[i]);
            }
            return found;
        }

        /// <summary>
        /// The parent -> children map after an arm let go by <paramref name="releasedPid"/>, its top
        /// until now, and hangs by <paramref name="holdingPid"/> on <paramref name="onPid"/>: the
        /// links between the two turned round. A new map (the given one is the snapshot's), or null
        /// when the holding part is not below the released one or the held part is. Pure.
        /// </summary>
        internal static Dictionary<uint, List<uint>> RehangArm(
            Dictionary<uint, List<uint>> tree, uint releasedPid, uint holdingPid, uint onPid)
        {
            if (tree == null || onPid == holdingPid) return null;
            var parentOf = new Dictionary<uint, uint>();
            var rehung = new Dictionary<uint, List<uint>>(tree.Count);
            foreach (KeyValuePair<uint, List<uint>> kv in tree)
            {
                rehung[kv.Key] = new List<uint>(kv.Value);
                for (int i = 0; i < kv.Value.Count; i++) parentOf[kv.Value[i]] = kv.Key;
            }
            for (uint pid = onPid; ; pid = parentOf[pid])
            {
                if (pid == releasedPid) return null;
                if (!parentOf.ContainsKey(pid)) break;
            }

            var path = new List<uint> { holdingPid };
            while (path[path.Count - 1] != releasedPid)
            {
                if (!parentOf.TryGetValue(path[path.Count - 1], out uint parent)) return null;
                path.Add(parent);
            }
            if (parentOf.TryGetValue(releasedPid, out uint oldParent)) rehung[oldParent].Remove(releasedPid);
            for (int i = 0; i + 1 < path.Count; i++)
            {
                rehung[path[i + 1]].Remove(path[i]);
                AddChild(rehung, path[i], path[i + 1]);
            }
            AddChild(rehung, onPid, holdingPid);
            return rehung;
        }

        private static void AddChild(Dictionary<uint, List<uint>> tree, uint parent, uint child)
        {
            if (!tree.TryGetValue(parent, out List<uint> children)) tree[parent] = children = new List<uint>();
            children.Add(child);
        }

        /// <summary>Finds the pieces' objects. Returns how many pieces cannot be placed.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int BindDockedPieces(GhostPlaybackState state, List<GhostDockedPiece> pieces)
        {
            Transform container = GhostVisualBuilder.GetGhostPartContainer(state.ghost.transform);
            int undrawn = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                GhostDockedPiece piece = pieces[i];
                piece.members = new List<Transform>();
                foreach (uint pid in piece.partPids)
                {
                    Transform member = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
                    if (member != null && member.parent == container) piece.members.Add(member);
                }
                piece.jointPos = new Vector3[piece.members.Count];
                piece.jointRot = new Quaternion[piece.members.Count];
                piece.part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, piece.partPid);
                piece.on = GhostVisualBuilder.FindGhostPartTransform(state.ghost, piece.onPid);
                if (piece.part != null && piece.on != null
                    && piece.part.parent == container && piece.on.parent == container) continue;
                undrawn++;
                ParsekLog.VerboseRateLimited("GhostVisual", $"docked-end-no-visual-{piece.partPid}",
                    $"Docked piece not placed: part pid={piece.partPid} drawn={piece.part != null} " +
                    $"on pid={piece.onPid} drawn={piece.on != null}");
                piece.part = null;
            }
            return undrawn;
        }

        /// <summary>
        /// Puts every part of the walked arms back where the joints left it. Called before anything
        /// that poses a joint, whose reads and writes are in those poses.
        /// </summary>
        internal static void LiftDockedArms(GhostPlaybackState state)
        {
            if (state?.dockedArms == null || !state.dockedArms.placed) return;
            LiftDockedArmsCore(state.dockedArms);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LiftDockedArmsCore(GhostDockedArms arms)
        {
            arms.placed = false;
            foreach (GhostDockedPiece piece in arms.pieces)
                for (int i = 0; i < piece.members.Count; i++)
                {
                    Transform t = piece.members[i];
                    if (t == null) continue;
                    t.localPosition = piece.jointPos[i];
                    t.localRotation = piece.jointRot[i];
                }
        }

        /// <summary>Puts every walked arm on the end that holds it. Called after the last joint write.</summary>
        internal static void PlaceDockedArms(GhostPlaybackState state)
        {
            if (state?.dockedArms == null || state.dockedArms.placed) return;
            PlaceDockedArmsCore(state.dockedArms);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlaceDockedArmsCore(GhostDockedArms arms)
        {
            // Every pose is read before the first one is written: a piece is worked out from joint poses.
            for (int p = 0; p < arms.pieces.Count; p++)
            {
                GhostDockedPiece piece = arms.pieces[p];
                for (int i = 0; i < piece.members.Count; i++)
                {
                    Transform t = piece.members[i];
                    if (t == null) continue;
                    piece.jointPos[i] = t.localPosition;
                    piece.jointRot[i] = t.localRotation;
                }
                if (piece.part != null && piece.on != null)
                    MoveDockedPiece(arms.pieces, piece, piece.on.localPosition, piece.on.localRotation,
                        piece.part.localPosition, piece.part.localRotation);
            }
            foreach (GhostDockedPiece piece in arms.pieces)
                for (int i = 0; i < piece.members.Count; i++)
                {
                    Transform t = piece.members[i];
                    if (t == null) continue;
                    t.localPosition = piece.moveRot * piece.jointPos[i] + piece.movePos;
                    t.localRotation = piece.moveRot * piece.jointRot[i];
                }
            arms.placed = true;
        }

        /// <summary>
        /// Works out a piece's move from the joint poses of its part and of the one it stands on; the
        /// piece that one is in has been moved already. Pure.
        /// </summary>
        internal static void MoveDockedPiece(List<GhostDockedPiece> pieces, GhostDockedPiece piece,
            Vector3 onPos, Quaternion onRot, Vector3 partPos, Quaternion partRot)
        {
            if (piece.onPiece >= 0)
            {
                GhostDockedPiece under = pieces[piece.onPiece];
                onPos = under.moveRot * onPos + under.movePos;
                onRot = under.moveRot * onRot;
            }
            ComputeDockedArmMove(onPos, onRot, piece.relPos, piece.relRot, partPos, partRot,
                out piece.movePos, out piece.moveRot);
        }

        /// <summary>
        /// The rigid move (container frame) that takes the holding part from where it stands to its
        /// recorded pose on the part it holds. Pure.
        /// </summary>
        internal static void ComputeDockedArmMove(
            Vector3 onPos, Quaternion onRot, Vector3 relPos, Quaternion relRot,
            Vector3 holdingPos, Quaternion holdingRot, out Vector3 movePos, out Quaternion moveRot)
        {
            moveRot = Normalized(onRot * relRot * UnitQuaternionInverse(holdingRot));
            movePos = onPos + onRot * relPos - moveRot * holdingPos;
        }

        private static Quaternion Normalized(Quaternion q)
        {
            float norm = (float)System.Math.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return norm > 1e-6f ? new Quaternion(q.x / norm, q.y / norm, q.z / norm, q.w / norm) : Quaternion.identity;
        }
    }
}
