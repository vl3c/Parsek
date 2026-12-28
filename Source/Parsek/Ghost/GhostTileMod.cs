using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The tiled heat shield mod's own steps, called by reflection in the order a live part runs them, on
    /// parts Parsek made for it (<see cref="GhostTileShop"/>). A member that is not there throws, and the
    /// ghost then shows its hull without tiles.
    /// </summary>
    internal sealed class GhostTileMod
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
            | BindingFlags.NonPublic;

        internal static readonly string[] ShieldMembers =
        {
            "LoadTextures", "ParseRamp", "SetupVisuals", "ConvertAblator", "RequestBuild", "ApplyChar", "GlowColor",
            "ClassicCaps", "CoverOfParent", "UsedFraction", "glowRamp", "glowFlatColor", "ramp", "finishModule",
            "ablator", "hosts", "areaLimited", "ablativeResource", "gate", "finished", "running", "activeJob", "blocked", "targets", "lastResult",
            "coveredArea", "smoothHull", "smoothHullInit", "weathering", "surfaceCache", "lastJob", "seats",
            "tileTemplate", "jointTemplate", "backTemplate", "carbonTemplate", "classicTemplate",
        };

        internal static readonly string[] HostMembers =
            { "Apply", "Go", "GlowMaterial", "GlowProperty" };

        internal static readonly string[] WeatheringMembers = { "DirectionFactor", "HeatStep", "HeatAmount" };

        private readonly Type shield;
        private readonly Type host;
        // Read while a failed build is cleared away, which must not fail in turn: checked in the constructor.
        private readonly FieldInfo activeJob;
        private readonly FieldInfo cancelled;
        private readonly FieldInfo seats;
        private readonly Dictionary<string, MemberInfo> found = new Dictionary<string, MemberInfo>();

        internal readonly Func<Vector3, Vector3, bool, float> DirectionFactor;
        internal readonly Func<float, float, float> HeatStep;
        internal readonly Func<float, float> HeatAmount;

        internal GhostTileMod(PartModule module)
        {
            for (shield = module.GetType(); shield != null && shield.Name != GhostTilePlan.ShieldModuleName;)
                shield = shield.BaseType;
            if (shield == null) throw new MissingMemberException(module.GetType().Name);
            host = shield.Assembly.GetType(GhostTilePlan.HostTypeName, true);
            Type weathering = shield.Assembly.GetType(GhostTilePlan.WeatheringTypeName, true);
            DirectionFactor = Bind<Func<Vector3, Vector3, bool, float>>(weathering, "DirectionFactor");
            HeatStep = Bind<Func<float, float, float>>(weathering, "HeatStep");
            HeatAmount = Bind<Func<float, float>>(weathering, "HeatAmount");
            foreach (string name in ShieldMembers) Member(shield, name);
            foreach (string name in HostMembers) Member(host, name);
            activeJob = Member(shield, "activeJob") as FieldInfo;
            cancelled = activeJob == null ? null : Member(activeJob.FieldType, "Cancelled") as FieldInfo;
            seats = Member(shield, "seats") as FieldInfo;
            if (activeJob == null || activeJob.IsStatic || cancelled?.FieldType != typeof(bool) || cancelled.IsStatic
                || seats == null || !seats.IsStatic)
                throw new MissingMemberException(shield.Name, "activeJob, Cancelled or seats");
        }

        private static T Bind<T>(Type type, string method) where T : class
            => Delegate.CreateDelegate(typeof(T), type, method) as T;

        // ----- member access -----

        private MemberInfo Member(Type type, string name)
        {
            string key = type.FullName + "." + name;
            if (found.TryGetValue(key, out MemberInfo member)) return member;
            member = (MemberInfo)type.GetField(name, Any) ?? type.GetProperty(name, Any) ?? (MemberInfo)type.GetMethod(name, Any);
            if (member == null) throw new MissingMemberException(type.Name, name);
            return found[key] = member;
        }

        internal object Get(object target, string name)
        {
            MemberInfo member = Member(target.GetType() == shield || target is PartModule ? shield : target.GetType(), name);
            return member is FieldInfo field ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target, null);
        }

        private T Get<T>(object target, string name) => Get(target, name) is T value ? value : default(T);

        private void Set(PartModule target, string name, object value)
            => ((FieldInfo)Member(shield, name)).SetValue(target, value);

        private object Call(PartModule target, string name, params object[] args)
            => ((MethodInfo)Member(shield, name)).Invoke(target, args);

        // ----- one shield -----

        /// <summary>OnStart without the player's window, the editor and the game events.</summary>
        internal void Start(PartModule module, PartModule finish, ConfigNode savedPart)
        {
            string name = Get(module, "ablativeResource") as string;
            PartResource ablator = module.part.Resources.Get(name);
            foreach (ConfigNode saved in savedPart.GetNodes("RESOURCE"))
            {
                if (saved.GetValue("name") != name) continue;
                if (ablator == null) ablator = module.part.AddResource(saved);
                else ablator.Load(saved);
            }
            Set(module, "ablator", ablator);
            Call(module, "ConvertAblator");
            Call(module, "LoadTextures");
            Set(module, "ramp", Call(null, "ParseRamp", Get(module, "glowRamp")));
            Set(module, "finishModule", finish);
            Call(module, "SetupVisuals");
        }

        /// <summary>Reads the hull below the shield now and leaves the tiles to the mod's own worker, which
        /// works on the numbers read here alone. False when the mod gave up (it logs why).</summary>
        internal bool Request(PartModule module)
        {
            Call(module, "RequestBuild");
            return Get<bool>(module, "running");
        }

        /// <summary>The finished work of a shield, null while the worker is at it.</summary>
        internal object TakeFinished(PartModule module)
        {
            object job;
            lock (Get(module, "gate")) job = Get(module, "finished");
            if (job == null) return null;
            Set(module, "finished", null);
            Set(module, "running", false);
            if (Get(job, "Error") is Exception error) throw new InvalidOperationException("the mod's build failed", error);
            return job;
        }

        /// <summary>Whether the player gave the shield an area; one without tiles its whole part.</summary>
        internal bool AreaLimited(PartModule module) => Get<bool>(module, "areaLimited");

        internal void Cancel(PartModule module)
        {
            object job = activeJob.GetValue(module);
            if (job != null) cancelled.SetValue(job, true);
        }

        /// <summary>Hangs the finished tiles on the pieces they lie on, as the mod does in flight.</summary>
        internal List<GhostTileModel> Lay(PartModule module, object job, bool flight, out int tiles)
        {
            object result = Get(job, "Result") ?? throw new MissingMemberException("Result");
            var bodies = (Array)Get(job, "Bodies");
            bool blocked = Get<bool>(job, "Blocked");
            bool laid = Get<bool>(job, "Attached") && Get<bool>(job, "OnSurface") && !blocked;
            var hosts = (IList)Get(module, "hosts");
            object classic = Call(module, "ClassicCaps", Call(module, "CoverOfParent"));
            int litLayer = LayerMask.NameToLayer("EVA"); // the mod's own choice, clear of stock's reentry light
            var models = new List<GhostTileModel>();
            var targets = new List<Part>();
            foreach (object pt in (Array)Get(result, "Parts"))
            {
                int owner = Get<int>(pt, "Owner");
                if (!laid || ((Vector3[])Get(pt, "Vertices")).Length == 0 || owner < 0 || owner >= bodies.Length) continue;
                object body = bodies.GetValue(owner);
                var part = Get(body, "Part") as Part;
                var piece = Get(body, "T") as Transform;
                if (part == null || piece == null) continue;
                Matrix4x4 toPiece = Get<Matrix4x4>(body, "ToDecal").inverse;

                object made = Activator.CreateInstance(host, module, part, piece,
                    flight ? litLayer : piece.gameObject.layer, GhostNotHull.TileObjectName);
                hosts.Add(made);
                ((MethodInfo)Member(host, "Apply")).Invoke(made, new[] { pt, toPiece, Get(module, "tileTemplate"),
                    Get(module, "jointTemplate"), Get(module, "backTemplate"), Get(module, "carbonTemplate"),
                    Get(module, "classicTemplate"), classic, null });
                if (!targets.Contains(part)) targets.Add(part);
                models.Add(new GhostTileModel
                {
                    model = (GameObject)Get(made, "Go"),
                    part = part,
                    piece = piece,
                    vertices = ((Vector3[])Get(pt, "Vertices")).Length,
                    binNormals = Turned(Get(pt, "BinNormals") as Vector3[], toPiece),
                    carbonNormals = Turned(Get(pt, "CarbonBinNormals") as Vector3[], toPiece),
                    glowNormals = Get(pt, "GlowNormals") is Vector3[] glow ? Turned(glow, toPiece) : null,
                });
            }
            // What the mod remembers of a build, read by the next shield on the same hull and by the soot.
            Set(module, "blocked", blocked);
            Set(module, "targets", targets.ToArray());
            Set(module, "lastResult", result);
            Set(module, "coveredArea", laid ? Convert.ToDouble(Get(result, "CoveredArea")) : 0.0);
            if (!blocked)
            {
                Set(module, "smoothHull", Get(job, "SmoothHull"));
                Set(module, "smoothHullInit", true);
            }
            tiles = laid ? Get<int>(result, "TileCount") : 0;
            return models;
        }

        private static Vector3[] Turned(Vector3[] normals, Matrix4x4 by)
        {
            var turned = new Vector3[normals == null ? 0 : normals.Length];
            for (int i = 0; i < turned.Length; i++) turned[i] = by.MultiplyVector(normals[i]).normalized;
            return turned;
        }

        /// <summary>Colours the tiles as the saved shield shows them, or (<paramref name="full"/>) as
        /// charred as the mod draws any.</summary>
        internal void Char(PartModule module, bool full)
        {
            object weathering = Get(module, "weathering");
            if (full) Set(module, "weathering", 100f);
            try { Call(module, "ApplyChar", (float)Get<double>(module, "UsedFraction")); }
            finally { if (full) Set(module, "weathering", weathering); }
        }

        internal Color[] GlowTable(PartModule module)
        {
            Vector3 hue = Get<Vector3>(module, "glowFlatColor");
            var table = new Color[GhostTilePlan.GlowSteps * 2];
            for (int i = 0; i < GhostTilePlan.GlowSteps; i++)
            {
                var glow = (Color)Call(module, "GlowColor", GhostTilePlan.KelvinOfStep(i));
                table[i] = new Color(glow.r * hue.x, glow.g * hue.y, glow.b * hue.z, 1f);
                table[GhostTilePlan.GlowSteps + i] = glow; // the carbon edges carry their hue in a picture
            }
            return table;
        }

        internal Material NewGlowMaterial() => ((MethodInfo)Member(host, "GlowMaterial")).Invoke(null, null) as Material;

        internal int GlowProperty(Material material)
            => (int)((MethodInfo)Member(host, "GlowProperty")).Invoke(null, new object[] { material });

        /// <summary>Lets go of the hull numbers a finished shield would keep, several MB on a large tank.</summary>
        internal void Forget(PartModule module)
        {
            foreach (string name in new[] { "surfaceCache", "lastJob", "activeJob", "lastResult", "finished" })
                Set(module, name, null);
            Set(module, "targets", new Part[0]);
        }

        /// <summary>The mod notes once per scene which hull a glued part sits on; Parsek's own go again.</summary>
        internal void ForgetSeats(IEnumerable<Part> parts)
        {
            if (!(seats.GetValue(null) is IDictionary known)) return;
            foreach (Part part in parts)
                if (!ReferenceEquals(part, null)) known.Remove(part);
        }
    }
}
