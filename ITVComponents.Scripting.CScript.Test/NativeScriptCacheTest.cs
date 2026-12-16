using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using ITVComponents.Scripting.CScript.Core.Native;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Scripting.CScript.Test
{
    /// <summary>
    /// Der Puffer der kompilierten Skripte: gleicher Text heisst gleiche Kompilierung; was den Puffer verlaesst, wird
    /// ausgemustert (und sein Code entladen).
    /// </summary>
    /// <remarks>
    /// Frueher galt jeder zweite Aufruf mit demselben Label als Aenderung und leerte den ganzen Puffer. Jede
    /// neue Kompilierung kostet Zeit.
    /// </remarks>
    [TestClass]
    public class NativeScriptCacheTest
    {
        private static Lazy<ICollectibleScript> Script(FakeScript script = null)
            => new Lazy<ICollectibleScript>(() => script ?? new FakeScript());

        private static Lazy<ICollectibleScript> FailingScript()
            => new Lazy<ICollectibleScript>(() => throw new InvalidOperationException("Absicht"));

        private static int InMemoryAssemblies()
            => AppDomain.CurrentDomain.GetAssemblies().Count(a => !a.IsDynamic && a.Location.Length == 0);

        private static string UniqueConfiguration()
            => $"CACHETEST-{Guid.NewGuid():N}";

        [TestMethod]
        public void SameLabelAndText_KeepsTheCompiledScript()
        {
            var config = new NativeConfiguration();
            Lazy<ICollectibleScript> first = config.GetOrAddScript("A", "hash-a", Script());

            for (int i = 0; i < 5; i++)
            {
                Assert.AreSame(first.Value, config.GetOrAddScript("A", "hash-a", Script()).Value);
            }
        }

        [TestMethod]
        public void RepeatingOneLabel_KeepsTheOtherScripts()
        {
            var config = new NativeConfiguration();
            Lazy<ICollectibleScript> other = config.GetOrAddScript("B", "hash-b", Script());
            config.GetOrAddScript("A", "hash-a", Script());
            config.GetOrAddScript("A", "hash-a", Script());

            Assert.AreSame(other.Value, config.GetOrAddScript("B", "hash-b", Script()).Value);
        }

        [TestMethod]
        public void ChangedText_ReplacesOnlyTheScriptOfThatLabel_AndRetiresTheOldOne()
        {
            var config = new NativeConfiguration();
            var otherScript = new FakeScript();
            var originalScript = new FakeScript();
            config.GetOrAddScript("B", "hash-b", Script(otherScript)).Value.ToString();
            config.GetOrAddScript("A", "hash-a", Script(originalScript)).Value.ToString();

            ICollectibleScript changed = config.GetOrAddScript("A", "hash-a2", Script()).Value;

            Assert.AreNotSame(originalScript, changed);
            Assert.IsTrue(originalScript.Retired, "Die alte Fassung wurde nicht ausgemustert.");
            Assert.IsFalse(otherScript.Retired);
            Assert.AreSame(otherScript, config.GetOrAddScript("B", "hash-b", Script()).Value);
            Assert.AreNotSame(originalScript, config.GetOrAddScript("A", "hash-a", Script()).Value,
                "Die alte Fassung gehoert nicht mehr in den Puffer.");
        }

        /// <summary>Eine neue Referenz kann das Ergebnis jeder Kompilierung aendern - das bleibt ein Grund zum Leeren.</summary>
        [TestMethod]
        public void NewReference_ClearsTheCache_AndRetiresEverything()
        {
            var config = new NativeConfiguration();
            var first = new FakeScript();
            config.GetOrAddScript("A", "hash-a", Script(first)).Value.ToString();

            config.AddReference("Some.New.Assembly");

            Assert.AreNotSame(first, config.GetOrAddScript("A", "hash-a", Script()).Value);
            Assert.IsTrue(first.Retired);
        }

        /// <summary>
        /// Ein <see cref="Lazy{T}"/> behaelt seine Ausnahme. Ohne eigene Pruefung bliebe ein Fehlschlag gepuffert,
        /// auch wenn seine Ursache laengst behoben ist.
        /// </summary>
        [TestMethod]
        public void FailedCompilation_IsRetried()
        {
            var config = new NativeConfiguration();
            Lazy<ICollectibleScript> failed = config.GetOrAddScript("A", "hash-a", FailingScript());
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = failed.Value);

            var retry = new FakeScript();

            Assert.AreSame(retry, config.GetOrAddScript("A", "hash-a", Script(retry)).Value);
        }

        [TestMethod]
        public void FullCache_RetiresTheLeastRecentlyUsedScript()
        {
            var config = new NativeConfiguration { Capacity = 2 };
            var a = new FakeScript();
            var b = new FakeScript();
            config.GetOrAddScript(null, "hash-a", Script(a)).Value.ToString();
            config.GetOrAddScript(null, "hash-b", Script(b)).Value.ToString();
            config.GetOrAddScript(null, "hash-a", Script()).Value.ToString();

            config.GetOrAddScript(null, "hash-c", Script()).Value.ToString();

            Assert.AreEqual(2, config.CachedScripts);
            Assert.IsTrue(b.Retired, "Das am laengsten unbenutzte Skript wurde nicht ausgemustert.");
            Assert.IsFalse(a.Retired);
        }

        /// <summary>
        /// Faellt ein Skript aus dem Puffer, waehrend es noch kompiliert wird, muss es trotzdem ausgemustert werden -
        /// sonst wird sein Code nie entladen.
        /// </summary>
        [TestMethod]
        public void ScriptLeavingTheCacheWhileCompiling_IsRetiredOnceCompiled()
        {
            var config = new NativeConfiguration();
            var script = new FakeScript();
            Lazy<ICollectibleScript> pending = config.GetOrAddScript("A", "hash-a", Script(script));

            config.Reset(false);
            ICollectibleScript compiled = pending.Value;

            Assert.AreSame(script, compiled);
            Assert.IsTrue(script.Retired);
        }

        [TestMethod]
        public void RunningAnUnchangedScriptAgain_CompilesNothing()
        {
            string configuration = UniqueConfiguration();
            var noArguments = new Dictionary<string, object>();
            NativeScriptHelper.RunLinqQuery(configuration, "A", "return 1;", noArguments);
            NativeScriptHelper.RunLinqQuery(configuration, "B", "return 2;", noArguments);
            int before = InMemoryAssemblies();

            for (int i = 0; i < 6; i++)
            {
                Assert.AreEqual(1, NativeScriptHelper.RunLinqQuery(configuration, "A", "return 1;", noArguments));
                Assert.AreEqual(2, NativeScriptHelper.RunLinqQuery(configuration, "B", "return 2;", noArguments));
            }

            // kleiner ist erlaubt: ausgemusterte Skripte anderer Tests koennen inzwischen entladen sein
            Assert.IsTrue(InMemoryAssemblies() <= before);
        }

        /// <summary>Das, wofuer das Label da ist: eine angepasste Abfrage wirkt beim naechsten Lauf.</summary>
        [TestMethod]
        public void ChangedScriptText_TakesEffectOnTheNextRun()
        {
            string configuration = UniqueConfiguration();
            var noArguments = new Dictionary<string, object>();

            Assert.AreEqual(1, NativeScriptHelper.RunLinqQuery(configuration, "A", "return 1;", noArguments));
            Assert.AreEqual(2, NativeScriptHelper.RunLinqQuery(configuration, "A", "return 2;", noArguments));
        }

        [TestMethod]
        public void CompilingAnUnchangedExpressionAgain_CompilesNothing()
        {
            string configuration = UniqueConfiguration();
            NativeScriptHelper.CompileExpression<Func<int, bool>>(configuration, "A", "x => x > 0");
            int before = InMemoryAssemblies();

            for (int i = 0; i < 6; i++)
            {
                Expression<Func<int, bool>> expression =
                    NativeScriptHelper.CompileExpression<Func<int, bool>>(configuration, "A", "x => x > 0");
                Assert.IsTrue(expression.Compile()(1));
            }

            Assert.IsTrue(InMemoryAssemblies() <= before);
        }

        /// <summary>Ein wiederholtes Label hat frueher auch die Usings der Konfiguration verworfen.</summary>
        [TestMethod]
        public void RepeatedExpressionLabel_KeepsTheUsings()
        {
            string configuration = UniqueConfiguration();
            NativeScriptHelper.AddUsing(configuration, "System.Text");
            const string text = "x => new StringBuilder().Length == x";

            NativeScriptHelper.CompileExpression<Func<int, bool>>(configuration, "A", text);
            NativeScriptHelper.CompileExpression<Func<int, bool>>(configuration, "A", text);
            Expression<Func<int, bool>> changed = NativeScriptHelper.CompileExpression<Func<int, bool>>(
                configuration, "A", "x => new StringBuilder().Length != x");

            Assert.IsTrue(changed.Compile()(1));
        }

        private sealed class FakeScript : ICollectibleScript
        {
            public bool Retired { get; private set; }

            public string Description => "fake";

            public bool TryRun(object globals, out object result)
            {
                result = null;
                return !Retired;
            }

            public void Retire()
            {
                Retired = true;
            }
        }
    }
}
