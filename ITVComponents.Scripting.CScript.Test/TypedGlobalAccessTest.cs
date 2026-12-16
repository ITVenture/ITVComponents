using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Linq.Expressions;
using ITVComponents.Scripting.CScript.Core.Native;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Scripting.CScript.Test
{
    /// <summary>
    /// Typisierte Lesezugriffe auf Global: Global.X wird beim Kompilieren mit dem Laufzeittyp des Werts gelesen, damit
    /// das Skript den C#-Laufzeit-Binder (Microsoft.CSharp) nicht braucht. Wo das nicht sicher geht, bleibt dynamic.
    /// </summary>
    [TestClass]
    public class TypedGlobalAccessTest
    {
        private static ScriptOptions Options()
            => ScriptOptions.Default
                .WithImports("System", "System.Linq", "System.Collections.Generic")
                .WithReferences(typeof(object).Assembly, typeof(Enumerable).Assembly, typeof(Expression).Assembly,
                    typeof(Microsoft.CSharp.RuntimeBinder.Binder).Assembly, typeof(ExpandoObject).Assembly,
                    typeof(NativeScriptObjectHelper).Assembly)
                .WithOptimizationLevel(OptimizationLevel.Release);

        private static IDictionary<string, object> Values(params (string Name, object Value)[] values)
        {
            IDictionary<string, object> retVal = new ExpandoObject();
            foreach (var (name, value) in values)
            {
                retVal[name] = value;
            }

            return retVal;
        }

        /// <summary>Kompiliert wie der NativeScriptHelper: umgeschrieben, wenn moeglich, sonst unveraendert.</summary>
        private static (object Result, bool UsesDynamic, string Code) Run(string code, IDictionary<string, object> values, IServiceProvider services = null)
        {
            string typed = GlobalAccessRewriter.Rewrite(code, Options(), values, out var typedOptions, out _);
            var script = CollectibleScript<object>.Compile(typed ?? code, typed != null ? typedOptions : Options(), typeof(NativeScriptObjectHelper), "typed-test");
            try
            {
                var result = script.Run(new NativeScriptObjectHelper { Global = values, ServiceProvider = services });
                return (result, script.UsesDynamic, typed ?? code);
            }
            finally
            {
                script.Retire();
            }
        }

        [TestMethod]
        public void PublicTypes_AreReadTyped_WithoutDynamic()
        {
            var (result, usesDynamic, code) = Run("int a = Global.A; return a + Global.B.Length;", Values(("A", 1), ("B", "abc")));

            Assert.AreEqual(4, result);
            Assert.IsFalse(usesDynamic, $"Das Skript braucht noch dynamic:{Environment.NewLine}{code}");
            StringAssert.Contains(code, GlobalAccessRewriter.AccessorName);
        }

        /// <summary>Der Vorspann der Diagnose-Queries: der Service-Scope hat einen internen Typ.</summary>
        [TestMethod]
        public void InternalType_IsReadAsTheTargetTypeOfTheConversion()
        {
            var provider = new HiddenServiceProvider();
            var (result, usesDynamic, code) = Run("IServiceProvider Services = Global.Services; return Services.GetService(typeof(string));",
                Values(("Services", provider)));

            Assert.AreEqual("from-hidden", result);
            Assert.IsFalse(usesDynamic, code);
        }

        [TestMethod]
        public void NullValue_WithTargetType_IsReadTyped()
        {
            var (result, usesDynamic, code) = Run("string Filter = Global.Filter; return Filter == null;", Values(("Filter", null)));

            Assert.AreEqual(true, result);
            Assert.IsFalse(usesDynamic, code);
        }

        [TestMethod]
        public void NumericWidening_StillWorks()
        {
            var (result, usesDynamic, _) = Run("long l = Global.I; return l * 2;", Values(("I", 21)));

            Assert.AreEqual(42L, result);
            Assert.IsFalse(usesDynamic);
        }

        /// <summary>Der FK-Fall: Vergleich mit einem String-Literal.</summary>
        [TestMethod]
        public void ComparisonWithLiteral_IsReadTyped()
        {
            var (result, usesDynamic, _) = Run("bool nullExpected = Global.X==\"##NULL##\"; string v = (string)Global.X; return nullExpected + v;",
                Values(("X", "##NULL##")));

            Assert.AreEqual("True##NULL##", result);
            Assert.IsFalse(usesDynamic);
        }

        /// <summary>Werte, die selbst dynamisch sind (ExpandoObject, CScript-Objektliterale), brauchen den Binder.</summary>
        [TestMethod]
        public void DynamicValue_StaysDynamic()
        {
            dynamic options = new ExpandoObject();
            options.Size = 41;
            var (result, usesDynamic, _) = Run("return (int)Global.Opt.Size + (int)Global.One;", Values(("Opt", (object)options), ("One", 1)));

            Assert.AreEqual(42, result);
            Assert.IsTrue(usesDynamic);
        }

        /// <summary>Was das Skript selbst in Global schreibt, kann beim Lesen einen anderen Typ haben.</summary>
        [TestMethod]
        public void WrittenName_StaysDynamic()
        {
            var (result, _, code) = Run("Global.X = 5; return Global.X + 1;", Values(("X", "text")));

            Assert.AreEqual(6, result);
            Assert.IsFalse(code.Contains("((global::System.String)"), code);
        }

        [TestMethod]
        public void GlobalAsAWhole_DisablesTheRewrite()
        {
            string code = "var all = (IDictionary<string, object>)Global; all[\"X\"] = 5; return Global.X;";

            Assert.IsNull(GlobalAccessRewriter.Rewrite(code, Options(), Values(("X", "text")), out _, out _));
        }

        /// <summary>Kompiliert die Umschreibung nicht, laeuft das Original - nie schlechter als vorher.</summary>
        [TestMethod]
        public void RewriteThatDoesNotCompile_FallsBackToTheOriginal()
        {
            string configuration = $"TYPED-{Guid.NewGuid():N}";
            var result = NativeScriptHelper.RunLinqQuery(configuration, "L", "var x = Global.N; x = \"text\"; return x;",
                new Dictionary<string, object> { ["N"] = 1 });

            Assert.AreEqual("text", result);
        }

        /// <summary>Derselbe Text mit anderen Argumenttypen ist eine eigene Variante; ein neuer Text ersetzt alle.</summary>
        [TestMethod]
        public void ArgumentTypes_GetTheirOwnVariant_AndANewTextReplacesAllOfThem()
        {
            string configuration = $"TYPED-{Guid.NewGuid():N}";
            const string text = "return Global.V.ToString() + \"!\";";

            Assert.AreEqual("1!", NativeScriptHelper.RunLinqQuery(configuration, "L", text, new Dictionary<string, object> { ["V"] = 1 }));
            Assert.AreEqual("a!", NativeScriptHelper.RunLinqQuery(configuration, "L", text, new Dictionary<string, object> { ["V"] = "a" }));
            Assert.AreEqual("2!", NativeScriptHelper.RunLinqQuery(configuration, "L", text, new Dictionary<string, object> { ["V"] = 2 }));
            Assert.AreEqual(2, NativeScriptHelper.GetCacheStatistics(configuration)?.Scripts);

            Assert.AreEqual("x", NativeScriptHelper.RunLinqQuery(configuration, "L", "return \"x\";", new Dictionary<string, object>()));
            Assert.AreEqual(1, NativeScriptHelper.GetCacheStatistics(configuration)?.Scripts);
        }

        /// <summary>Mit Zielobjekt (wie CScript und die Diagnose-Queries): auch das Ziel wird typisiert gelesen.</summary>
        [TestMethod]
        public void TargetObject_IsReadTyped()
        {
            string configuration = $"TYPED-{Guid.NewGuid():N}";
            var result = NativeScriptHelper.RunLinqQuery(configuration, new List<int> { 1, 2, 3 }, "Items", "L",
                "return Global.Items.Where(i => i > 1).Sum();", new Dictionary<string, object>());

            // mit dynamic waere das gar nicht kompilierbar (Lambda als Argument einer dynamischen Operation)
            Assert.AreEqual(5, result);
        }

        [TestMethod]
        public void TypeNames_CoverGenericsNestingAndArrays()
        {
            var assemblies = new HashSet<System.Reflection.Assembly>();

            Assert.IsTrue(GlobalAccessRewriter.TryGetTypeName(typeof(Dictionary<string, List<int[]>>), assemblies, out var generic));
            Assert.AreEqual("global::System.Collections.Generic.Dictionary<global::System.String, global::System.Collections.Generic.List<global::System.Int32[]>>", generic);
            Assert.IsTrue(GlobalAccessRewriter.TryGetTypeName(typeof(Dictionary<string, int>.KeyCollection), assemblies, out var nested));
            Assert.AreEqual("global::System.Collections.Generic.Dictionary<global::System.String, global::System.Int32>.KeyCollection", nested);
            Assert.IsFalse(GlobalAccessRewriter.TryGetTypeName(new { A = 1 }.GetType(), assemblies, out _), "Anonyme Typen sind nicht benennbar.");
            Assert.IsFalse(GlobalAccessRewriter.TryGetTypeName(typeof(HiddenServiceProvider), assemblies, out _), "Private Typen sind nicht benennbar.");
        }

        private sealed class HiddenServiceProvider : IServiceProvider
        {
            public object GetService(Type serviceType) => serviceType == typeof(string) ? "from-hidden" : null;
        }
    }
}
