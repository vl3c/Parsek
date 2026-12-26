using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Where <see cref="TrajectoryTextSidecarCodec"/> writes a trajectory: into a
    /// <c>ConfigNode</c>, or straight into the text of its readable <c>.prec.txt</c> copy. One
    /// serializer feeds both, so the copy cannot say something the node does not.
    /// </summary>
    internal abstract class TrajectoryNodeSink
    {
        internal abstract void Open(string name);
        internal abstract void Value(string name, string value);
        internal abstract void Close();

        /// <summary>A list of points, each a node named <paramref name="nodeName"/>.</summary>
        internal virtual void Points(string nodeName, List<TrajectoryPoint> points, CultureInfo ic)
        {
            for (int i = 0; i < points.Count; i++)
                Point(nodeName, points[i], ic);
        }

        /// <summary>One point as a node named <paramref name="nodeName"/>. A field added here is
        /// also compared in <see cref="TrajectoryPointTextCache.SameText"/>.</summary>
        internal void Point(string nodeName, in TrajectoryPoint pt, CultureInfo ic)
        {
            Open(nodeName);
            Value("ut", pt.ut.ToString("R", ic));
            Value("lat", pt.latitude.ToString("R", ic));
            Value("lon", pt.longitude.ToString("R", ic));
            Value("alt", pt.altitude.ToString("R", ic));
            Value("rotX", pt.rotation.x.ToString("R", ic));
            Value("rotY", pt.rotation.y.ToString("R", ic));
            Value("rotZ", pt.rotation.z.ToString("R", ic));
            Value("rotW", pt.rotation.w.ToString("R", ic));
            Value("body", pt.bodyName);
            Value("velX", pt.velocity.x.ToString("R", ic));
            Value("velY", pt.velocity.y.ToString("R", ic));
            Value("velZ", pt.velocity.z.ToString("R", ic));
            Value("funds", pt.funds.ToString("R", ic));
            Value("science", pt.science.ToString("R", ic));
            Value("rep", pt.reputation.ToString("R", ic));
            // Phase 7: emit recordedGroundClearance only when finite. Non-
            // SurfaceMobile points carry NaN and the text mirror stays terse;
            // SurfaceMobile points emit a real clearance value so a debug-time
            // `.prec.txt` mirror is sufficient to reason about Phase 7 terrain
            // correction without dropping into the binary codec.
            if (!double.IsNaN(pt.recordedGroundClearance))
            {
                Value("clearance", pt.recordedGroundClearance.ToString("R", ic));
            }
            // Phase 9: emit `flags` only when non-zero. The vast majority of
            // points carry flags=0 (regular tick samples); only structural-
            // event-aligned snapshots have a populated flag byte. Skipping
            // zero values keeps debug mirrors terse and makes flagged points
            // visible at a glance when scanning a `.prec.txt`.
            if (pt.flags != 0)
            {
                Value("flags", pt.flags.ToString(ic));
            }
            Close();
        }
    }

    internal sealed class ConfigNodeTrajectorySink : TrajectoryNodeSink
    {
        private readonly Stack<ConfigNode> parents = new Stack<ConfigNode>();
        private ConfigNode current;

        internal ConfigNodeTrajectorySink(ConfigNode target)
        {
            current = target;
        }

        internal override void Open(string name)
        {
            parents.Push(current);
            current = current.AddNode(name);
        }

        internal override void Value(string name, string value)
        {
            current.AddValue(name, value);
        }

        internal override void Close()
        {
            current = parents.Pop();
        }
    }

    internal sealed class TextTrajectorySink : TrajectoryNodeSink
    {
        private readonly ConfigNodeFileText text;
        private readonly TrajectoryPointTextCache.Entry kept;
        private int pointLists;

        /// <param name="text">Receives the text.</param>
        /// <param name="kept">The point text kept from this recording's last copy, or null to
        /// format every point.</param>
        internal TextTrajectorySink(ConfigNodeFileText text, TrajectoryPointTextCache.Entry kept)
        {
            this.text = text;
            this.kept = kept;
        }

        internal override void Open(string name) => text.OpenNode(name);

        internal override void Value(string name, string value) => text.Value(name, value);

        internal override void Close() => text.CloseNode();

        internal override void Points(string nodeName, List<TrajectoryPoint> points, CultureInfo ic)
        {
            if (kept == null || points.Count == 0)
            {
                base.Points(nodeName, points, ic);
                return;
            }
            text.AppendBytes(kept.TextOf(pointLists++, nodeName, text.Depth, points, ic));
        }
    }
}
