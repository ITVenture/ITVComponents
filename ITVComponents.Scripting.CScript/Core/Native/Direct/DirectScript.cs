using System;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;

namespace ITVComponents.Scripting.CScript.Core.Native.Direct
{
    /// <summary>
    /// A script that was translated into an expression tree instead of being compiled into an assembly
    /// </summary>
    /// <remarks>
    /// The delegate is a dynamic method: the garbage collector frees it as soon as the cache lets go of it. There is
    /// no load-context to unload and nothing for the C# runtime binder to hold, so <see cref="Retire"/> has nothing to
    /// do, and a retired instance may still finish (or even start) a run.
    /// </remarks>
    public sealed class DirectScript : ICollectibleScript
    {
        private readonly Func<object, object> run;

        internal DirectScript(Func<object, object> run, string description)
        {
            this.run = run;
            Description = description;
        }

        /// <inheritdoc />
        public string Description { get; }

        /// <summary>
        /// Runs the script
        /// </summary>
        /// <param name="globals">the globals-object of the script</param>
        /// <returns>the value the script yields</returns>
        public object Run(object globals)
        {
            return run(globals);
        }

        /// <inheritdoc />
        public bool TryRun(object globals, out object result)
        {
            result = run(globals);
            return true;
        }

        /// <inheritdoc />
        public void Retire()
        {
        }
    }
}
