using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace Parsek.Tests
{
    // RecordingOptimizer.BodyFacts.RotationPeriod exists for the Mission Profile's measured
    // orbit tier (design-mission-profile.md 4.8.1). No optimizer rule may read it: the split
    // rules of a committed version must not move with a field they never had. The gate reads
    // the compiled IL of every method of Parsek.dll (compiler-generated closures and iterators
    // included) and lists each one that loads the field or its address, so a comment, a
    // string literal or a read through a helper in another file cannot hide one. Version 4
    // carries its own body table (SplitRuleV4.Body) and never reads this field.
    public class BodyFactsRotationPeriodGateTests
    {
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        private static readonly Dictionary<short, OpCode> OpCodesByValue = BuildOpCodes();

        private static Dictionary<short, OpCode> BuildOpCodes()
        {
            var map = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.GetValue(null) is OpCode op) map[op.Value] = op;
            return map;
        }

        private static Type[] SafeTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray(); }
        }

        // True when the method's IL loads the field or its address (ldfld, ldflda).
        private static bool ReadsField(MethodBase m, FieldInfo field)
        {
            byte[] il;
            try { il = m.GetMethodBody()?.GetILAsByteArray(); }
            catch (Exception) { return false; }
            if (il == null) return false;
            Type[] typeArgs = m.DeclaringType != null && m.DeclaringType.IsGenericType
                ? m.DeclaringType.GetGenericArguments() : null;
            Type[] methodArgs = m.IsGenericMethod ? m.GetGenericArguments() : null;
            int pos = 0;
            while (pos < il.Length)
            {
                short value = il[pos++];
                if (value == 0xFE) value = (short)(0xFE00 | il[pos++]);
                if (!OpCodesByValue.TryGetValue(value, out OpCode op))
                    throw new InvalidOperationException("unknown opcode 0x" + value.ToString("X") + " in "
                        + m.DeclaringType?.FullName + "::" + m.Name);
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
                if (op == OpCodes.Ldfld || op == OpCodes.Ldflda)
                {
                    FieldInfo f = m.Module.ResolveField(token, typeArgs, methodArgs);
                    if (f == field) return true;
                }
            }
            return false;
        }

        /// <summary>Every method of Parsek.dll whose IL reads BodyFacts.RotationPeriod, as
        /// "DeclaringType::Method", sorted.</summary>
        internal static List<string> RotationPeriodReaders(out int methodsScanned)
        {
            FieldInfo field = typeof(RecordingOptimizer.BodyFacts).GetField("RotationPeriod", All);
            Assert.NotNull(field);
            Assembly asm = typeof(RecordingOptimizer).Assembly;
            var readers = new SortedSet<string>(StringComparer.Ordinal);
            methodsScanned = 0;
            foreach (Type t in SafeTypes(asm))
            {
                var methods = new List<MethodBase>();
                methods.AddRange(t.GetMethods(All));
                methods.AddRange(t.GetConstructors(All));
                foreach (MethodBase m in methods)
                {
                    methodsScanned++;
                    if (ReadsField(m, field)) readers.Add(t.FullName + "::" + m.Name);
                }
            }
            return readers.ToList();
        }

        [Fact]
        public void RotationPeriod_IsReadByNoOptimizerRule()
        {
            List<string> readers = RotationPeriodReaders(out int scanned);
            Assert.True(scanned > 10000, "scanned " + scanned + " methods");
            Assert.DoesNotContain(readers, r => r.StartsWith("Parsek.RecordingOptimizer", StringComparison.Ordinal));
            Assert.Equal(new List<string> { "Parsek.MissionPhaseAnalyzer::MeasureCoast" }, readers);
        }

        [Fact]
        public void StockTable_CarriesStockRotationPeriods()
        {
            foreach (KeyValuePair<string, double> kv in MeasuredOrbitTests.StockRotationPeriods)
            {
                RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(kv.Key);
                Assert.True(f.Known, kv.Key);
                Assert.Equal(kv.Value, f.RotationPeriod);
            }
        }

        [Fact]
        public void UnknownBody_HasNoRotationPeriod()
        {
            Assert.Equal(0.0, RecordingOptimizer.StockBodyFacts("NotABody").RotationPeriod);
            Assert.False(RecordingOptimizer.StockBodyFacts("NotABody").Known);
        }
    }
}
