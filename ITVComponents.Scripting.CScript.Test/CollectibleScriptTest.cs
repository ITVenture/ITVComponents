using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading.Tasks;
using ITVComponents.Scripting.CScript.Core.Native;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Scripting.CScript.Test
{
    /// <summary>
    /// Roslyn-Skripte in entladbaren Ladekontexten: der Code ausgemusterter Skripte wird wieder frei - auch bei
    /// dynamic (Global.X), bei Expression-Trees und bei Typen aus Modul-Kontexten.
    /// </summary>
    [TestClass]
    public class CollectibleScriptTest
    {
        public TestContext TestContext { get; set; }

        private static ScriptOptions Options(params MetadataReference[] extra)
            => ScriptOptions.Default
                .WithImports("System", "System.Linq", "System.Collections.Generic", "System.Linq.Expressions")
                .WithReferences(typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(Expression).Assembly,
                    typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly, typeof(ExpandoObject).Assembly,
                    typeof(NativeScriptObjectHelper).Assembly)
                .AddReferences(extra)
                .WithOptimizationLevel(OptimizationLevel.Release);

        private static NativeScriptObjectHelper Globals(IDictionary<string, object> values = null, IServiceProvider services = null)
        {
            IDictionary<string, object> global = new ExpandoObject();
            foreach (var value in values ?? new Dictionary<string, object>())
            {
                global[value.Key] = value.Value;
            }

            return new NativeScriptObjectHelper { Global = global, ServiceProvider = services };
        }

        private static bool WaitForCollection(WeakReference reference)
        {
            for (int i = 0; i < 20 && reference.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            return !reference.IsAlive;
        }

        private static int LoadedContextsOf(string configuration)
        {
            for (int i = 0; i < 5; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            return AssemblyLoadContext.All.OfType<CollectibleScriptLoadContext>().Count(c => c.Name.Contains(configuration));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (TResult Result, WeakReference Context) RunOnce<TResult>(string code, NativeScriptObjectHelper globals, ScriptOptions options = null)
        {
            var script = CollectibleScript<TResult>.Compile(code, options ?? Options(), typeof(NativeScriptObjectHelper), "test");
            var result = script.Run(globals);
            script.Retire();
            return (result, script.LoadContextReference);
        }

        [TestMethod]
        public void PurgeIsAvailableForThisRuntime()
        {
            Assert.IsTrue(DynamicBinderPurge.IsAvailable,
                "Die Tabellen von Microsoft.CSharp sehen anders aus als erwartet - Skripte mit dynamic wuerden nie entladen.");
        }

        /// <summary>
        /// Wird nach einem Runtime-Update rot: dann die internen Tabellen von Microsoft.CSharp neu vergleichen (z.B. mit
        /// ilspycmd dekompilieren) und die Version in DynamicBinderPurge.VerifiedBinderVersions eintragen.
        /// </summary>
        [TestMethod]
        public void BinderVersionIsVerified()
        {
            Assert.IsTrue(DynamicBinderPurge.IsVerifiedVersion,
                $"Microsoft.CSharp {DynamicBinderPurge.BinderFileVersion} ist nicht geprueft (geprueft: {string.Join(", ", DynamicBinderPurge.VerifiedBinderVersions)}).");
        }

        /// <summary>Ein Skript ohne Global-Zugriffe und eines mit Typisierung laufen beide ueber die vorbereitete Compilation.</summary>
        [TestMethod]
        public void PreparedCompilation_IsUsedForOriginalAndTyped()
        {
            var values = new Dictionary<string, object> { ["A"] = 20 };
            var plain = GlobalAccessRewriter.Prepare("return 22;", Options(), values);
            var typed = GlobalAccessRewriter.Prepare("return (int)Global.A + 22;", Options(), values);

            Assert.IsNull(plain.Typed);
            Assert.IsNotNull(typed.Typed);
            Assert.AreEqual(1, typed.TypedReads);
            var script = CollectibleScript<object>.Compile(typed.Typed, "prepared");
            try
            {
                Assert.AreEqual(42, script.Run(Globals(values)));
                Assert.IsFalse(script.UsesDynamic);
            }
            finally
            {
                script.Retire();
            }
        }

        [TestMethod]
        public void ReturnStatementAndTrailingExpression_YieldTheirValue()
        {
            var (returned, ctx1) = RunOnce<object>("return 1 + 1;", Globals());
            var (trailing, ctx2) = RunOnce<object>("40 + 2", Globals());

            Assert.AreEqual(2, returned);
            Assert.AreEqual(42, trailing);
            Assert.IsTrue(WaitForCollection(ctx1), "Kontext des ersten Skripts nicht freigegeben.");
            Assert.IsTrue(WaitForCollection(ctx2), "Kontext des zweiten Skripts nicht freigegeben.");
        }

        /// <summary>Global.X ist dynamic: der Binder legt die Skriptklasse in seine statische Symboltabelle.</summary>
        [TestMethod]
        public void DynamicGlobalAccess_Unloads()
        {
            var (result, ctx) = RunOnce<object>("return (int)Global.Factor * 2;", Globals(new Dictionary<string, object> { ["Factor"] = 21 }));

            Assert.AreEqual(42, result);
            Assert.IsTrue(WaitForCollection(ctx), "dynamic haelt den Skript-Kontext fest.");
        }

        [TestMethod]
        public void DynamicWithoutGlobals_Unloads()
        {
            var (result, ctx) = RunOnce<object>("dynamic d = 41; return d + 1;", Globals());

            Assert.AreEqual(42, result);
            Assert.IsTrue(WaitForCollection(ctx));
        }

        /// <summary>
        /// Ein anonymer Typ des Skripts durch dynamic: landet als eigener Typ (samt InternalsVisibleTo-Pruefung) im Binder.
        /// </summary>
        [TestMethod]
        public void AnonymousTypeThroughDynamic_Unloads()
        {
            var (result, ctx) = RunOnce<object>("dynamic a = new { Value = 42, Items = new List<int> { 1 } }; return a.Value + a.Items.Count - 1;", Globals());

            Assert.AreEqual(42, result);
            Assert.IsTrue(WaitForCollection(ctx));
        }

        /// <summary>Nach dem Bereinigen bindet dynamic weiter korrekt - auch bei einem neuen Skript mit gleichem Klassennamen.</summary>
        [TestMethod]
        public void BinderKeepsWorkingAfterPurges()
        {
            for (int i = 0; i < 20; i++)
            {
                var (result, ctx) = RunOnce<object>($"dynamic d = new {{ V = {i} }}; return (int)Global.Offset + d.V;",
                    Globals(new Dictionary<string, object> { ["Offset"] = 100 }));
                Assert.AreEqual(100 + i, result);
                Assert.IsTrue(WaitForCollection(ctx), $"Durchgang {i}: Kontext nicht freigegeben.");
            }

            dynamic plain = new ExpandoObject();
            plain.X = 5;
            Assert.AreEqual(6, (int)plain.X + 1, "dynamic ausserhalb von Skripten funktioniert nach dem Bereinigen nicht mehr.");
        }

        [TestMethod]
        public void Inject_ResolvesFromTheGivenProvider()
        {
            var services = new SingleServiceProvider(typeof(string), "hallo");

            var (result, ctx) = RunOnce<object>("return Inject<string>() + \"!\";", Globals(services: services));

            Assert.AreEqual("hallo!", result);
            Assert.IsTrue(WaitForCollection(ctx));
        }

        /// <summary>
        /// Der Fall von CompileExpression/LinqFilter: der Expression-Tree verweist nur auf System-Typen und bleibt
        /// nutzbar, obwohl der Code, der ihn gebaut hat, schon entladen ist.
        /// </summary>
        [TestMethod]
        public void ExpressionTree_OutlivesTheUnloadedScript()
        {
            var (expression, ctx) = RunOnce<Expression<Func<int, bool>>>("x => x > 3", Globals());

            Assert.IsTrue(WaitForCollection(ctx), "Der Expression-Tree haelt den Skript-Kontext fest.");
            var compiled = expression.Compile();
            Assert.IsTrue(compiled(5));
            Assert.IsFalse(compiled(2));
        }

        [TestMethod]
        public void RetiredScript_RefusesToStart()
        {
            var script = CollectibleScript<object>.Compile("return 1;", Options(), typeof(NativeScriptObjectHelper), "test");
            script.Retire();

            Assert.IsFalse(script.TryRun(Globals(), out _));
            Assert.ThrowsExactly<ObjectDisposedException>(() => script.Run(Globals()));
        }

        /// <summary>
        /// Die Grenze des Ansatzes: haelt der Aufrufer ein Objekt eines Skript-Typs (hier ein anonymer Typ), bleibt
        /// der Kontext geladen, bis er es loslaesst.
        /// </summary>
        [TestMethod]
        public void HeldObjectOfAScriptType_PinsTheContextUntilReleased()
        {
            var holder = new Holder();
            var ctx = RunAndKeep(holder);

            Assert.IsFalse(WaitForCollection(ctx), "Kontext trotz gehaltenem Objekt freigegeben?");

            holder.Value = null;
            Assert.IsTrue(WaitForCollection(ctx), "Kontext nach dem Loslassen nicht freigegeben.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RunAndKeep(Holder holder)
        {
            var (result, ctx) = RunOnce<object>("return new { A = 1 };", Globals());
            holder.Value = result;
            return ctx;
        }

        /// <summary>
        /// Typ-Identitaet mit einem Modul-Kontext: das Skript muss auf die bereits geladene Modul-Assembly verweisen,
        /// sonst scheitert der Cast trotz gleichem Namen (oder die Assembly wird gar nicht gefunden).
        /// </summary>
        [TestMethod]
        public void TypeFromAModuleContext_IsTheSameType()
        {
            byte[] image = CompileModule();
            var moduleContext = new AssemblyLoadContext($"test-module-{Guid.NewGuid():N}", isCollectible: false);
            var moduleAssembly = moduleContext.LoadFromStream(new MemoryStream(image));
            object payload = Activator.CreateInstance(moduleAssembly.GetType("TestModule.Payload", true));
            payload.GetType().GetProperty("Value").SetValue(payload, 42);

            var (typed, ctx1) = RunOnce<object>("return Inject<TestModule.Payload>().Value;",
                Globals(services: new SingleServiceProvider(payload.GetType(), payload)),
                Options(MetadataReference.CreateFromImage(image)));
            var (viaDynamic, ctx2) = RunOnce<object>("return ((TestModule.Payload)Global.P).Value;",
                Globals(new Dictionary<string, object> { ["P"] = payload }),
                Options(MetadataReference.CreateFromImage(image)));

            Assert.AreEqual(42, typed);
            Assert.AreEqual(42, viaDynamic);
            Assert.IsTrue(WaitForCollection(ctx1));
            Assert.IsTrue(WaitForCollection(ctx2));
        }

        /// <summary>Der Kern: viele verschiedene Skripte ueber den NativeScriptHelper, der Puffer bleibt begrenzt, der Rest wird frei.</summary>
        [TestMethod]
        public void NativeScriptHelper_ManyDistinctScripts_KeepOnlyTheCacheLoaded()
        {
            const int count = 200;
            const int capacity = 10;
            string configuration = $"COLLECT-{Guid.NewGuid():N}";
            NativeScriptHelper.SetCacheCapacity(configuration, capacity);
            var watch = Stopwatch.StartNew();

            for (int i = 0; i < count; i++)
            {
                // Global.Base wird typisiert gelesen; das ausdrueckliche dynamic haelt den Weg ueber das Bereinigen im Test
                var result = NativeScriptHelper.RunLinqQuery(configuration, null, $"dynamic offset = {i}; return (int)Global.Base + offset;",
                    new Dictionary<string, object> { ["Base"] = 1000 });
                Assert.AreEqual(1000 + i, result);
            }

            watch.Stop();
            int loaded = LoadedContextsOf(configuration);
            TestContext.WriteLine($"{count} Skripte (Global typisiert, zusaetzlich dynamic) in {watch.ElapsedMilliseconds} ms ({watch.ElapsedMilliseconds / count} ms je Skript); danach geladen: {loaded}, im Puffer: {NativeScriptHelper.GetCacheStatistics(configuration)?.Scripts}");
            Assert.AreEqual(capacity, NativeScriptHelper.GetCacheStatistics(configuration)?.Scripts);
            Assert.AreEqual(capacity, loaded, "Es sind mehr Skripte geladen, als der Puffer haelt.");

            NativeScriptHelper.ResetNativeScripts(configuration);
            Assert.AreEqual(0, LoadedContextsOf(configuration), "Nach dem Reset sind noch Skripte geladen.");
        }

        [TestMethod]
        public void NativeScriptHelper_ExpressionsAndCustomCode_AreFreedAfterReset()
        {
            string configuration = $"COLLECT-{Guid.NewGuid():N}";
            for (int i = 0; i < 5; i++)
            {
                var expression = NativeScriptHelper.CompileExpression<Func<int, bool>>(configuration, $"E{i}", $"x => x > {i}");
                Assert.IsTrue(expression.Compile()(i + 1));
            }

            Assert.AreEqual(5, LoadedContextsOf(configuration));
            NativeScriptHelper.ResetNativeScripts(configuration);
            Assert.AreEqual(0, LoadedContextsOf(configuration));
        }

        /// <summary>Ausmustern waehrend parallel laufender Skripte: jedes Ergebnis stimmt, nichts bleibt haengen.</summary>
        [TestMethod]
        public void NativeScriptHelper_EvictionWhileRunningInParallel_StaysCorrect()
        {
            string configuration = $"COLLECT-{Guid.NewGuid():N}";
            NativeScriptHelper.SetCacheCapacity(configuration, 3);
            var errors = new System.Collections.Concurrent.ConcurrentBag<string>();

            Parallel.For(0, 400, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                int variant = i % 12;
                var result = NativeScriptHelper.RunLinqQuery(configuration, null,
                    $"System.Threading.Thread.Sleep(1); return (int)Global.Value * {variant};",
                    new Dictionary<string, object> { ["Value"] = i });
                if (!Equals(result, i * variant))
                {
                    errors.Add($"{i}: {result}");
                }
            });

            Assert.AreEqual(0, errors.Count, string.Join(", ", errors.Take(10)));
            NativeScriptHelper.ResetNativeScripts(configuration);
            Assert.AreEqual(0, LoadedContextsOf(configuration), "Nach dem Reset sind noch Skripte geladen.");
        }

        private static byte[] CompileModule()
        {
            var tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
            var references = tpa.Where(p => new[] { "System.Runtime.dll", "System.Private.CoreLib.dll", "netstandard.dll" }
                    .Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
                .Select(p => MetadataReference.CreateFromFile(p));
            var compilation = CSharpCompilation.Create($"TestModule{Guid.NewGuid():N}",
                new[] { CSharpSyntaxTree.ParseText("namespace TestModule { public class Payload { public int Value { get; set; } } }") },
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var stream = new MemoryStream();
            var emit = compilation.Emit(stream);
            Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            return stream.ToArray();
        }

        private sealed class Holder
        {
            public object Value { get; set; }
        }

        private sealed class SingleServiceProvider : IServiceProvider
        {
            private readonly Type type;
            private readonly object instance;

            public SingleServiceProvider(Type type, object instance)
            {
                this.type = type;
                this.instance = instance;
            }

            public object GetService(Type serviceType) => serviceType == type ? instance : null;
        }
    }
}
