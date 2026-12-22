using System;
using System.Collections.Generic;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only (mp/spike-s6, never merged). Plan: r0-spikes.md, task S6.
    //
    // A minimal reader of cfg text, so the stock TechTree.cfg can be read raw (KSP's own reader
    // would hand back what ModuleManager patched). Pure. spikes/r0/S6/s6cfg.py is its twin.

    /// <summary>One node of a parsed cfg text: its name, its values in order, its children.</summary>
    internal sealed class SpikeS6CfgNode
    {
        internal readonly string Name;
        internal readonly List<KeyValuePair<string, string>> Values = new List<KeyValuePair<string, string>>();
        internal readonly List<SpikeS6CfgNode> Nodes = new List<SpikeS6CfgNode>();

        internal SpikeS6CfgNode(string name) { Name = name ?? ""; }

        internal string GetValue(string key)
        {
            foreach (var kv in Values)
                if (string.Equals(kv.Key, key, StringComparison.Ordinal)) return kv.Value;
            return null;
        }
    }

    internal static class SpikeS6Cfg
    {
        /// <summary>
        /// Parses cfg text into a synthetic root whose children are the top-level nodes.
        /// Rules (KSP's writer): "key = value" splits at the first '='; a bare word names the
        /// next node and "{" opens it ("NAME {" on one line too); "}" closes; "//" starts a
        /// comment. An unbalanced "}" is ignored; nodes left open at the end are closed.
        /// </summary>
        internal static SpikeS6CfgNode Parse(string text)
        {
            var root = new SpikeS6CfgNode("<root>");
            var stack = new Stack<SpikeS6CfgNode>();
            stack.Push(root);
            string pendingName = null;
            if (text == null) return root;

            foreach (string rawLine in text.Split('\n'))
            {
                string line = StripComment(rawLine).Trim();
                if (line.Length == 0) continue;

                // A line may carry "NAME {", "{", "}", or several braces; walk it.
                int i = 0;
                while (i < line.Length)
                {
                    int brace = line.IndexOfAny(new[] { '{', '}' }, i);
                    string segment = (brace < 0 ? line.Substring(i) : line.Substring(i, brace - i)).Trim();
                    if (segment.Length > 0)
                    {
                        int eq = segment.IndexOf('=');
                        if (eq >= 0)
                        {
                            if (pendingName != null)
                            {
                                // A bare word followed by a value line: the word was a value-less key.
                                stack.Peek().Values.Add(new KeyValuePair<string, string>(pendingName, ""));
                                pendingName = null;
                            }
                            string key = segment.Substring(0, eq).Trim();
                            string value = segment.Substring(eq + 1).Trim();
                            stack.Peek().Values.Add(new KeyValuePair<string, string>(key, value));
                        }
                        else
                        {
                            pendingName = segment;
                        }
                    }
                    if (brace < 0) break;
                    if (line[brace] == '{')
                    {
                        var node = new SpikeS6CfgNode(pendingName ?? "");
                        pendingName = null;
                        stack.Peek().Nodes.Add(node);
                        stack.Push(node);
                    }
                    else if (stack.Count > 1)
                    {
                        stack.Pop();
                    }
                    i = brace + 1;
                }
            }
            return root;
        }

        private static string StripComment(string line)
        {
            if (line == null) return "";
            int c = line.IndexOf("//", StringComparison.Ordinal);
            return c < 0 ? line : line.Substring(0, c);
        }
    }
}
