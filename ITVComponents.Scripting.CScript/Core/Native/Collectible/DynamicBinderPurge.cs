using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using ITVComponents.Helpers;
using ITVComponents.Logging;

namespace ITVComponents.Scripting.CScript.Core.Native.Collectible
{
    /// <summary>
    /// Removes the symbols of unloaded scripts from the static symbol tables of the C# runtime binder.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For each dynamic operation the C# compiler hands the class that contains it to the runtime binder as calling
    /// context. <c>Microsoft.CSharp</c> loads that class - for a script its submission class - into static tables it
    /// never clears (<c>RuntimeBinder..ctor</c> -&gt; <c>SymbolTable.GetCTypeFromType</c> -&gt;
    /// <c>SymbolStore.s_dictionary</c>), and with it every script type that passes through a dynamic operation. Without
    /// this purge a single dynamic operation keeps the collectible load-context of a script alive for good.
    /// </para>
    /// <para>
    /// The tables are internal to <c>Microsoft.CSharp</c> and reached by reflection. The library is in maintenance
    /// mode and its internals have been stable for years; still, every member used here is looked up once and checked.
    /// If one is missing, the purge switches itself off and says so in the log - scripts then keep working exactly
    /// as before, their code just stays loaded.
    /// </para>
    /// <para>
    /// The tables are caches the binder rebuilds on demand. Only entries that belong to a retired script are removed,
    /// and only while holding the binder's own lock, so no binding operation sees a half-cleaned table. A binding
    /// operation that needs such a type again (an object of it is still alive somewhere) simply loads it anew.
    /// </para>
    /// </remarks>
    public static class DynamicBinderPurge
    {
        private const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly Lazy<Accessors> Members = new(Accessors.Create, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// The file versions of Microsoft.CSharp whose internal tables were compared with what this purge expects
        /// (decompiled and checked by hand). Another version only gets a warning - see <see cref="IsVerifiedVersion"/>
        /// </summary>
        public static readonly IReadOnlyList<string> VerifiedBinderVersions = new[]
        {
            "10.0.1626.57010" // .NET 10.0.16
        };

        private static int disabled;

        /// <summary>
        /// Gets the file version of the loaded Microsoft.CSharp
        /// </summary>
        public static string BinderFileVersion { get; } = typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly
            .GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "unknown";

        /// <summary>
        /// Gets a value indicating whether the loaded Microsoft.CSharp is one of the <see cref="VerifiedBinderVersions"/>.
        /// For any other version the purge still runs when all members it needs are there, but a new cache the
        /// binder might have gained would go unnoticed: compare the tables again (decompile Microsoft.CSharp, e.g. with
        /// ilspycmd) and add the version to the list
        /// </summary>
        public static bool IsVerifiedVersion => VerifiedBinderVersions.Contains(BinderFileVersion);

        /// <summary>
        /// Gets a value indicating whether the purge can work with the loaded version of Microsoft.CSharp
        /// </summary>
        public static bool IsAvailable => Volatile.Read(ref disabled) == 0 && Members.Value != null;

        /// <summary>
        /// Removes every entry that belongs to an assembly of a retired script context
        /// </summary>
        /// <returns>the number of entries removed, or -1 when the purge is not available</returns>
        public static int Purge()
        {
            if (!IsAvailable)
            {
                return -1;
            }

            var m = Members.Value;
            lock (m.BindLock)
            {
                try
                {
                    var analysis = new Analysis(m);
                    var plan = analysis.BuildPlan();
                    return plan.Apply();
                }
                catch (Exception ex)
                {
                    Interlocked.Exchange(ref disabled, 1);
                    LogEnvironment.LogEvent($"Purging unloaded scripts from the symbol tables of the C# runtime binder failed; the purge is switched off. Scripts using dynamic stay loaded from now on: {ex.OutlineException()}", LogSeverity.Error, "Scripting");
                    return -1;
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether an assembly belongs to a script whose context has been retired
        /// </summary>
        /// <param name="assembly">the assembly to check</param>
        /// <returns>true when the assembly is going away</returns>
        internal static bool IsRetired(Assembly assembly)
            => assembly != null && AssemblyLoadContext.GetLoadContext(assembly) is CollectibleScriptLoadContext { IsRetired: true };

        /// <summary>
        /// Gets a value indicating whether a runtime type is or contains (as generic argument, element type...) a type of
        /// a retired script
        /// </summary>
        internal static bool InvolvesRetired(Type type)
        {
            if (type == null)
            {
                return false;
            }

            if (type.HasElementType)
            {
                return InvolvesRetired(type.GetElementType());
            }

            if (IsRetired(type.Assembly))
            {
                return true;
            }

            return type.IsConstructedGenericType && type.GetGenericArguments().Any(InvolvesRetired);
        }

        /// <summary>
        /// The reflected members, looked up and checked once
        /// </summary>
        private sealed class Accessors
        {
            public object BindLock;
            public IDictionary SymbolStore;
            public FieldInfo KeyParent;
            public FieldInfo SymbolParent;
            public FieldInfo NextSameName;
            public FieldInfo NextChild;
            public FieldInfo FirstChild;
            public FieldInfo LastChild;
            public Type AggregateSymbolType;
            public FieldInfo AssociatedAssembly;
            public Type AggregateTypeType;
            public PropertyInfo OwningAggregate;
            public PropertyInfo OuterType;
            public PropertyInfo TypeArgsAll;
            public Type TypeArrayType;
            public PropertyInfo TypeArrayItems;
            public Dictionary<Type, PropertyInfo> InnerTypes;
            public Type TypeParameterTypeType;
            public PropertyInfo TypeParameterSymbol;
            public IDictionary[] TypeTables;
            public IDictionary TypeArrays;
            public HashSet<Type> TypesWithConversionsLoaded;
            public object NamesLoadedForEachType;
            public PropertyInfo NameHashKeyType;
            public MethodInfo NamesRemove;
            public Dictionary<(Assembly, Assembly), bool> InternalsVisibleToCache;
            public IDictionary BinderEquivalenceCache;
            public FieldInfo BinderEquivalenceCount;

            public static Accessors Create()
            {
                var asm = typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly;
                try
                {
                    const string rb = "Microsoft.CSharp.RuntimeBinder.";
                    const string sem = "Microsoft.CSharp.RuntimeBinder.Semantics.";
                    Type T(string name) => asm.GetType(name, true);
                    FieldInfo SF(Type t, string name) => t.GetField(name, StaticFields) ?? throw new MissingFieldException(t.FullName, name);
                    FieldInfo IF(Type t, string name) => t.GetField(name, InstanceMembers) ?? throw new MissingFieldException(t.FullName, name);
                    PropertyInfo IP(Type t, string name) => t.GetProperty(name, InstanceMembers) ?? throw new MissingMemberException(t.FullName, name);

                    var symbolStore = T(sem + "SymbolStore");
                    var symbol = T(sem + "Symbol");
                    var parentSymbol = T(sem + "ParentSymbol");
                    var symbolTable = T(rb + "SymbolTable");
                    var typeTable = T(sem + "TypeTable");
                    var typeArray = T(sem + "TypeArray");
                    var storeDictionary = (IDictionary)SF(symbolStore, "s_dictionary").GetValue(null);
                    var keyType = storeDictionary.GetType().GetGenericArguments()[0];
                    var names = SF(symbolTable, "s_namesLoadedForEachType").GetValue(null);
                    var nameHashKey = names.GetType().GetGenericArguments()[0];

                    var retVal = new Accessors
                    {
                        BindLock = SF(T(rb + "RuntimeBinder"), "s_bindLock").GetValue(null),
                        SymbolStore = storeDictionary,
                        KeyParent = IF(keyType, "_parent"),
                        SymbolParent = IF(symbol, "parent"),
                        NextSameName = IF(symbol, "nextSameName"),
                        NextChild = IF(symbol, "nextChild"),
                        FirstChild = IF(parentSymbol, "firstChild"),
                        LastChild = IF(parentSymbol, "_lastChild"),
                        AggregateSymbolType = T(sem + "AggregateSymbol"),
                        AggregateTypeType = T(sem + "AggregateType"),
                        TypeArrayType = typeArray,
                        TypeArrayItems = IP(typeArray, "Items"),
                        TypeParameterTypeType = T(sem + "TypeParameterType"),
                        TypeTables = new[] { "s_aggregateTable", "s_arrayTable", "s_parameterModifierTable", "s_pointerTable", "s_nullableTable" }
                            .Select(n => (IDictionary)SF(typeTable, n).GetValue(null)).ToArray(),
                        TypeArrays = (IDictionary)SF(typeArray, "s_tableTypeArrays").GetValue(null),
                        TypesWithConversionsLoaded = (HashSet<Type>)SF(symbolTable, "s_typesWithConversionsLoaded").GetValue(null),
                        NamesLoadedForEachType = names,
                        NameHashKeyType = IP(nameHashKey, "Type"),
                        NamesRemove = names.GetType().GetMethod("Remove") ?? throw new MissingMethodException(names.GetType().FullName, "Remove"),
                        InternalsVisibleToCache = (Dictionary<(Assembly, Assembly), bool>)SF(T(sem + "TypeManager"), "s_internalsVisibleToCache").GetValue(null),
                        BinderEquivalenceCache = (IDictionary)SF(T(rb + "BinderEquivalence"), "binderEquivalenceCache").GetValue(null),
                        BinderEquivalenceCount = SF(T(rb + "BinderEquivalence"), "cachedBinderCount")
                    };

                    retVal.AssociatedAssembly = IF(retVal.AggregateSymbolType, "AssociatedAssembly");
                    retVal.OwningAggregate = IP(retVal.AggregateTypeType, "OwningAggregate");
                    retVal.OuterType = IP(retVal.AggregateTypeType, "OuterType");
                    retVal.TypeArgsAll = IP(retVal.AggregateTypeType, "TypeArgsAll");
                    retVal.TypeParameterSymbol = IP(retVal.TypeParameterTypeType, "Symbol");
                    retVal.InnerTypes = new Dictionary<Type, PropertyInfo>
                    {
                        [T(sem + "ArrayType")] = IP(T(sem + "ArrayType"), "ElementType"),
                        [T(sem + "NullableType")] = IP(T(sem + "NullableType"), "UnderlyingType"),
                        [T(sem + "PointerType")] = IP(T(sem + "PointerType"), "ReferentType"),
                        [T(sem + "ParameterModifierType")] = IP(T(sem + "ParameterModifierType"), "ParameterType")
                    };
                    if (!IsVerifiedVersion)
                    {
                        LogEnvironment.LogEvent($"Microsoft.CSharp {BinderFileVersion} has not been checked against the purge of unloaded scripts (checked: {string.Join(", ", VerifiedBinderVersions)}). All tables it expects are there, so it runs; a cache the binder may have gained would go unnoticed. Compare the internal tables again and add the version to DynamicBinderPurge.VerifiedBinderVersions.", LogSeverity.Warning, "Scripting");
                    }

                    return retVal;
                }
                catch (Exception ex)
                {
                    LogEnvironment.LogEvent($"The symbol tables of the C# runtime binder ({asm.GetName().Version}) do not look as expected; unloaded scripts that used dynamic will stay loaded: {ex.OutlineException()}", LogSeverity.Warning, "Scripting");
                    return null;
                }
            }
        }

        /// <summary>
        /// Finds out which entries belong to retired scripts. Reads only - nothing is changed before the whole picture
        /// is known, so a failure leaves the tables untouched
        /// </summary>
        private sealed class Analysis
        {
            private readonly Accessors m;
            private readonly Dictionary<object, bool> symbolVerdicts = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<object, bool> typeVerdicts = new(ReferenceEqualityComparer.Instance);

            public Analysis(Accessors m)
            {
                this.m = m;
            }

            public Plan BuildPlan()
            {
                var plan = new Plan(m);
                var parentsToClean = new HashSet<object>(ReferenceEqualityComparer.Instance);
                foreach (DictionaryEntry entry in m.SymbolStore)
                {
                    var keyParent = m.KeyParent.GetValue(entry.Key);
                    if (keyParent != null && IsRetiredSymbol(keyParent))
                    {
                        plan.StoreRemovals.Add(entry.Key);
                        continue;
                    }

                    var kept = new List<object>();
                    bool changed = false;
                    for (var sym = entry.Value; sym != null; sym = m.NextSameName.GetValue(sym))
                    {
                        if (IsRetiredSymbol(sym))
                        {
                            changed = true;
                            var parent = m.SymbolParent.GetValue(sym);
                            if (parent != null && !IsRetiredSymbol(parent))
                            {
                                parentsToClean.Add(parent);
                            }
                        }
                        else
                        {
                            kept.Add(sym);
                        }
                    }

                    if (changed)
                    {
                        if (kept.Count == 0)
                        {
                            plan.StoreRemovals.Add(entry.Key);
                        }
                        else
                        {
                            plan.StoreChains.Add((entry.Key, kept));
                        }
                    }
                }

                foreach (var parent in parentsToClean)
                {
                    var kept = new List<object>();
                    for (var child = m.FirstChild.GetValue(parent); child != null; child = m.NextChild.GetValue(child))
                    {
                        if (!IsRetiredSymbol(child))
                        {
                            kept.Add(child);
                        }
                    }

                    plan.ChildLists.Add((parent, kept));
                }

                foreach (var table in m.TypeTables)
                {
                    var keys = new List<object>();
                    foreach (DictionaryEntry entry in table)
                    {
                        if (IsRetiredType(entry.Value))
                        {
                            keys.Add(entry.Key);
                        }
                    }

                    plan.TableRemovals.Add((table, keys));
                }

                var arrayKeys = new List<object>();
                foreach (DictionaryEntry entry in m.TypeArrays)
                {
                    if (IsRetiredType(entry.Value))
                    {
                        arrayKeys.Add(entry.Key);
                    }
                }

                plan.TableRemovals.Add((m.TypeArrays, arrayKeys));
                foreach (var key in (IEnumerable)m.NamesLoadedForEachType)
                {
                    if (InvolvesRetired((Type)m.NameHashKeyType.GetValue(key)))
                    {
                        plan.NameRemovals.Add(key);
                    }
                }

                return plan;
            }

            private bool IsRetiredSymbol(object symbol)
            {
                if (symbol == null)
                {
                    return false;
                }

                if (symbolVerdicts.TryGetValue(symbol, out var known))
                {
                    return known;
                }

                symbolVerdicts[symbol] = false;
                bool retVal = m.AggregateSymbolType.IsInstanceOfType(symbol) && IsRetired((Assembly)m.AssociatedAssembly.GetValue(symbol))
                              || IsRetiredSymbol(m.SymbolParent.GetValue(symbol));
                symbolVerdicts[symbol] = retVal;
                return retVal;
            }

            private bool IsRetiredType(object type)
            {
                if (type == null)
                {
                    return false;
                }

                if (typeVerdicts.TryGetValue(type, out var known))
                {
                    return known;
                }

                // provisional answer while the parts are examined; protects against cycles
                typeVerdicts[type] = false;
                bool retVal;
                var kind = type.GetType();
                if (kind == m.TypeArrayType)
                {
                    retVal = ((Array)m.TypeArrayItems.GetValue(type)).Cast<object>().Any(IsRetiredType);
                }
                else if (kind == m.AggregateTypeType)
                {
                    retVal = IsRetiredSymbol(m.OwningAggregate.GetValue(type))
                             || IsRetiredType(m.OuterType.GetValue(type))
                             || IsRetiredType(m.TypeArgsAll.GetValue(type));
                }
                else if (kind == m.TypeParameterTypeType)
                {
                    retVal = IsRetiredSymbol(m.TypeParameterSymbol.GetValue(type));
                }
                else if (m.InnerTypes.TryGetValue(kind, out var inner))
                {
                    retVal = IsRetiredType(inner.GetValue(type));
                }
                else
                {
                    retVal = false;
                }

                typeVerdicts[type] = retVal;
                return retVal;
            }
        }

        /// <summary>
        /// The changes found by the <see cref="Analysis"/>
        /// </summary>
        private sealed class Plan
        {
            private readonly Accessors m;

            public Plan(Accessors m)
            {
                this.m = m;
            }

            public List<object> StoreRemovals { get; } = new();

            public List<(object Key, List<object> Kept)> StoreChains { get; } = new();

            public List<(object Parent, List<object> Kept)> ChildLists { get; } = new();

            public List<(IDictionary Table, List<object> Keys)> TableRemovals { get; } = new();

            public List<object> NameRemovals { get; } = new();

            public int Apply()
            {
                int retVal = StoreRemovals.Count + StoreChains.Count;
                StoreRemovals.ForEach(k => m.SymbolStore.Remove(k));
                foreach (var (key, kept) in StoreChains)
                {
                    Relink(kept, m.NextSameName);
                    m.SymbolStore[key] = kept[0];
                }

                foreach (var (parent, kept) in ChildLists)
                {
                    Relink(kept, m.NextChild);
                    m.FirstChild.SetValue(parent, kept.FirstOrDefault());
                    m.LastChild.SetValue(parent, kept.LastOrDefault());
                }

                foreach (var (table, keys) in TableRemovals)
                {
                    keys.ForEach(table.Remove);
                    retVal += keys.Count;
                }

                foreach (var key in NameRemovals)
                {
                    m.NamesRemove.Invoke(m.NamesLoadedForEachType, new[] { key });
                }

                retVal += NameRemovals.Count;
                retVal += m.TypesWithConversionsLoaded.RemoveWhere(InvolvesRetired);
                var ivt = m.InternalsVisibleToCache.Keys.Where(k => IsRetired(k.Item1) || IsRetired(k.Item2)).ToArray();
                Array.ForEach(ivt, k => m.InternalsVisibleToCache.Remove(k));
                retVal += ivt.Length;

                // binders carry their calling context; the cache is shared and rebuilt on demand
                m.BinderEquivalenceCache.Clear();
                m.BinderEquivalenceCount.SetValue(null, 0);
                return retVal;
            }

            private static void Relink(List<object> kept, FieldInfo next)
            {
                for (int i = 0; i < kept.Count; i++)
                {
                    next.SetValue(kept[i], i + 1 < kept.Count ? kept[i + 1] : null);
                }
            }
        }
    }
}
