using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;

namespace ITVComponents.Scripting.CScript.Core.Native.Direct
{
    /// <summary>
    /// Provides runtime types for the anonymous types of directly translated scripts
    /// </summary>
    /// <remarks>
    /// <para>
    /// An anonymous type is declared by the script itself; without compiling the script there is no such type. This
    /// class builds one per shape (property names and types, in declaration order), behaving like the one the C#
    /// compiler builds: a constructor taking the values in order, read-only properties, equality and hash code over
    /// the values, and <c>ToString</c> as <c>{ A = 1, B = x }</c>. It is named and marked like a compiler-generated
    /// anonymous type, so LINQ providers that look for those (Entity Framework does) treat it the same.
    /// </para>
    /// <para>
    /// Each type lives in its own collectible assembly. At most <see cref="Capacity"/> shapes are kept; a shape that
    /// leaves the cache is collected once nothing uses it any more (no object, no expression tree, no query cache of a
    /// LINQ provider). Scripts using that shape again get a new type.
    /// </para>
    /// </remarks>
    public static class AnonymousTypes
    {
        private static readonly ConcurrentDictionary<string, Entry> Types = new(StringComparer.Ordinal);
        private static readonly object CreateLock = new();
        private static long clock;
        private static int counter;

        /// <summary>
        /// Gets or sets how many shapes are kept at most
        /// </summary>
        public static int Capacity { get; set; } = 512;

        /// <summary>
        /// Gets the number of shapes currently kept
        /// </summary>
        public static int Count => Types.Count;

        /// <summary>
        /// Gets the anonymous type of a shape
        /// </summary>
        /// <param name="properties">the names and types of the properties, in declaration order</param>
        /// <returns>the type</returns>
        public static Type Get(IReadOnlyList<(string Name, Type Type)> properties)
        {
            string key = string.Join("|", properties.Select(p => $"{p.Name}:{p.Type.AssemblyQualifiedName}"));
            if (Types.TryGetValue(key, out var entry))
            {
                Interlocked.Exchange(ref entry.LastUse, Interlocked.Increment(ref clock));
                return entry.Type;
            }

            lock (CreateLock)
            {
                if (!Types.TryGetValue(key, out entry))
                {
                    entry = new Entry { Type = Build(properties), LastUse = Interlocked.Increment(ref clock) };
                    Types[key] = entry;
                    Trim();
                }
            }

            return entry.Type;
        }

        private static void Trim()
        {
            int excess = Types.Count - Math.Max(1, Capacity);
            if (excess <= 0)
            {
                return;
            }

            foreach (var oldest in Types.OrderBy(e => Interlocked.Read(ref e.Value.LastUse)).Take(excess).Select(e => e.Key).ToArray())
            {
                Types.TryRemove(oldest, out _);
            }
        }

        private static Type Build(IReadOnlyList<(string Name, Type Type)> properties)
        {
            int number = Interlocked.Increment(ref counter);
            var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName($"ITVComponents.DirectScripts.AnonymousType{number}"), AssemblyBuilderAccess.RunAndCollect);
            var module = assembly.DefineDynamicModule("AnonymousTypes");
            var type = module.DefineType($"<>f__AnonymousType{number}", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class | TypeAttributes.BeforeFieldInit, typeof(object));
            type.SetCustomAttribute(new CustomAttributeBuilder(typeof(CompilerGeneratedAttribute).GetConstructor(Type.EmptyTypes), Array.Empty<object>()));

            var fields = properties.Select(p => type.DefineField($"<{p.Name}>i__Field", p.Type, FieldAttributes.Private | FieldAttributes.InitOnly)).ToArray();

            // constructor
            var constructor = type.DefineConstructor(MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
                CallingConventions.Standard, properties.Select(p => p.Type).ToArray());
            for (int i = 0; i < properties.Count; i++)
            {
                constructor.DefineParameter(i + 1, ParameterAttributes.None, properties[i].Name);
            }

            var il = constructor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
            for (int i = 0; i < fields.Length; i++)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg, i + 1);
                il.Emit(OpCodes.Stfld, fields[i]);
            }

            il.Emit(OpCodes.Ret);

            // read-only properties
            for (int i = 0; i < properties.Count; i++)
            {
                var getter = type.DefineMethod($"get_{properties[i].Name}", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName, properties[i].Type, Type.EmptyTypes);
                il = getter.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fields[i]);
                il.Emit(OpCodes.Ret);
                var property = type.DefineProperty(properties[i].Name, PropertyAttributes.None, properties[i].Type, Type.EmptyTypes);
                property.SetGetMethod(getter);
            }

            // Equals: same type and all values equal
            var equals = type.DefineMethod(nameof(Equals), MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual, typeof(bool), new[] { typeof(object) });
            il = equals.GetILGenerator();
            var other = il.DeclareLocal(type);
            var notEqual = il.DefineLabel();
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Isinst, type);
            il.Emit(OpCodes.Stloc, other);
            il.Emit(OpCodes.Ldloc, other);
            il.Emit(OpCodes.Brfalse, notEqual);
            for (int i = 0; i < fields.Length; i++)
            {
                var comparer = typeof(EqualityComparer<>).MakeGenericType(properties[i].Type);
                il.Emit(OpCodes.Call, comparer.GetProperty(nameof(EqualityComparer<object>.Default)).GetMethod);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fields[i]);
                il.Emit(OpCodes.Ldloc, other);
                il.Emit(OpCodes.Ldfld, fields[i]);
                il.Emit(OpCodes.Callvirt, comparer.GetMethod(nameof(EqualityComparer<object>.Equals), new[] { properties[i].Type, properties[i].Type }));
                il.Emit(OpCodes.Brfalse, notEqual);
            }

            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(notEqual);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);

            // GetHashCode over all values, combined like the C# compiler does
            var hash = type.DefineMethod(nameof(GetHashCode), MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual, typeof(int), Type.EmptyTypes);
            il = hash.GetILGenerator();
            il.Emit(OpCodes.Ldc_I4, unchecked((int)0x6F3E7B19 ^ properties.Count));
            for (int i = 0; i < fields.Length; i++)
            {
                var comparer = typeof(EqualityComparer<>).MakeGenericType(properties[i].Type);
                il.Emit(OpCodes.Ldc_I4, -1521134295);
                il.Emit(OpCodes.Mul);
                il.Emit(OpCodes.Call, comparer.GetProperty(nameof(EqualityComparer<object>.Default)).GetMethod);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fields[i]);
                il.Emit(OpCodes.Callvirt, comparer.GetMethod(nameof(EqualityComparer<object>.GetHashCode), new[] { properties[i].Type }));
                il.Emit(OpCodes.Add);
            }

            il.Emit(OpCodes.Ret);

            // ToString as "{ A = 1, B = x }"
            var toString = type.DefineMethod(nameof(ToString), MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual, typeof(string), Type.EmptyTypes);
            il = toString.GetILGenerator();
            string format = "{{ " + string.Join(", ", properties.Select((p, i) => $"{p.Name} = {{{i}}}")) + " }}";
            il.Emit(OpCodes.Ldstr, format);
            il.Emit(OpCodes.Ldc_I4, fields.Length);
            il.Emit(OpCodes.Newarr, typeof(object));
            for (int i = 0; i < fields.Length; i++)
            {
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fields[i]);
                if (properties[i].Type.IsValueType)
                {
                    il.Emit(OpCodes.Box, properties[i].Type);
                }

                il.Emit(OpCodes.Stelem_Ref);
            }

            il.Emit(OpCodes.Call, typeof(string).GetMethod(nameof(string.Format), new[] { typeof(string), typeof(object[]) }));
            il.Emit(OpCodes.Ret);

            return type.CreateType();
        }

        private sealed class Entry
        {
            public Type Type;
            public long LastUse;
        }
    }
}
