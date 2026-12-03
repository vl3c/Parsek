using System;
using System.Collections.Generic;
using System.Reflection;

namespace Parsek
{
    /// <summary>
    /// The reflection core the render probe's mod readers share
    /// (<see cref="RenderProbeScattererReader"/>, <see cref="RenderProbeEveReader"/>): a
    /// member of a mod type is found by name on first use (fields, then readable
    /// properties, walking base types, public and private) and cached per runtime type; a
    /// member that cannot be resolved or read is reported by ONE Warn naming it, then
    /// skipped, so its value reads as unknown. Nothing here calls Unity.
    /// </summary>
    internal sealed class RenderProbeMemberReader
    {
        private const BindingFlags InstanceAll =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly string modLabel;
        private readonly Action<string> warn;
        private readonly Dictionary<string, MemberInfo> resolved = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
        private readonly HashSet<string> dead = new HashSet<string>(StringComparer.Ordinal);

        /// <param name="modLabel">The mod's name as the Warn line starts it (<c>Scatterer</c>, <c>EVE</c>).</param>
        internal RenderProbeMemberReader(string modLabel, Action<string> warn)
        {
            this.modLabel = modLabel;
            this.warn = warn;
        }

        /// <summary>
        /// The first loaded type with one of <paramref name="fullNames"/> (name order first,
        /// then assembly order), or null. Assemblies that throw are skipped.
        /// </summary>
        internal static Type FindType(IList<Assembly> assemblies, IList<string> fullNames)
        {
            if (assemblies == null || fullNames == null)
                return null;
            for (int n = 0; n < fullNames.Count; n++)
            {
                string fullName = fullNames[n];
                if (string.IsNullOrEmpty(fullName))
                    continue;
                for (int i = 0; i < assemblies.Count; i++)
                {
                    Assembly asm = assemblies[i];
                    if (asm == null)
                        continue;
                    try
                    {
                        Type t = asm.GetType(fullName, false);
                        if (t != null)
                            return t;
                    }
                    catch (Exception)
                    {
                        // A dynamic or half-loaded assembly; neither mod is one.
                    }
                }
            }
            return null;
        }

        internal bool? ReadBool(object target, string member)
        {
            object v = Read(target, member);
            if (v is bool b) return b;
            return null;
        }

        internal int? ReadInt(object target, string member)
        {
            object v = Read(target, member);
            if (v is int i) return i;
            return null;
        }

        internal float? ReadFloat(object target, string member)
        {
            object v = Read(target, member);
            if (v is float f) return f;
            if (v is double d) return (float)d;
            return null;
        }

        /// <summary>A field or property of <paramref name="target"/>; null for a null target or an unknown member.</summary>
        internal object Read(object target, string member)
        {
            TryRead(target, member, out object value);
            return value;
        }

        /// <summary>
        /// Like <see cref="Read"/>, but tells a member that holds null (true) apart from a
        /// null target or a member that is unknown or threw (false).
        /// </summary>
        internal bool TryRead(object target, string member, out object value)
        {
            value = null;
            if (target == null)
                return false;
            Type type = target.GetType();
            string key = type.Name + "." + member;
            MemberInfo info = Resolve(type, key, member, false);
            if (info == null)
                return false;
            try
            {
                if (info is FieldInfo f)
                    value = f.GetValue(target);
                else
                    value = ((PropertyInfo)info).GetValue(target, null);
                return true;
            }
            catch (Exception ex)
            {
                MarkDead(key, "read threw " + ex.GetType().Name);
                return false;
            }
        }

        /// <summary>A parameterless instance method of <paramref name="target"/>; null on any failure.</summary>
        internal object Call(object target, string method)
        {
            if (target == null)
                return null;
            Type type = target.GetType();
            string key = type.Name + "." + method + "()";
            var info = Resolve(type, key, method, true) as MethodInfo;
            if (info == null)
                return null;
            try
            {
                return info.Invoke(target, null);
            }
            catch (Exception ex)
            {
                MarkDead(key, "call threw " + ex.GetType().Name);
                return null;
            }
        }

        /// <summary>Writes the one Warn for a member the caller resolved itself (a static property).</summary>
        internal void WarnMember(string member, string why)
        {
            if (warn != null)
                warn(modLabel + " member " + member + ": " + why + "; skipped");
        }

        private MemberInfo Resolve(Type type, string key, string member, bool method)
        {
            if (dead.Contains(key))
                return null;
            if (resolved.TryGetValue(key, out MemberInfo cached))
                return cached;
            MemberInfo found = null;
            for (Type t = type; t != null && found == null; t = t.BaseType)
            {
                try
                {
                    if (method)
                    {
                        found = t.GetMethod(member, InstanceAll | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    }
                    else
                    {
                        found = t.GetField(member, InstanceAll | BindingFlags.DeclaredOnly);
                        if (found == null)
                        {
                            PropertyInfo p = t.GetProperty(member, InstanceAll | BindingFlags.DeclaredOnly);
                            if (p != null && p.GetIndexParameters().Length == 0 && p.CanRead)
                                found = p;
                        }
                    }
                }
                catch (Exception)
                {
                    found = null;
                }
            }
            if (found == null)
            {
                MarkDead(key, method ? "method not found" : "field or property not found");
                return null;
            }
            resolved[key] = found;
            return found;
        }

        private void MarkDead(string key, string why)
        {
            resolved.Remove(key);
            if (dead.Add(key))
                WarnMember(key, why);
        }
    }
}
