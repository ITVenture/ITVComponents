using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.CodeAnalysis.Scripting.Hosting;

namespace ITVComponents.Scripting.CScript.Core.Native.Collectible
{
    /// <summary>
    /// A compiled script whose code can be freed again
    /// </summary>
    public interface ICollectibleScript
    {
        /// <summary>
        /// Gets what the script is, for diagnostics
        /// </summary>
        string Description { get; }

        /// <summary>
        /// Runs the script, unless it has been retired in the meantime
        /// </summary>
        /// <param name="globals">the globals-object of the script</param>
        /// <param name="result">the value the script yields</param>
        /// <returns>false when the script was retired before it could start; the caller then needs a new instance</returns>
        bool TryRun(object globals, out object result);

        /// <summary>
        /// Marks the script as no longer needed. Its code is unloaded as soon as no run is in progress
        /// </summary>
        void Retire();
    }

    /// <summary>
    /// A roslyn-script compiled into its own <see cref="CollectibleScriptLoadContext"/>. Same semantics as
    /// <see cref="CSharpScript.Create{T}(string, ScriptOptions, Type, InteractiveAssemblyLoader)"/> (globals, value
    /// of the last expression, imports, references), but the code is freed again once the script is retired.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Roslyn only builds the compilation here. Emitting and loading is done by this class: the scripting API would
    /// load into the non-collectible context of an <see cref="InteractiveAssemblyLoader"/>.
    /// </para>
    /// <para>
    /// The context is only collected when nothing references a type of the script any more: an object of an
    /// anonymous type the script returned, a delegate into the script, a cache keyed by such a type. The
    /// <see cref="CollectibleScriptWatchdog"/> reports scripts that stay loaded. Scripts using <c>dynamic</c> are
    /// removed from the tables of the C# runtime binder by the <see cref="DynamicBinderPurge"/>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TResult">the type of the value the script yields</typeparam>
    public sealed class CollectibleScript<TResult> : ICollectibleScript
    {
        /// <summary>
        /// Loader that is handed to roslyn only to build compilations. Nothing is ever loaded through it; one shared
        /// instance avoids a new (non-collectible) load-context for every script.
        /// </summary>
        private static readonly InteractiveAssemblyLoader CompileOnlyLoader = new InteractiveAssemblyLoader();

        private readonly Func<object[], Task<TResult>> factory;

        private CollectibleScriptLoadContext context;

        private int activeRuns;

        private int retired;

        private CollectibleScript(CollectibleScriptLoadContext context, Func<object[], Task<TResult>> factory, bool usesDynamic, string description)
        {
            this.context = context;
            this.factory = factory;
            UsesDynamic = usesDynamic;
            Description = description;
            LoadContextReference = new WeakReference(context);
        }

        /// <summary>
        /// Gets a weak reference to the load-context of the script, to observe that it is freed after retirement
        /// </summary>
        public WeakReference LoadContextReference { get; }

        /// <inheritdoc />
        public string Description { get; }

        /// <summary>
        /// Gets a value indicating whether the script contains dynamic operations
        /// </summary>
        public bool UsesDynamic { get; }

        /// <summary>
        /// Gets a value indicating whether the script has been retired
        /// </summary>
        public bool IsRetired => Volatile.Read(ref retired) != 0;

        /// <summary>
        /// Compiles a script into a new collectible load-context
        /// </summary>
        /// <param name="code">the code of the script</param>
        /// <param name="options">imports and references of the script</param>
        /// <param name="globalsType">the type whose public members are in scope of the script, or null</param>
        /// <param name="description">what the script is, for diagnostics</param>
        /// <returns>the loaded script</returns>
        /// <exception cref="CompilationErrorException">the code does not compile</exception>
        public static CollectibleScript<TResult> Compile(string code, ScriptOptions options, Type globalsType, string description = null)
        {
            var script = CSharpScript.Create<TResult>(code, options, globalsType, CompileOnlyLoader);
            return Compile(script.GetCompilation(), description);
        }

        /// <summary>
        /// Emits an already built script compilation into a new collectible load-context
        /// </summary>
        /// <param name="compilation">a script compilation whose return type is <typeparamref name="TResult"/></param>
        /// <param name="description">what the script is, for diagnostics</param>
        /// <returns>the loaded script</returns>
        /// <exception cref="CompilationErrorException">the compilation has errors</exception>
        public static CollectibleScript<TResult> Compile(Compilation compilation, string description = null)
        {
            using var peStream = new MemoryStream();
            var emitResult = compilation.Emit(peStream);
            if (!emitResult.Success)
            {
                var errors = emitResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
                throw new CompilationErrorException(string.Join(Environment.NewLine, errors.Select(e => e.ToString())), errors);
            }

            peStream.Position = 0;
            var context = new CollectibleScriptLoadContext($"script:{description ?? "anonymous"}:{Guid.NewGuid():N}");
            var assembly = context.LoadFromStream(peStream);
            var entryPoint = compilation.GetEntryPoint(default)
                             ?? throw new InvalidOperationException($"The compilation of script {description} has no entry point.");
            string typeName = entryPoint.ContainingNamespace.IsGlobalNamespace
                ? entryPoint.ContainingType.MetadataName
                : $"{entryPoint.ContainingNamespace.ToDisplayString()}.{entryPoint.ContainingType.MetadataName}";
            var method = assembly.GetType(typeName, throwOnError: true)
                             .GetMethod(entryPoint.MetadataName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                         ?? throw new InvalidOperationException($"The entry point {typeName}.{entryPoint.MetadataName} of script {description} was not found.");

            // a dynamic operation makes the compiler reference the C# runtime binder
            bool usesDynamic = assembly.GetReferencedAssemblies().Any(n => n.Name == "Microsoft.CSharp");
            return new CollectibleScript<TResult>(context, method.CreateDelegate<Func<object[], Task<TResult>>>(), usesDynamic, description);
        }

        /// <summary>
        /// Runs the script
        /// </summary>
        /// <param name="globals">the globals-object, of the globals-type the script was compiled for</param>
        /// <returns>the value the script yields</returns>
        /// <exception cref="ObjectDisposedException">the script has been retired</exception>
        public TResult Run(object globals)
        {
            if (!TryRunTyped(globals, out var retVal))
            {
                throw new ObjectDisposedException(Description, "The script has been retired.");
            }

            return retVal;
        }

        /// <inheritdoc />
        public bool TryRun(object globals, out object result)
        {
            bool retVal = TryRunTyped(globals, out var typed);
            result = typed;
            return retVal;
        }

        /// <inheritdoc />
        public void Retire()
        {
            if (Interlocked.Exchange(ref retired, 1) == 0 && Volatile.Read(ref activeRuns) == 0)
            {
                UnloadNow();
            }
        }

        private bool TryRunTyped(object globals, out TResult result)
        {
            Interlocked.Increment(ref activeRuns);
            try
            {
                if (IsRetired)
                {
                    result = default;
                    return false;
                }

                // slot 0 holds the globals, slot 1 the state of the (only) submission
                var submissionStates = new object[2];
                submissionStates[0] = globals;
                result = ITVComponents.Threading.AsyncHelpers.RunSync(() => factory(submissionStates));
                return true;
            }
            finally
            {
                if (Interlocked.Decrement(ref activeRuns) == 0 && IsRetired)
                {
                    UnloadNow();
                }
            }
        }

        private void UnloadNow()
        {
            var ctx = Interlocked.Exchange(ref context, null);
            if (ctx == null)
            {
                return;
            }

            ctx.Retire();
            if (UsesDynamic)
            {
                DynamicBinderPurge.Purge();
            }

            CollectibleScriptWatchdog.Track(ctx, Description, UsesDynamic);
        }
    }
}
