using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace Parsek.Tests
{
    /// <summary>
    /// Walks the compiled IL of a method and of every method of the same assembly it reaches
    /// (calls, constructors, delegate targets, and every implementation of an interface or
    /// virtual method it calls), and reports each field it writes: a store to a field
    /// (<c>stfld</c>, <c>stsfld</c>) or the address of one taken (<c>ldflda</c>,
    /// <c>ldsflda</c>, the only other way IL writes a field). An address whose very next use is
    /// <c>ldfld</c> only reads (<c>box.Struct.Field</c>) and is not reported. Reads the built
    /// assembly, so a comment, a string or a renamed local cannot hide a write.
    /// </summary>
    internal static class IlFieldWriteWalk
    {
        internal struct FieldWrite
        {
            public MethodBase Method;
            public FieldInfo Field;
            public string Op;

            public override string ToString()
                => Op + " " + Field.DeclaringType?.FullName + "::" + Field.Name + " in "
                    + Method.DeclaringType?.FullName + "::" + Method.Name;
        }

        private static readonly Dictionary<short, OpCode> OpCodesByValue = BuildOpCodes();

        private static Dictionary<short, OpCode> BuildOpCodes()
        {
            var map = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.GetValue(null) is OpCode op) map[op.Value] = op;
            return map;
        }

        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>Every field write reachable from <paramref name="roots"/> inside their assembly;
        /// <paramref name="visited"/> lists the methods walked.</summary>
        internal static List<FieldWrite> Walk(IEnumerable<MethodBase> roots, out List<MethodBase> visited)
        {
            var writes = new List<FieldWrite>();
            var seen = new HashSet<MethodBase>();
            var queue = new Queue<MethodBase>();
            Assembly asm = null;
            foreach (MethodBase r in roots)
            {
                if (r == null) throw new ArgumentNullException(nameof(roots));
                asm = asm ?? r.Module.Assembly;
                if (seen.Add(r)) queue.Enqueue(r);
            }
            Type[] asmTypes = asm != null ? SafeTypes(asm) : new Type[0];
            while (queue.Count > 0)
            {
                MethodBase m = queue.Dequeue();
                foreach (MethodBase callee in Scan(m, writes))
                {
                    if (callee == null || callee.Module.Assembly != asm) continue;
                    foreach (MethodBase target in Targets(callee, asmTypes))
                        if (seen.Add(target)) queue.Enqueue(target);
                }
            }
            visited = seen.ToList();
            return writes;
        }

        private static Type[] SafeTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray(); }
        }

        // The method itself, and for an abstract, interface or virtual one every body in the
        // assembly that can run for it.
        private static IEnumerable<MethodBase> Targets(MethodBase callee, Type[] asmTypes)
        {
            if (callee is MethodInfo mi && mi.IsGenericMethod && !mi.IsGenericMethodDefinition)
                callee = mi.GetGenericMethodDefinition();
            yield return callee;
            if (!(callee is MethodInfo method) || !method.IsVirtual || method.DeclaringType == null) yield break;
            Type declaring = method.DeclaringType;
            Type[] sig = method.GetParameters().Select(p => p.ParameterType).ToArray();
            foreach (Type t in asmTypes)
            {
                if (t == declaring || t.IsInterface) continue;
                if (declaring.IsInterface)
                {
                    if (!declaring.IsAssignableFrom(t) || t.IsAbstract && t.IsInterface) continue;
                    InterfaceMapping map;
                    try { map = t.GetInterfaceMap(declaring); }
                    catch (ArgumentException) { continue; }
                    for (int i = 0; i < map.InterfaceMethods.Length; i++)
                        if (map.InterfaceMethods[i] == method && map.TargetMethods[i].DeclaringType == t)
                            yield return map.TargetMethods[i];
                }
                else if (t.IsSubclassOf(declaring))
                {
                    MethodInfo over = t.GetMethods(All).FirstOrDefault(c => c.Name == method.Name
                        && c.GetParameters().Select(p => p.ParameterType).SequenceEqual(sig));
                    if (over != null) yield return over;
                }
            }
        }

        /// <summary>Every method <paramref name="m"/> names (calls, constructors, delegate targets),
        /// in IL order. One whose assembly is not beside the tests (the toolbar mod) is left out.</summary>
        internal static IEnumerable<MethodBase> NamedMethods(MethodBase m)
            => Scan(m, new List<FieldWrite>(), skipMissingAssemblies: true);

        /// <summary>Every type <paramref name="m"/> tests for or casts to (<c>is</c>, <c>as</c>, a
        /// cast: <c>isinst</c> and <c>castclass</c>), in IL order. One whose assembly is not beside
        /// the tests is left out.</summary>
        internal static List<Type> CastTargets(MethodBase m)
        {
            var casts = new List<Type>();
            Scan(m, new List<FieldWrite>(), skipMissingAssemblies: true, casts: casts);
            return casts;
        }

        /// <summary>Every method <paramref name="m"/> names, in IL order, with the opcode of the
        /// instruction right before the call: <c>ldnull</c> there is a null last argument, the
        /// shape an omitted optional reference parameter compiles to.</summary>
        internal static IEnumerable<KeyValuePair<MethodBase, OpCode>> NamedMethodsWithLastPush(MethodBase m)
        {
            var pushes = new List<OpCode>();
            List<MethodBase> named = Scan(m, new List<FieldWrite>(), skipMissingAssemblies: true, pushes: pushes).ToList();
            return named.Select((callee, i) => new KeyValuePair<MethodBase, OpCode>(callee, pushes[i]));
        }

        // Records the method's field writes and returns every method it names.
        private static IEnumerable<MethodBase> Scan(MethodBase m, List<FieldWrite> writes,
            bool skipMissingAssemblies = false, List<OpCode> pushes = null,
            List<Type> casts = null)
        {
            OpCode previous = OpCodes.Nop;
            var named = new List<MethodBase>();
            byte[] il = m.GetMethodBody()?.GetILAsByteArray();
            if (il == null) return named;
            Type[] typeArgs = m.DeclaringType != null && m.DeclaringType.IsGenericType
                ? m.DeclaringType.GetGenericArguments() : null;
            Type[] methodArgs = m.IsGenericMethod ? m.GetGenericArguments() : null;
            int pos = 0;
            int addresses = 0; // field addresses taken by the instructions right before this one
            while (pos < il.Length)
            {
                short value = il[pos++];
                if (value == 0xFE) value = (short)(0xFE00 | il[pos++]);
                if (!OpCodesByValue.TryGetValue(value, out OpCode op))
                    throw new InvalidOperationException("unknown opcode 0x" + value.ToString("X") + " in " + m.Name);
                int token = 0;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: pos += 1; break;
                    case OperandType.InlineVar: pos += 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: pos += 8; break;
                    case OperandType.InlineSwitch:
                        int n = BitConverter.ToInt32(il, pos);
                        pos += 4 + 4 * n;
                        break;
                    default:
                        token = BitConverter.ToInt32(il, pos);
                        pos += 4;
                        break;
                }
                // A chain of addresses that ends in ldfld loaded a member of a struct field.
                if (op == OpCodes.Ldfld)
                    writes.RemoveRange(writes.Count - addresses, addresses);
                addresses = op == OpCodes.Ldflda ? addresses + 1 : op == OpCodes.Ldsflda ? 1 : 0;
                if (op.OperandType == OperandType.InlineField
                    && (op == OpCodes.Stfld || op == OpCodes.Stsfld || op == OpCodes.Ldflda || op == OpCodes.Ldsflda))
                {
                    FieldInfo f = m.Module.ResolveField(token, typeArgs, methodArgs);
                    writes.Add(new FieldWrite { Method = m, Field = f, Op = op.Name });
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    try
                    {
                        named.Add(m.Module.ResolveMethod(token, typeArgs, methodArgs));
                        pushes?.Add(previous);
                    }
                    catch (System.IO.FileNotFoundException) when (skipMissingAssemblies) { }
                }
                else if (casts != null && (op == OpCodes.Isinst || op == OpCodes.Castclass))
                {
                    try { casts.Add(m.Module.ResolveType(token, typeArgs, methodArgs)); }
                    catch (System.IO.FileNotFoundException) when (skipMissingAssemblies) { }
                }
                previous = op;
            }
            return named;
        }
    }
}
