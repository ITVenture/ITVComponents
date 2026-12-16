using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ITVComponents.Logging;

namespace ITVComponents.Scripting.CScript.Core.Native.Collectible
{
    /// <summary>
    /// Watches the load-contexts of retired scripts and reports those that are not freed.
    /// </summary>
    /// <remarks>
    /// A retired context is only freed when nothing references a type of its script any more. If something still does
    /// (an object the script returned, a delegate into it, a cache keyed by one of its types), its code stays in memory.
    /// That is reported once per script as a warning, instead of growing silently. The watchdog never forces a garbage
    /// collection: a context counts as stuck only after it survived two full (gen 2) collections that happened anyway.
    /// </remarks>
    public static class CollectibleScriptWatchdog
    {
        private static readonly object Sync = new();
        private static readonly List<Tracked> TrackedContexts = new();
        private static Timer timer;
        private static long freed;
        private static TimeSpan sweepInterval = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Gets or sets how often the retired contexts are checked
        /// </summary>
        public static TimeSpan SweepInterval
        {
            get => sweepInterval;
            set
            {
                lock (Sync)
                {
                    sweepInterval = value;
                    timer?.Change(value, value);
                }
            }
        }

        /// <summary>
        /// Gets the number of retired contexts that are not yet freed
        /// </summary>
        public static int PendingContexts
        {
            get
            {
                lock (Sync)
                {
                    return TrackedContexts.Count(t => t.Context.IsAlive);
                }
            }
        }

        /// <summary>
        /// Gets the number of retired contexts that survived two full garbage collections and were reported
        /// </summary>
        public static int StuckContexts
        {
            get
            {
                lock (Sync)
                {
                    return TrackedContexts.Count(t => t.Reported && t.Context.IsAlive);
                }
            }
        }

        /// <summary>
        /// Gets the number of retired contexts that have been freed since the process started
        /// </summary>
        public static long FreedContexts => Interlocked.Read(ref freed);

        /// <summary>
        /// Starts watching a retired context
        /// </summary>
        /// <param name="context">the context that has been retired</param>
        /// <param name="description">what the script was, for the log</param>
        /// <param name="usedDynamic">indicates whether the script used dynamic, which makes it worth purging the binder tables again</param>
        internal static void Track(CollectibleScriptLoadContext context, string description, bool usedDynamic)
        {
            lock (Sync)
            {
                TrackedContexts.Add(new Tracked(new WeakReference(context), description, usedDynamic, GC.CollectionCount(2)));
                timer ??= new Timer(_ => Sweep(), null, sweepInterval, sweepInterval);
            }
        }

        /// <summary>
        /// Checks the retired contexts now: forgets the freed ones, purges the binder tables again for those that used
        /// dynamic, and reports the stuck ones
        /// </summary>
        public static void Sweep()
        {
            List<Tracked> toReport = new();
            bool purge = false;
            lock (Sync)
            {
                int gen2 = GC.CollectionCount(2);
                int removed = TrackedContexts.RemoveAll(t => !t.Context.IsAlive);
                Interlocked.Add(ref freed, removed);
                foreach (var t in TrackedContexts)
                {
                    // a script type that got into the binder again (an object of it was still in use) is removed again
                    purge |= t.UsedDynamic;
                    if (!t.Reported && gen2 - t.Gen2AtRetirement >= 2)
                    {
                        t.Reported = true;
                        toReport.Add(t);
                    }
                }

                if (TrackedContexts.Count == 0 && timer != null)
                {
                    timer.Dispose();
                    timer = null;
                }
            }

            if (purge)
            {
                DynamicBinderPurge.Purge();
            }

            foreach (var t in toReport)
            {
                LogEnvironment.LogEvent($"The code of script {t.Description} is still loaded after it was retired: something still references one of its types (an object it returned, a delegate into it, a cache keyed by one of its types).", LogSeverity.Warning, "Scripting");
            }
        }

        private sealed class Tracked
        {
            public Tracked(WeakReference context, string description, bool usedDynamic, int gen2AtRetirement)
            {
                Context = context;
                Description = description;
                UsedDynamic = usedDynamic;
                Gen2AtRetirement = gen2AtRetirement;
            }

            public WeakReference Context { get; }

            public string Description { get; }

            public bool UsedDynamic { get; }

            public int Gen2AtRetirement { get; }

            public bool Reported { get; set; }
        }
    }
}
