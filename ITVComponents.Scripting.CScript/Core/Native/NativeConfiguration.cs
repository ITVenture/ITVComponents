using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;

namespace ITVComponents.Scripting.CScript.Core.Native
{
    /// <summary>
    /// Usings, references and compiled scripts of one native-script configuration.
    /// </summary>
    /// <remarks>
    /// Every compiled script lives in its own collectible load-context (<see cref="CollectibleScript{TResult}"/>).
    /// A script that leaves the cache - because its text changed, the configuration was reset or the cache is full -
    /// is retired, and its code is freed once no run is in progress any more.
    /// </remarks>
    public class NativeConfiguration
    {
        private List<string> usings = new List<string>();
        private List<string> references = new List<string>();
        private List<string> stubbornReferences = new();
        private List<string> stubbornUsings = new ();

        private readonly ScriptCache scripts = new ScriptCache();

        private readonly ScriptCache expressionBuilders = new ScriptCache();

        private bool isDirty = false;

        private bool containsCode = false;

        private int capacity = DefaultCapacity;

        public NativeConfiguration()
        {
            Usings = new ReadOnlyCollection<string>(usings);
            References = new ReadOnlyCollection<string>(references);
        }

        /// <summary>
        /// Gets or sets how many compiled scripts (and, separately, how many expression builders) a new configuration
        /// keeps at most. When more are needed, the least recently used one is retired
        /// </summary>
        public static int DefaultCapacity { get; set; } = 512;

        public IReadOnlyList<string> Usings { get; }

        public IReadOnlyList<string> References { get; }

        public bool AutoReferences { get; set; } = false;

        /// <summary>
        /// Gets or sets how many compiled scripts (and, separately, how many expression builders) this configuration
        /// keeps at most
        /// </summary>
        public int Capacity
        {
            get => capacity;
            set => capacity = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "The capacity must be positive.");
        }

        /// <summary>
        /// Gets the number of compiled scripts currently held
        /// </summary>
        public int CachedScripts => scripts.Count;

        /// <summary>
        /// Gets the number of compiled expression builders currently held
        /// </summary>
        public int CachedExpressionBuilders => expressionBuilders.Count;

        public void Reset(bool fullReset)
        {
            scripts.Clear();
            expressionBuilders.Clear();
            if (fullReset)
            {
                usings.Clear();
                references.Clear();
                usings.AddRange(stubbornUsings);
                references.AddRange(stubbornReferences);
            }

            isDirty = false;
            containsCode = false;
        }

        internal Lazy<ICollectibleScript> GetOrAddExpressionBuilder(string label, string roslynHash, Lazy<ICollectibleScript> lazy)
        {
            return GetOrAddExpressionBuilder(label, roslynHash, null, lazy);
        }

        internal Lazy<ICollectibleScript> GetOrAddExpressionBuilder(string label, string roslynHash, string variant, Lazy<ICollectibleScript> lazy)
        {
            if (isDirty)
            {
                Reset(false);
            }

            return expressionBuilders.GetOrAdd(label, roslynHash, variant, lazy, capacity);
        }

        public void AddReference(string reference, bool stubborn = false)
        {
            if (stubborn)
            {
                stubbornReferences.AddIfMissing(reference);
            }

            if (references.AddIfMissing(reference) && containsCode)
            {
                isDirty = true;
            }
        }

        public void AddUsing(string usingParam, bool stubborn = false)
        {
            if (stubborn)
            {
                stubbornUsings.AddIfMissing(usingParam);
            }

            if (usings.AddIfMissing(usingParam) && containsCode)
            {
                isDirty = true;
            }
        }

        /// <summary>
        /// Gets the compiled script for a text, compiling it through the given factory when it is not cached
        /// </summary>
        /// <param name="label">the label of the script; a new text under the same label replaces the old one. May be null</param>
        /// <param name="roslynHash">the hash of the script text</param>
        /// <param name="lazy">compiles the script when it is not cached yet</param>
        /// <returns>the cached or the given entry</returns>
        public Lazy<ICollectibleScript> GetOrAddScript(string label, string roslynHash, Lazy<ICollectibleScript> lazy)
        {
            return GetOrAddScript(label, roslynHash, null, lazy);
        }

        /// <summary>
        /// Gets the compiled script for a text in one variant, compiling it through the given factory when it is not cached
        /// </summary>
        /// <param name="label">the label of the script; a new text under the same label replaces all variants of the old one. May be null</param>
        /// <param name="roslynHash">the hash of the script text</param>
        /// <param name="variant">distinguishes compilations of the same text, e.g. for different argument types. Null or empty for the only one</param>
        /// <param name="lazy">compiles the script when it is not cached yet</param>
        /// <returns>the cached or the given entry</returns>
        public Lazy<ICollectibleScript> GetOrAddScript(string label, string roslynHash, string variant, Lazy<ICollectibleScript> lazy)
        {
            if (isDirty)
            {
                Reset(false);
            }

            containsCode = true;
            return scripts.GetOrAdd(label, roslynHash, variant, lazy, capacity);
        }

        /// <summary>
        /// The compiled scripts of one kind, by hash of their text (plus variant)
        /// </summary>
        private sealed class ScriptCache
        {
            private const char VariantSeparator = '|';
            private readonly ConcurrentDictionary<string, string> labelToHash = new();
            private readonly ConcurrentDictionary<string, Slot> compiled = new();
            private long clock;

            public int Count => compiled.Count;

            public Lazy<ICollectibleScript> GetOrAdd(string label, string roslynHash, Lazy<ICollectibleScript> lazy, int capacity)
            {
                return GetOrAdd(label, roslynHash, null, lazy, capacity);
            }

            public Lazy<ICollectibleScript> GetOrAdd(string label, string roslynHash, string variant, Lazy<ICollectibleScript> lazy, int capacity)
            {
                string key = string.IsNullOrEmpty(variant) ? roslynHash : $"{roslynHash}{VariantSeparator}{variant}";
                ForgetReplacedVersion(label, roslynHash);
                var retVal = GetOrAddCompiled(key, lazy);
                if (compiled.Count > capacity)
                {
                    TrimTo(capacity, key);
                }

                return retVal;
            }

            public void Clear()
            {
                labelToHash.Clear();
                foreach (var key in compiled.Keys.ToArray())
                {
                    if (compiled.TryRemove(key, out var slot))
                    {
                        Retire(slot);
                    }
                }
            }

            /// <summary>
            /// Drops the compiled version a label held before, if its text has changed.
            /// </summary>
            /// <remarks>
            /// Only a different hash counts as a change. Running the same text again must keep everything compiled,
            /// otherwise each repeated call costs a new compilation.
            /// </remarks>
            private void ForgetReplacedVersion(string label, string roslynHash)
            {
                if (string.IsNullOrEmpty(label))
                {
                    return;
                }

                string previousHash = null;
                labelToHash.AddOrUpdate(label, l => roslynHash, (l, o) =>
                {
                    previousHash = o;
                    return roslynHash;
                });

                if (previousHash == null || previousHash == roslynHash)
                {
                    return;
                }

                // the old text in all its variants
                string variantPrefix = previousHash + VariantSeparator;
                foreach (var key in compiled.Keys.Where(k => k == previousHash || k.StartsWith(variantPrefix, StringComparison.Ordinal)).ToArray())
                {
                    if (compiled.TryRemove(key, out var slot))
                    {
                        Retire(slot);
                    }
                }
            }

            /// <summary>
            /// Gets the compiled entry for a hash, replacing an entry whose compilation has failed.
            /// </summary>
            /// <remarks>
            /// A <see cref="Lazy{T}"/> keeps the exception of its factory and reports <c>IsValueCreated == false</c>,
            /// so a failed compilation would otherwise stay cached for as long as the text does not change, even when
            /// its cause (an assembly that was not loaded yet, for instance) has gone away.
            /// </remarks>
            private Lazy<ICollectibleScript> GetOrAddCompiled(string roslynHash, Lazy<ICollectibleScript> lazy)
            {
                Slot created = null;
                var slot = compiled.GetOrAdd(roslynHash, _ => created = new Slot(lazy));
                slot.Touch(Interlocked.Increment(ref clock));
                if (ReferenceEquals(slot, created))
                {
                    return slot.Script;
                }

                try
                {
                    _ = slot.Script.Value;
                    return slot.Script;
                }
                catch (Exception ex)
                {
                    LogEnvironment.LogEvent($"An earlier compilation of script {roslynHash} failed and is retried: {ex.OutlineException()}", LogSeverity.Warning, "Scripting");
                    compiled.TryRemove(new KeyValuePair<string, Slot>(roslynHash, slot));
                    var fresh = compiled.GetOrAdd(roslynHash, _ => new Slot(lazy));
                    fresh.Touch(Interlocked.Increment(ref clock));
                    return fresh.Script;
                }
            }

            /// <summary>
            /// Retires the least recently used scripts until the cache holds no more than the given number
            /// </summary>
            private void TrimTo(int capacity, string keep)
            {
                var victims = compiled
                    .Where(n => n.Key != keep)
                    .OrderBy(n => n.Value.LastUse)
                    .Take(compiled.Count - capacity)
                    .ToArray();
                foreach (var victim in victims)
                {
                    if (compiled.TryRemove(victim))
                    {
                        Retire(victim.Value);
                    }
                }
            }

            private static void Retire(Slot slot)
            {
                slot.Retire();
            }
        }

        /// <summary>
        /// A cache entry. Wraps the compilation, so that a script which leaves the cache while it is still being
        /// compiled is retired as soon as its compilation is done - otherwise its code would never be freed.
        /// </summary>
        private sealed class Slot
        {
            private long lastUse;

            private int retired;

            private ICollectibleScript created;

            public Slot(Lazy<ICollectibleScript> compile)
            {
                Script = new Lazy<ICollectibleScript>(() =>
                {
                    var retVal = compile.Value;
                    // both sides use full fences: either this check sees the retirement, or Retire sees the script
                    Interlocked.Exchange(ref created, retVal);
                    if (Volatile.Read(ref retired) != 0)
                    {
                        retVal.Retire();
                    }

                    return retVal;
                }, LazyThreadSafetyMode.ExecutionAndPublication);
            }

            public Lazy<ICollectibleScript> Script { get; }

            public void Retire()
            {
                Interlocked.Exchange(ref retired, 1);
                Volatile.Read(ref created)?.Retire();
            }

            public long LastUse => Interlocked.Read(ref lastUse);

            public void Touch(long tick)
            {
                Interlocked.Exchange(ref lastUse, tick);
            }
        }
    }
}
