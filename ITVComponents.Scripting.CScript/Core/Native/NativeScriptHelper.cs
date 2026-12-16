using System;
using System.CodeDom.Compiler;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
//using System.Runtime.Remoting.Contexts;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using ITVComponents.AssemblyResolving;
using ITVComponents.Scripting.CScript.Core.Literals;
using ITVComponents.Helpers;
using ITVComponents.Scripting.CScript.Exceptions;
using ITVComponents.Scripting.CScript.Helpers;
using ITVComponents.Scripting.CScript.Optimization;
using ITVComponents.Threading;
using System.DirectoryServices.AccountManagement;
using ITVComponents.Logging;
using Microsoft.CSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;
using ITVComponents.Scripting.CScript.Core.Native.Direct;
using ITVComponents.Scripting.CScript.Security;

namespace ITVComponents.Scripting.CScript.Core.Native
{
    public static class NativeScriptHelper
    {
        private static readonly ConcurrentDictionary<string, NativeConfiguration> configurations = new ConcurrentDictionary<string, NativeConfiguration>();
        private static readonly ConcurrentDictionary<string, long> lastCacheWarnings = new ConcurrentDictionary<string, long>();

        /// <summary>
        /// Adds a reference to a specific Assembly. You can either specify the assembly with path, Name (i.e. System.dll) or with its AssemblyName 
        /// </summary>
        /// <param name="configuration">the configuration to use for adding the specified assembly-reference</param>
        /// <param name="reference">the reference identifying the required assembly</param>
        public static void AddReference(string configuration, string reference)
        {
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            bool stubborn = false;
            if (reference.StartsWith("#S#"))
            {
                stubborn = true;
                reference = reference.Substring(3);
            }
            lock (cfg)
            {
                if (reference == "--ROSLYN--")
                {
                    LogEnvironment.LogEvent("Legacy Reference '--ROSLYN--' is ignored.", LogSeverity.Warning, "Scripting");
                }
                else if (reference == "--AUTOREF--")
                {
                    cfg.AutoReferences = true;
                }
                else if (reference == "--NOAUTOREF--")
                {
                    cfg.AutoReferences = false;
                }
                else
                {
                    cfg.AddReference(reference, stubborn);
                }
            }
        }

        /// <summary>
        /// Adds a using to the list of usings for the given configuration
        /// </summary>
        /// <param name="configuration">the configuration that will use the given using-statement</param>
        /// <param name="usingParam">the using-statement that is required by linq-statements of this configuration</param>
        public static void AddUsing(string configuration, string usingParam)
        {
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            bool stubborn = false;
            if (usingParam.StartsWith("#S#"))
            {
                stubborn = true;
                usingParam = usingParam.Substring(3);
            }

            lock (cfg)
            {
                if (usingParam.StartsWith("using "))
                {
                    usingParam = usingParam.Substring(6).Trim();
                }

                if (usingParam.EndsWith(";"))
                {
                    usingParam = usingParam.Substring(0, usingParam.Length - 1).Trim();
                }

                cfg.AddUsing(usingParam, stubborn);
            }
        }

        /// <summary>
        /// Registers a type on the given configuration including usings when required
        /// </summary>
        /// <param name="configuration">the configuration native configuration name</param>
        /// <param name="usingType">the using-type on which to apply the references</param>
        /// <param name="includeUsings">indicates whether to make the type and all types of the namespace available implicitly</param>
        public static void AddAutoRef(string configuration, Type usingType, bool includeUsings)
        {
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            ApplyAutoRef(cfg, usingType, includeUsings);
        }

        /// <summary>
        /// Sets a value on the given configuration that indicates whether automatic referencing should be used for native script-parts
        /// </summary>
        /// <param name="configuration">the configuration that will be used in native scripts</param>
        /// <param name="enabled">a value indicating whether auto-referencing must be enabled</param>
        public static void SetAutoReferences(string configuration, bool enabled)
        {
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            lock (cfg)
            {
                cfg.AutoReferences = enabled;
            }
        }

        /// <summary>
        /// Resets a specific NativeConfiguration. If no name is provided, all known NativeConfigurations are reset.
        /// </summary>
        /// <param name="configuration">the configuration to reset</param>
        public static void ResetNativeScripts(string configuration = null)
        {
            if (string.IsNullOrEmpty(configuration))
            {
                var ks = configurations.Keys.ToArray();
                Array.ForEach(ks, ResetNativeScripts);
            }
            else
            {
                var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
                cfg.Reset(true);
            }
        }

        /// <summary>
        /// Runs and compiles a linq-query
        /// </summary>
        /// <param name="configuration">the configuration that is used for compiling the provided linq-query</param>
        /// <param name="label">the label of the script: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression to run on the target object</param>
        /// <param name="arguments">arguments for the query. each property of the given object will lead to a parameter of the resulting method</param>
        /// <param name="serviceProvider">optional service-provider the script may resolve services from through <c>Inject&lt;T&gt;()</c>. Pass a scope, not the root provider, or scoped services stay unreachable</param>
        /// <returns>the result of the compiled and executed method</returns>
        public static object RunLinqQuery(string configuration, string label, string expression, IDictionary<string, object> arguments, IServiceProvider serviceProvider = null)
        {
            return RunLinqQuery(configuration, label, expression, arguments, serviceProvider, NativeScriptMode.Compile);
        }

        /// <summary>
        /// Runs a linq-query, compiled or translated directly into an expression tree
        /// </summary>
        /// <param name="configuration">the configuration that is used for compiling the provided linq-query</param>
        /// <param name="label">the label of the script: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression to run on the target object</param>
        /// <param name="arguments">arguments for the query. each property of the given object will lead to a parameter of the resulting method</param>
        /// <param name="serviceProvider">optional service-provider the script may resolve services from through <c>Inject&lt;T&gt;()</c>. Pass a scope, not the root provider, or scoped services stay unreachable</param>
        /// <param name="mode">how the script is run</param>
        /// <returns>the result of the executed script</returns>
        public static object RunLinqQuery(string configuration, string label, string expression, IDictionary<string, object> arguments, IServiceProvider serviceProvider, NativeScriptMode mode)
        {
            return RunLinqQuery(configuration, label, expression, arguments, serviceProvider, mode, null);
        }

        /// <summary>
        /// Runs a linq-query translated directly into an expression tree, checking it against a policy
        /// </summary>
        /// <param name="configuration">the configuration that is used for compiling the provided linq-query</param>
        /// <param name="label">the label of the script: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression to run on the target object</param>
        /// <param name="arguments">arguments for the query. each property of the given object will lead to a parameter of the resulting method</param>
        /// <param name="serviceProvider">optional service-provider the script may resolve services from through <c>Inject&lt;T&gt;()</c>. Pass a scope, not the root provider, or scoped services stay unreachable</param>
        /// <param name="mode">how the script is run</param>
        /// <param name="policy">the policy the script must keep. It must be locked, and it needs a direct mode (DirectOnly or
        /// PreferDirect): a checked script never falls back to compiling, a script that cannot be translated fails with
        /// <see cref="NotTranslatableException"/>, one that uses something denied with <see cref="ScriptSecurityException"/></param>
        /// <returns>the result of the executed script</returns>
        public static object RunLinqQuery(string configuration, string label, string expression, IDictionary<string, object> arguments, IServiceProvider serviceProvider, NativeScriptMode mode, ScriptingPolicy policy)
        {
            mode = CheckPolicyMode(mode, policy);
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            string roslynHash = GetFlatString(expression);
            var dic = new ExpandoObject();
            var idic = dic as IDictionary<string, object>;
            foreach (var argument in arguments)
            {
                idic[argument.Key] = argument.Value;
            }

            var globals = new NativeScriptObjectHelper { Global = idic, ServiceProvider = serviceProvider };
            string variant = Variant(expression, idic, mode, policy);
            return RunCompiled(configuration, compile => cfg.GetOrAddScript(label, roslynHash, variant, new Lazy<ICollectibleScript>(compile)), () =>
            {
                lock (cfg)
                {
                    if (cfg.AutoReferences)
                    {
                        ApplyAutoRef(cfg, arguments.Values, false);
                    }
                }

                return CompileScript(Describe(configuration, label, roslynHash), expression, BuildOptions(cfg), idic, mode, policy);
            }, globals);
        }

        /// <summary>
        /// Runs and compiles a linq-query
        /// </summary>
        /// <param name="configuration">the configuration that is used for compiling the provided linq-query</param>
        /// <param name="label">the label of the script: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="target">the target object on which to run the query</param>
        /// <param name="nameOfTarget">the name of the parameter holding the target-object</param>
        /// <param name="expression">the expression to run on the target object</param>
        /// <param name="arguments">arguments for the query. each property of the given object will lead to a parameter of the resulting method</param>
        /// <param name="serviceProvider">optional service-provider the script may resolve services from through <c>Inject&lt;T&gt;()</c>. Pass a scope, not the root provider, or scoped services stay unreachable</param>
        /// <returns>the result of the compiled and executed method</returns>
        public static object RunLinqQuery(string configuration, object target, string nameOfTarget, string label, string expression, IDictionary<string, object> arguments, IServiceProvider serviceProvider = null)
        {
            return RunLinqQuery(configuration, target, nameOfTarget, label, expression, arguments, serviceProvider, NativeScriptMode.Compile);
        }

        /// <summary>
        /// Runs a linq-query on a target object, compiled or translated directly into an expression tree
        /// </summary>
        /// <param name="configuration">the configuration that is used for compiling the provided linq-query</param>
        /// <param name="target">the target object on which to run the query</param>
        /// <param name="nameOfTarget">the name of the parameter holding the target-object</param>
        /// <param name="label">the label of the script: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression to run on the target object</param>
        /// <param name="arguments">arguments for the query. each property of the given object will lead to a parameter of the resulting method</param>
        /// <param name="serviceProvider">optional service-provider the script may resolve services from through <c>Inject&lt;T&gt;()</c>. Pass a scope, not the root provider, or scoped services stay unreachable</param>
        /// <param name="mode">how the script is run</param>
        /// <returns>the result of the executed script</returns>
        public static object RunLinqQuery(string configuration, object target, string nameOfTarget, string label, string expression, IDictionary<string, object> arguments, IServiceProvider serviceProvider, NativeScriptMode mode)
        {
            return RunLinqQuery(configuration, target, nameOfTarget, label, expression, arguments, serviceProvider, mode, null);
        }

        /// <summary>
        /// Runs a linq-query on a target object, translated directly into an expression tree and checked against a policy
        /// </summary>
        /// <param name="configuration">the configuration that is used for compiling the provided linq-query</param>
        /// <param name="target">the target object on which to run the query</param>
        /// <param name="nameOfTarget">the name of the parameter holding the target-object</param>
        /// <param name="label">the label of the script: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression to run on the target object</param>
        /// <param name="arguments">arguments for the query. each property of the given object will lead to a parameter of the resulting method</param>
        /// <param name="serviceProvider">optional service-provider the script may resolve services from through <c>Inject&lt;T&gt;()</c>. Pass a scope, not the root provider, or scoped services stay unreachable</param>
        /// <param name="mode">how the script is run</param>
        /// <param name="policy">the policy the script must keep. It must be locked, and it needs a direct mode (DirectOnly or
        /// PreferDirect): a checked script never falls back to compiling, a script that cannot be translated fails with
        /// <see cref="NotTranslatableException"/>, one that uses something denied with <see cref="ScriptSecurityException"/></param>
        /// <returns>the result of the executed script</returns>
        public static object RunLinqQuery(string configuration, object target, string nameOfTarget, string label, string expression, IDictionary<string, object> arguments, IServiceProvider serviceProvider, NativeScriptMode mode, ScriptingPolicy policy)
        {
            mode = CheckPolicyMode(mode, policy);
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            string roslynHash = GetFlatString(expression);
            var dic = new ExpandoObject();
            var idic = dic as IDictionary<string, object>;
            idic[nameOfTarget] = target;
            foreach (var argument in arguments)
            {
                idic[argument.Key] = argument.Value;
            }

            var globals = new NativeScriptObjectHelper { Global = idic, ServiceProvider = serviceProvider };
            string variant = Variant(expression, idic, mode, policy);
            return RunCompiled(configuration, compile => cfg.GetOrAddScript(label, roslynHash, variant, new Lazy<ICollectibleScript>(compile)), () =>
            {
                lock (cfg)
                {
                    if (cfg.AutoReferences)
                    {
                        ApplyAutoRef(cfg, arguments.Values, false);
                        ApplyAutoRef(cfg, new[] { target }, true);
                    }
                }

                return CompileScript(Describe(configuration, label, roslynHash), expression, BuildOptions(cfg), idic, mode, policy);
            }, globals);
        }

        public static T RunCustomCode<T, TInput>(string configuration, TInput target, string label, string expression)
        {
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            string roslynHash = GetFlatString(expression);
            return (T)RunCompiled(configuration, compile => cfg.GetOrAddScript($"#{label}", roslynHash, new Lazy<ICollectibleScript>(compile)), () =>
            {
                lock (cfg)
                {
                    if (cfg.AutoReferences)
                    {
                        ApplyAutoRef(cfg, new object[] { target }, true);
                    }
                }

                return CollectibleScript<object>.Compile(expression, BuildOptions(cfg), typeof(NativeScriptObjectHelper), Describe(configuration, $"#{label}", roslynHash));
            }, target);
        }

        /// <summary>
        /// Compiles an expression from c# code
        /// </summary>
        /// <typeparam name="T">the expected expression-type</typeparam>
        /// <param name="configuration">the configuration name to use for the given expression</param>
        /// <param name="label">the label of the expression: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression as string</param>
        /// <returns>an Expression object</returns>
        public static Expression<T> CompileExpression<T>(string configuration, string label, string expression)
        {
            return CompileExpression<T>(configuration, label, expression, NativeScriptMode.Compile);
        }

        /// <summary>
        /// Builds an expression from c# code, compiled or translated directly
        /// </summary>
        /// <typeparam name="T">the expected expression-type</typeparam>
        /// <param name="configuration">the configuration name to use for the given expression</param>
        /// <param name="label">the label of the expression: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression as string</param>
        /// <param name="mode">how the code is run</param>
        /// <returns>an Expression object</returns>
        public static Expression<T> CompileExpression<T>(string configuration, string label, string expression, NativeScriptMode mode)
        {
            return CompileExpression<T>(configuration, label, expression, mode, null);
        }

        /// <summary>
        /// Builds an expression from c# code, translated directly and checked against a policy
        /// </summary>
        /// <typeparam name="T">the expected expression-type</typeparam>
        /// <param name="configuration">the configuration name to use for the given expression</param>
        /// <param name="label">the label of the expression: a changed text under the same label replaces the previous version. May be null</param>
        /// <param name="expression">the expression as string</param>
        /// <param name="mode">how the code is run</param>
        /// <param name="policy">the policy the script must keep. It must be locked, and it needs a direct mode (DirectOnly or
        /// PreferDirect): a checked script never falls back to compiling, a script that cannot be translated fails with
        /// <see cref="NotTranslatableException"/>, one that uses something denied with <see cref="ScriptSecurityException"/></param>
        /// <returns>an Expression object</returns>
        public static Expression<T> CompileExpression<T>(string configuration, string label, string expression, NativeScriptMode mode, ScriptingPolicy policy)
        {
            mode = CheckPolicyMode(mode, policy);
            var cfg = configurations.GetOrAdd(configuration, new NativeConfiguration());
            string roslynHash = GetFlatString(expression);
            string variant = mode == NativeScriptMode.Compile ? null : $"D{(int)mode}{PolicyKey(policy)}";
            return (Expression<T>)RunCompiled(configuration, compile => cfg.GetOrAddExpressionBuilder(label, roslynHash, variant, new Lazy<ICollectibleScript>(compile)), () =>
            {
                lock (cfg)
                {
                    if (cfg.AutoReferences)
                    {
                        ApplyAutoRef(cfg, typeof(T), true);
                    }
                }

                var options = BuildOptions(cfg);
                string description = Describe(configuration, label, roslynHash);
                if (mode != NativeScriptMode.Compile)
                {
                    try
                    {
                        return ScriptTranslator.Translate(ScriptTranslator.CreateCompilation<Expression<T>>(expression, options, null), null, typeof(Expression<T>), description, policy);
                    }
                    catch (NotTranslatableException ex) when (mode == NativeScriptMode.PreferDirect)
                    {
                        LogEnvironment.LogEvent($"Expression {description} is compiled, it cannot be built directly: {ex.Message}", LogSeverity.Report, "Scripting");
                    }
                }

                return CollectibleScript<Expression<T>>.Compile(expression, options, null, description);
            }, null);
        }

        /// <summary>
        /// Gets the statistics of one configuration, to observe the memory taken by compiled scripts
        /// </summary>
        /// <param name="configuration">the configuration name</param>
        /// <returns>the numbers of cached scripts and expression builders, or null when the configuration is unknown</returns>
        public static (int Scripts, int ExpressionBuilders)? GetCacheStatistics(string configuration)
        {
            return configurations.TryGetValue(configuration, out var cfg)
                ? (cfg.CachedScripts, cfg.CachedExpressionBuilders)
                : null;
        }

        /// <summary>
        /// Sets how many compiled scripts (and, separately, expression builders) a configuration keeps at most
        /// </summary>
        /// <param name="configuration">the configuration name</param>
        /// <param name="capacity">the maximum number of cached entries</param>
        public static void SetCacheCapacity(string configuration, int capacity)
        {
            configurations.GetOrAdd(configuration, new NativeConfiguration()).Capacity = capacity;
        }

        /// <summary>
        /// Runs a cached script. A script that leaves the cache between the lookup and its start refuses to run; the
        /// next lookup then compiles it anew. When the cache is too small for the scripts in use, that can repeat -
        /// after the second miss the script runs once on a private compilation, so every call completes
        /// </summary>
        /// <param name="configuration">the configuration, for the log</param>
        /// <param name="lookup">gets the cached entry, compiling through the given function when it is missing</param>
        /// <param name="compile">compiles the script</param>
        /// <param name="globals">the globals-object of the script</param>
        /// <returns>the value the script yields</returns>
        private static object RunCompiled(string configuration, Func<Func<ICollectibleScript>, Lazy<ICollectibleScript>> lookup, Func<ICollectibleScript> compile, object globals)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (lookup(compile).Value.TryRun(globals, out var retVal))
                {
                    return retVal;
                }
            }

            WarnCacheTooSmall(configuration);
            var privateScript = compile();
            try
            {
                if (!privateScript.TryRun(globals, out var retVal))
                {
                    throw new InvalidOperationException($"The private compilation of script {privateScript.Description} refused to run.");
                }

                return retVal;
            }
            finally
            {
                privateScript.Retire();
            }
        }

        /// <summary>
        /// Says, at most once a minute per configuration, that scripts leave the cache before they can run
        /// </summary>
        private static void WarnCacheTooSmall(string configuration)
        {
            long now = Environment.TickCount64;
            string key = configuration ?? string.Empty;
            long last = lastCacheWarnings.GetOrAdd(key, long.MinValue);
            if ((last == long.MinValue || now - last >= 60000) && lastCacheWarnings.TryUpdate(key, now, last))
            {
                LogEnvironment.LogEvent($"Scripts of native-script configuration '{configuration}' leave the cache before they can run; they are compiled privately. The cache capacity is too small for the number of scripts in use (see NativeScriptHelper.SetCacheCapacity).", LogSeverity.Warning, "Scripting");
            }
        }

        /// <summary>
        /// Builds the compiler options of a configuration
        /// </summary>
        private static ScriptOptions BuildOptions(NativeConfiguration cfg)
        {
            lock (cfg)
            {
                return ScriptOptions.Default
                    .WithImports(cfg.Usings.Union(new[] { "System", "System.Linq", "System.Collections.Generic" }))
                    .WithReferences(
                        new[]
                        {
                            typeof(FileStyleUriParser).Assembly, typeof(Action).Assembly,
                            AssemblyResolver.FindAssemblyByName("System.Linq"),
                            AssemblyResolver.FindAssemblyByName("Microsoft.CSharp")
                        }.Union(from t in cfg.References select AssemblyResolver.FindAssemblyByName(t)).ToArray())
                    .WithOptimizationLevel(OptimizationLevel.Release);
            }
        }

        /// <summary>
        /// Gets the variant of a script for the types of the values it reads through Global
        /// </summary>
        private static string Variant(string expression, IDictionary<string, object> values, NativeScriptMode mode, ScriptingPolicy policy)
        {
            string signature = GlobalAccessRewriter.GetSignature(expression, values);
            string retVal = signature.Length == 0 ? null : GetFlatString(signature);
            return mode == NativeScriptMode.Compile ? retVal : $"D{(int)mode}{PolicyKey(policy)}{retVal}";
        }

        /// <summary>
        /// The part of the cache key that names the policy a script was checked against: the same text under another
        /// policy is another entry, it is never taken from the cache unchecked
        /// </summary>
        private static string PolicyKey(ScriptingPolicy policy)
        {
            return policy == null ? null : $"P{policy.Identity:N}";
        }

        /// <summary>
        /// A policy is only enforced on directly translated scripts, and never with a fallback to compiling
        /// </summary>
        /// <returns>the mode to run with: DirectOnly when there is a policy, otherwise the given one</returns>
        private static NativeScriptMode CheckPolicyMode(NativeScriptMode mode, ScriptingPolicy policy)
        {
            if (policy == null)
            {
                return mode;
            }

            if (mode == NativeScriptMode.Compile)
            {
                throw new ArgumentException("A policy can only be enforced on scripts that are translated directly; use NativeScriptMode.DirectOnly.", nameof(mode));
            }

            if (!policy.Locked)
            {
                throw new ArgumentException("The policy must be locked (ScriptingPolicy.Lock()): cached scripts were checked against it as it was.", nameof(policy));
            }

            return NativeScriptMode.DirectOnly;
        }

        /// <summary>
        /// Builds a script the way the mode says: translated directly, compiled, or translated with compiling as fallback
        /// </summary>
        private static ICollectibleScript CompileScript(string description, string expression, ScriptOptions options, IDictionary<string, object> values, NativeScriptMode mode, ScriptingPolicy policy)
        {
            if (mode == NativeScriptMode.Compile)
            {
                return CompileWithTypedGlobals(description, expression, options, values);
            }

            var prepared = PrepareTypedGlobals(description, expression, options, values);
            try
            {
                return ScriptTranslator.Translate(DirectCompilation(description, expression, options, prepared), typeof(NativeScriptObjectHelper), typeof(object), description, policy);
            }
            catch (NotTranslatableException ex) when (mode == NativeScriptMode.PreferDirect)
            {
                LogEnvironment.LogEvent($"Script {description} is compiled, it cannot run directly: {ex.Message}", LogSeverity.Report, "Scripting");
            }

            return CompilePrepared(description, expression, options, prepared);
        }

        /// <summary>
        /// Picks the compilation to translate: the one with typed Global-reads, unless it has errors
        /// </summary>
        private static Compilation DirectCompilation(string description, string expression, ScriptOptions options, GlobalAccessRewriter.PreparedScript prepared)
        {
            if (prepared == null)
            {
                return ScriptTranslator.CreateCompilation<object>(expression, options, typeof(NativeScriptObjectHelper));
            }

            if (prepared.Typed != null)
            {
                var errors = prepared.Typed.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
                if (errors.Length == 0)
                {
                    return prepared.Typed;
                }

                LogEnvironment.LogEvent($"Script {description} does not compile with typed Global-reads; it uses them through dynamic: {errors[0]}", LogSeverity.Report, "Scripting");
            }

            return prepared.Original;
        }

        /// <summary>
        /// Compiles a script with typed reads of Global (see <see cref="GlobalAccessRewriter"/>). When that is not
        /// possible, the script is compiled unchanged and keeps reading Global through dynamic
        /// </summary>
        private static ICollectibleScript CompileWithTypedGlobals(string description, string expression, ScriptOptions options, IDictionary<string, object> values)
        {
            return CompilePrepared(description, expression, options, PrepareTypedGlobals(description, expression, options, values));
        }

        /// <summary>
        /// Prepares the compilations with and without typed Global-reads; null when that fails
        /// </summary>
        private static GlobalAccessRewriter.PreparedScript PrepareTypedGlobals(string description, string expression, ScriptOptions options, IDictionary<string, object> values)
        {
            try
            {
                return GlobalAccessRewriter.Prepare(expression, options, values);
            }
            catch (Exception ex)
            {
                LogEnvironment.LogEvent($"Typing the Global-reads of script {description} failed; it is compiled unchanged, using dynamic: {ex.OutlineException()}", LogSeverity.Warning, "Scripting");
                return null;
            }
        }

        /// <summary>
        /// Compiles a prepared script: with typed Global-reads when they compile, otherwise unchanged
        /// </summary>
        private static ICollectibleScript CompilePrepared(string description, string expression, ScriptOptions options, GlobalAccessRewriter.PreparedScript prepared)
        {
            if (prepared?.Typed != null)
            {
                try
                {
                    return CollectibleScript<object>.Compile(prepared.Typed, description);
                }
                catch (CompilationErrorException ex)
                {
                    LogEnvironment.LogEvent($"Script {description} does not compile with typed Global-reads; it is compiled unchanged, using dynamic: {ex.Message}", LogSeverity.Report, "Scripting");
                }
            }

            return prepared != null
                ? CollectibleScript<object>.Compile(prepared.Original, description)
                : CollectibleScript<object>.Compile(expression, options, typeof(NativeScriptObjectHelper), description);
        }

        /// <summary>
        /// Describes a script for the log
        /// </summary>
        private static string Describe(string configuration, string label, string roslynHash)
        {
            return $"{configuration ?? "(default)"}/{(string.IsNullOrEmpty(label) ? roslynHash.Substring(0, 12) : label)}";
        }

        /// <summary>
        /// Creates a hash of the given method-text
        /// </summary>
        /// <param name="text">the generated method code</param>
        /// <returns>a unique hash-code (sha256) identifying the generated method uniquely</returns>
        private static string GetFlatString(string text)
        {
            byte[] bytes = Encoding.Unicode.GetBytes(text);
            byte[] hash = SHA256.HashData(bytes);
            StringBuilder hashString = new StringBuilder();
            foreach (byte x in hash)
            {
                hashString.AppendFormat("{0:x2}", x);
            }

            return hashString.ToString();
        }

        /// <summary>
        /// Gets the friendly name of any type that can be used as parameter of a method
        /// </summary>
        /// <param name="type">the runtime type that is provided from the scripting</param>
        /// <returns>the friendly name that is accepted for compilation</returns>
        public static string GetFriendlyName(this Type type)
        {
            if (type == typeof(int))
                return "int";
            else if (type == typeof(short))
                return "short";
            else if (type == typeof(byte))
                return "byte";
            else if (type == typeof(bool))
                return "bool";
            else if (type == typeof(long))
                return "long";
            else if (type == typeof(float))
                return "float";
            else if (type == typeof(double))
                return "double";
            else if (type == typeof(decimal))
                return "decimal";
            else if (type == typeof(string))
                return "string";
            else if (type == typeof(ObjectLiteral))
            {
                return "dynamic";
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() != typeof(Nullable<>))
                return $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(GetFriendlyName).ToArray())}>";
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
                return $"{GetFriendlyName(type.GetGenericArguments().First())}?";
            else
            {
                if (type.Assembly.IsDynamic)
                {
                    return GetFriendlyName(type.BaseType);
                }

                return type.Name;
            }
        }

        /// <summary>
        /// Applies required references and usings to the given native-script configuration
        /// </summary>
        /// <param name="cfg">the script configuration on which to add required references</param>
        /// <param name="scriptObjects">the objects that will be passed to the script</param>
        /// <param name="usings">indicates whether to apply also the usings on the given configuration</param>
        private static void ApplyAutoRef(NativeConfiguration cfg, ICollection<object> scriptObjects, bool usings)
        {
            
            foreach (var obj in scriptObjects)
            {
                if (obj != null)
                {
                    
                    var contextType = obj.GetType();
                    ApplyAutoRef(cfg, contextType, usings);
                }
            }
        }

        /// <summary>
        /// Adds References and usings to the given native-script configuration, that are required to interact with a specific type
        /// </summary>
        /// <param name="cfg">the native configuration object</param>
        /// <param name="contextType">the context-type</param>
        /// <param name="usings">indicates whether to add usings as well</param>
        private static void ApplyAutoRef(NativeConfiguration cfg, Type contextType, bool usings)
        {
            var sysAssembly = typeof(object).Assembly.FullName;
            List<Type> allTheTypes = new List<Type>();
            while (contextType != null && contextType != typeof(object))
            {
                var ass = contextType.Assembly;

                if (!ass.IsDynamic)
                {
                    allTheTypes.Add(contextType);
                }

                var ifs = contextType.GetInterfaces();
                var bt = contextType.BaseType;
                allTheTypes.AddRange(ifs.Where(n => !n.Assembly.IsDynamic));
                contextType = bt;
            }

            //if (assemblyName != sysAssembly)
            foreach (var t in allTheTypes)
            {
                var nameSpace = t.Namespace;
                var assemblyName = t.Assembly.FullName;
                lock (cfg)
                {

                    if (assemblyName != sysAssembly && !cfg.References.Contains(assemblyName) && !string.IsNullOrEmpty(assemblyName))
                    {
                        cfg.AddReference(assemblyName);
                    }

                    if (usings && !cfg.Usings.Contains(nameSpace) && !string.IsNullOrEmpty(nameSpace))
                    {
                        cfg.AddUsing(nameSpace);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Globals-object of every roslyn-script compiled by the <see cref="NativeScriptHelper"/>. Roslyn puts each
    /// public member of this type directly into the script-scope — that is why a script writes <c>Global.Db</c>,
    /// and why <see cref="Inject{T}"/> is callable without any prefix.
    /// </summary>
    public class NativeScriptObjectHelper
    {
        /// <summary>Gets or sets the named values handed to the script (addressed as <c>Global.Xyz</c>).</summary>
        public dynamic Global { get; set; }

        /// <summary>
        /// Gets or sets the service-provider a script resolves services from. Set by whoever runs the script;
        /// null when the calling context has none.
        /// </summary>
        public IServiceProvider ServiceProvider { get; set; }

        /// <summary>
        /// Resolves a service from the executing context, e.g.
        /// <c>Inject&lt;IGlobalSettings&lt;MyOptions&gt;&gt;()</c>. Throws when no provider was supplied or the
        /// service is not registered — a script silently continuing with null would fail further down, at a
        /// place that no longer names the service that was actually missing.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The returned instance belongs to the surrounding scope. Never dispose it and never wrap it in a
        /// <c>using</c>: that would tear down a service (a DbContext, say) the caller still relies on. Note also
        /// that scoped services are only resolvable when the caller passed a scope rather than the root provider.
        /// </para>
        /// <para>
        /// <b>Do not inject a DbContext directly.</b> The scope handed in is the caller's own — under Blazor that
        /// is the circuit, so the context would be the very instance the running UI is working with, and a script
        /// enumerating while the page renders hits "a second operation was started on this context". Inject the
        /// <c>IDbContextFactory&lt;T&gt;</c> instead and open a context per operation. Services that already use
        /// the factory internally are unproblematic — the caveat is about pulling the context itself, and about
        /// services that still take one through their constructor.
        /// </para>
        /// </remarks>
        /// <typeparam name="T">the service-type to resolve</typeparam>
        /// <returns>the resolved service</returns>
        public T Inject<T>()
        {
            if (ServiceProvider == null)
            {
                throw new InvalidOperationException($"Unable to inject {typeof(T)}: the executing context did not provide a service-provider.");
            }

            if (ServiceProvider.GetService(typeof(T)) is not T retVal)
            {
                throw new InvalidOperationException($"Unable to inject {typeof(T)}: no such service is registered in the current scope.");
            }

            return retVal;
        }

        /// <summary>
        /// Reads a value handed to the script, without dynamic binding. The compiler rewrites typed reads of
        /// <c>Global.X</c> into calls of this method (see <see cref="Collectible.GlobalAccessRewriter"/>), so a script
        /// does not need the C# runtime binder for them.
        /// </summary>
        /// <param name="name">the name of the value</param>
        /// <returns>the value</returns>
        /// <exception cref="KeyNotFoundException">no value of that name was handed to the script</exception>
        public object GetGlobalArgument(string name)
        {
            object store = Global;
            if (store is IDictionary<string, object> values)
            {
                return values.TryGetValue(name, out var retVal)
                    ? retVal
                    : throw new KeyNotFoundException($"No value named '{name}' was handed to the script.");
            }

            throw new InvalidOperationException($"Unable to read '{name}': the values of the script are not held in a dictionary.");
        }

        /// <summary>
        /// Same as <see cref="Inject{T}"/>, but yields the default-value instead of throwing when the service is
        /// unavailable. For optional dependencies a script can do without.
        /// </summary>
        /// <typeparam name="T">the service-type to resolve</typeparam>
        /// <returns>the resolved service, or the default-value of <typeparamref name="T"/></returns>
        public T InjectOrDefault<T>()
        {
            return ServiceProvider?.GetService(typeof(T)) is T retVal ? retVal : default;
        }
    }
}
