using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace KoreanPatch
{
    /// <summary>Remembers which place-specific entries ("@ObjectName|Text") apply to each component.</summary>
    internal static class UiScope
    {
        private sealed class Known
        {
            internal int Generation = -1;
            internal Transform Parent;
            internal Translator.Scope Scope;
        }

        private static readonly ConditionalWeakTable<Component, Known> cache = new ConditionalWeakTable<Component, Known>();

        internal static Translator.Scope Of(Component component)
        {
            if (!Translator.HasScopes) return null;

            var known = cache.GetOrCreateValue(component);
            Transform parent = component.transform.parent;
            if (known.Generation != Translator.Generation || !ReferenceEquals(known.Parent, parent))
            {
                known.Generation = Translator.Generation;
                known.Parent = parent;
                known.Scope = Translator.FindScope(Names(component.transform));
            }
            return known.Scope;
        }

        private static IEnumerable<string> Names(Transform t)
        {
            for (; t != null; t = t.parent) yield return t.name;
        }
    }
}
