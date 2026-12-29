using System;

namespace Parsek.Patches
{
    /// <summary>
    /// Marks a patch class <see cref="ParsekHarmony"/> applies when the first Space Center or flight
    /// is up, not at the start of the program. Harmony compiles a method it patches, which can run the
    /// static fields of the types it uses: at the start of the program a mod has no textures and no
    /// texts of its own yet, and a static constructor that throws leaves its type broken for good.
    /// For a method of another mod that uses such a type.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class PatchWhenAGameIsUpAttribute : Attribute
    {
    }
}
