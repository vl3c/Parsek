using System;
using System.Reflection;

namespace Parsek
{
    /// <summary>The fields and methods of other mods' objects by name, public or not, inherited ones too:
    /// Parsek is built without those mods.</summary>
    internal static class ModMembers
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        internal static FieldInfo FieldOf(Type type, string name)
        {
            for (; type != null; type = type.BaseType)
            {
                FieldInfo f = type.GetField(name, AnyInstance);
                if (f != null) return f;
            }
            return null;
        }

        internal static object Get(object target, string field)
            => target == null ? null : FieldOf(target.GetType(), field)?.GetValue(target);

        internal static void Set(object target, string field, object value)
            => FieldOf(target.GetType(), field)?.SetValue(target, value);

        /// <summary>The most derived method of a name whose parameters take <paramref name="args"/>, public
        /// or not; an override is found on the derived type first.</summary>
        internal static MethodInfo MethodOf(Type type, string name, object[] args)
        {
            for (; type != null; type = type.BaseType)
                foreach (MethodInfo m in type.GetMethods(AnyInstance))
                {
                    if (m.Name != name) continue;
                    ParameterInfo[] p = m.GetParameters();
                    bool fits = p.Length == args.Length;
                    for (int i = 0; fits && i < p.Length; i++) fits = p[i].ParameterType.IsInstanceOfType(args[i]);
                    if (fits) return m;
                }
            return null;
        }

        internal static void Call(object target, string method, params object[] args) => Ask(target, method, args);

        /// <summary><see cref="Call"/> with the method's answer.</summary>
        internal static object Ask(object target, string method, params object[] args)
        {
            MethodInfo m = MethodOf(target.GetType(), method, args);
            if (m == null) throw new MissingMethodException(target.GetType().Name, method);
            return m.Invoke(target, args);
        }
    }
}
