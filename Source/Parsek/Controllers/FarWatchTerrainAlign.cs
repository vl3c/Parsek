using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Turns the kept ground of a body back to the body (todo FAR-WATCH-HANDBACK-GROUND-TILTED,
    /// design-far-watch.md 7.2 step 6): the ground tiles a landed ship stands on must have the
    /// body's own rotation when the ship is released.
    /// <para>Stock (decompiled KSP 1.12.5): <c>PQ.SetupQuad</c> parents a quad of the deepest
    /// level, the one with the collider under a ship, to <c>PQS.LocalSpacePQStorage</c>, outside
    /// the body, so it keeps the world rotation it was made with. While the frame is inertial
    /// <c>CelestialBody.CBUpdate</c> turns the body's transform with its spin; the quad does not
    /// follow. <c>PQ.PreciseUpdateSubQuadsPosition</c>, stock's correction after an origin shift,
    /// writes the position only. A stock flight never meets this: the quads near the surface are
    /// made and dropped as the ship climbs and lands. The far watch jumps from the ground to a
    /// ghost's orbit and back, and <c>PQSMod_CelestialBodyTransform.OnPreUpdate</c> only
    /// deactivates the sphere of a body that stays the main body, so the quads are kept: after
    /// 220 s over the Mun they were tilted by 0.57 deg, 1.7 m at a ship 170 m from the quad's
    /// centre.</para>
    /// <para>In the rotating frame the body's transform stands still, so one pass after each
    /// return to it is enough; quads made there are right from the start.</para>
    /// </summary>
    internal sealed class FarWatchTerrainAlign
    {
        private const string Tag = "FarWatch";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>A smaller tilt is float noise of the stored rotations: under 2 mm at 1 km from the quad's centre.</summary>
        internal const double TiltToleranceDegrees = 1e-4;

        private static readonly FieldInfo quadListField =
            typeof(PQS).GetField("LocalSpacePQList", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo preciseUpdate =
            typeof(PQS).GetMethod("PreciseUpdateQuadsPosition", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, Type.EmptyTypes, null);

        // The sphere of the last pass and its world rotation then; null = the next tick in a rotating frame makes a pass.
        private PQS alignedSphere;
        private Quaternion alignedRotation;

        /// <summary>The last pass read every kept quad and left none tilted. False before the first one.</summary>
        internal bool Checked { get; private set; }
        /// <summary>The last pass could not do that (a stock member missing, or it threw).</summary>
        internal bool Failed { get; private set; }

        /// <summary>
        /// Pure: the angle between two unit rotations. From the chord, not the dot product, which
        /// in single precision cannot tell angles under about 0.03 deg from zero.
        /// </summary>
        internal static double TiltDegrees(double ax, double ay, double az, double aw,
            double bx, double by, double bz, double bw)
        {
            double minus = Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by) + (az - bz) * (az - bz) + (aw - bw) * (aw - bw));
            double plus = Math.Sqrt((ax + bx) * (ax + bx) + (ay + by) * (ay + by) + (az + bz) * (az + bz) + (aw + bw) * (aw + bw));
            double half = Math.Min(minus, plus) * 0.5;
            return 4.0 * Math.Asin(Math.Min(1.0, half)) * 180.0 / Math.PI;
        }

        /// <summary>
        /// Pure: whether this tick makes a pass over the quads: only with the body's frame
        /// rotating (else the body turns on and the pass is stale next tick) and a living sphere
        /// that is not the one of the last pass, or has turned since.
        /// </summary>
        internal static bool ShouldPass(bool frameRotating, bool sphereAlive, bool sameSphere, double turnedDegrees)
        {
            return frameRotating && sphereAlive && (!sameSphere || !(turnedDegrees <= TiltToleranceDegrees));
        }

        /// <summary>Pure: whether a quad with this tilt is turned.</summary>
        internal static bool ShouldTurnQuad(double tiltDegrees)
        {
            return tiltDegrees > TiltToleranceDegrees;
        }

        internal static string FormatPass(string sphere, int quads, int turned, double maxTiltDegrees, bool positioned)
        {
            return string.Format(ic,
                "kept ground turned back to the body sphere={0} quads={1} turned={2} maxTiltDeg={3:F4} positioned={4}",
                sphere ?? "(none)", quads, turned, maxTiltDegrees, positioned);
        }

        /// <summary>Forgets the last pass, so the next tick in a rotating frame makes one.</summary>
        internal void Clear()
        {
            alignedSphere = null;
            Checked = Failed = false;
        }

        /// <summary>Once per physics tick; true when quads were turned (their colliders need a physics step to follow).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool Tick()
        {
            CelestialBody body = FlightGlobals.currentMainBody;
            PQS sphere = body != null ? body.pqsController : null;
            if (sphere == null)
                return false;
            if (!body.inverseRotation)
            {
                Clear();
                return false;
            }
            Quaternion now = sphere.transform.rotation;
            bool same = ReferenceEquals(sphere, alignedSphere);
            if (!ShouldPass(true, sphere.isAlive, same, same ? Tilt(now, alignedRotation) : 0.0))
                return false;
            alignedSphere = sphere;
            alignedRotation = now;
            Failed = false;
            bool turned = PassGuarded(sphere, now);
            // The ocean is a sphere of its own under the body's, with the same kept quads.
            PQS[] children = sphere.ChildSpheres;
            for (int i = 0; children != null && i < children.Length; i++)
                if (children[i] != null && children[i].isAlive)
                    turned |= PassGuarded(children[i], children[i].transform.rotation);
            Checked = !Failed;
            return turned;
        }

        private bool PassGuarded(PQS sphere, Quaternion rotation)
        {
            try
            {
                return Pass(sphere, rotation);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "kept ground pass threw sphere=" + sphere.name + " " + ex.GetType().Name + ": " + ex.Message);
                Failed = true;
                // Some quads may have been turned already.
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool Pass(PQS sphere, Quaternion rotation)
        {
            var quads = quadListField != null ? quadListField.GetValue(sphere) as List<PQ> : null;
            if (quads == null)
            {
                ParsekLog.Warn(Tag, "kept ground not checked: stock's quad list was not found sphere=" + sphere.name);
                Failed = true;
                return false;
            }
            int seen = 0, turned = 0;
            double maxTilt = 0.0;
            for (int i = 0; i < quads.Count; i++)
            {
                PQ q = quads[i];
                if (q == null || q.quadTransform == null)
                    continue;
                seen++;
                double tilt = Tilt(q.quadTransform.rotation, rotation);
                if (!ShouldTurnQuad(tilt))
                    continue;
                maxTilt = Math.Max(maxTilt, tilt);
                q.quadTransform.rotation = rotation;
                turned++;
            }
            if (turned == 0)
            {
                ParsekLog.Verbose(Tag, string.Format(ic, "kept ground checked sphere={0} quads={1}: none tilted", sphere.name, seen));
                return false;
            }
            // Stock's own position correction, which also refreshes the quads' private precise position.
            if (preciseUpdate != null)
                preciseUpdate.Invoke(sphere, null);
            else
                Failed = true;
            ParsekLog.Info(Tag, FormatPass(sphere.name, seen, turned, maxTilt, preciseUpdate != null));
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double Tilt(Quaternion a, Quaternion b)
        {
            return TiltDegrees(a.x, a.y, a.z, a.w, b.x, b.y, b.z, b.w);
        }
    }
}
