using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The one behaviour on a scenery copy of the space center: it is drawn only near it, as stock draws
    /// the real one (decompiled KSP 1.12.5, <c>PQSCity.OnUpdateFinished</c>, <c>OnSphereInactive</c>).
    /// High above Kerbin no terrain is drawn that would hide a copy on the far side of the planet.
    ///
    /// <para>A terrain part, so the sphere calls it and it needs no update of its own. Hidden until the
    /// sphere has said how far away the view is.</para>
    /// </summary>
    internal sealed class RaceSceneryCopy : PQSMod
    {
        private const string Tag = "RaceSites";

        private float visibleRange;
        private Renderer[] renderers = new Renderer[0];
        private bool shown;

        internal int RendererCount => renderers.Length;

        internal void Setup(float range, Renderer[] drawn)
        {
            visibleRange = range;
            renderers = drawn;
            shown = true;
            Show(false);
        }

        public override void OnUpdateFinished()
            => Show(this != null && sphere != null && sphere.target != null
                && Vector3.Distance(sphere.target.transform.position, transform.position) < visibleRange);

        public override void OnSphereActive() => OnUpdateFinished();

        public override void OnSphereInactive() => Show(false);

        // A scene change resets the sphere without calling it inactive.
        public override void OnSphereReset() => Show(false);

        private void Show(bool show)
        {
            // The sphere may still hold a destroyed copy until it reads its parts again.
            if (show == shown || this == null)
                return;
            shown = show;
            foreach (Renderer r in renderers)
                if (r != null)
                    r.enabled = show;
            ParsekLog.Verbose(Tag, "Scenery copy " + (show ? "drawn: " : "hidden: ") + name);
        }
    }
}
