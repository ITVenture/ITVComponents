using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.Loader;
using System.Text;
using ITVComponents.Scripting.CScript.Core.Native;
using ITVComponents.Scripting.CScript.Core.Native.Collectible;
using ITVComponents.Scripting.CScript.Core.Native.Direct;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Scripting.CScript.Test
{
    public enum DirectItemKind
    {
        A,
        B,
        C
    }

    public class DirectItem
    {
        public int Id { get; set; }

        public string Name { get; set; }

        public int? Parent { get; set; }

        public DateTime When { get; set; }

        public decimal Amount { get; set; }

        public DirectItemKind Kind { get; set; }

        public List<DirectItem> Children { get; set; } = new();
    }

    /// <summary>
    /// Direkte Uebersetzung von Skripten in Expression-Trees (NativeScriptMode.PreferDirect / DirectOnly): kein Assembly,
    /// und fuer Lambdas, die zu Expression&lt;T&gt; werden, derselbe Baum wie vom C#-Compiler.
    /// </summary>
    [TestClass]
    public class DirectTranslationTest
    {
        private static string NewConfiguration()
        {
            string retVal = $"DIRECT-{Guid.NewGuid():N}";
            NativeScriptHelper.AddAutoRef(retVal, typeof(DirectItem), true);
            return retVal;
        }

        private static int LoadedContextsOf(string configuration)
        {
            return AssemblyLoadContext.All.OfType<CollectibleScriptLoadContext>().Count(c => !c.IsRetired && (c.Name ?? string.Empty).Contains(configuration, StringComparison.Ordinal));
        }

        private static object Run(string configuration, string code, NativeScriptMode mode = NativeScriptMode.DirectOnly, IDictionary<string, object> arguments = null, IServiceProvider services = null)
        {
            return NativeScriptHelper.RunLinqQuery(configuration, "L", code, arguments ?? new Dictionary<string, object>(), services, mode);
        }

        #region shapes like the C# compiler

        private static void AssertSameShape<T>(Expression<T> expected, string code)
        {
            var configuration = NewConfiguration();
            var actual = NativeScriptHelper.CompileExpression<T>(configuration, null, code, NativeScriptMode.DirectOnly);
            Assert.AreEqual(Shape(expected), Shape(actual), $"Code: {code}");
            Assert.AreEqual(0, LoadedContextsOf(configuration), "Es wurde trotzdem ein Assembly geladen.");
        }

        [TestMethod]
        public void Shape_NullableComparisonAndCall()
            => AssertSameShape<Func<DirectItem, bool>>(t => t.Parent == 5 && t.Name.Contains("x"), "t => t.Parent == 5 && t.Name.Contains(\"x\")");

        [TestMethod]
        public void Shape_StringEqualityAndRanges()
            => AssertSameShape<Func<DirectItem, bool>>(t => t.Name == "a" || t.Id > 3 && t.Id <= 10, "t => t.Name == \"a\" || t.Id > 3 && t.Id <= 10");

        [TestMethod]
        public void Shape_Coalesce()
            => AssertSameShape<Func<DirectItem, int>>(t => t.Parent ?? 0, "t => t.Parent ?? 0");

        [TestMethod]
        public void Shape_StringConcatenation()
            => AssertSameShape<Func<DirectItem, string>>(t => t.Name + t.Id, "t => t.Name + t.Id");

        [TestMethod]
        public void Shape_ConversionAndConstantFolding()
            => AssertSameShape<Func<DirectItem, long>>(t => (long)t.Id * 2, "t => (long)t.Id * 2");

        [TestMethod]
        public void Shape_ConditionalAndNot()
            => AssertSameShape<Func<DirectItem, int>>(t => !t.Parent.HasValue && t.Name.StartsWith("a") ? 1 : 2, "t => !t.Parent.HasValue && t.Name.StartsWith(\"a\") ? 1 : 2");

        [TestMethod]
        public void Shape_MemberInit()
            => AssertSameShape<Func<DirectItem, DirectItem>>(t => new DirectItem { Id = t.Id, Name = t.Name }, "t => new DirectItem { Id = t.Id, Name = t.Name }");

        [TestMethod]
        public void Shape_NestedDelegateLambda()
            => AssertSameShape<Func<DirectItem, bool>>(t => t.Children.Any(c => c.Id > t.Id), "t => t.Children.Any(c => c.Id > t.Id)");

        [TestMethod]
        public void Shape_UserDefinedOperatorAndDecimal()
            => AssertSameShape<Func<DirectItem, bool>>(t => t.When > new DateTime(2020, 1, 1) && t.Amount + 1m > 10m, "t => t.When > new DateTime(2020, 1, 1) && t.Amount + 1m > 10m");

        [TestMethod]
        public void Shape_EnumComparison()
            => AssertSameShape<Func<DirectItem, bool>>(t => t.Kind == DirectItemKind.B || t.Kind != DirectItemKind.C, "t => t.Kind == DirectItemKind.B || t.Kind != DirectItemKind.C");

        [TestMethod]
        public void Shape_ArrayContains()
            => AssertSameShape<Func<DirectItem, bool>>(t => new[] { 1, 2 }.Contains(t.Id), "t => new[] { 1, 2 }.Contains(t.Id)");

        /// <summary>
        /// Gibt die Struktur eines Expression-Trees als Text aus: Knotenarten, Typen, Methoden und Konstanten.
        /// </summary>
        private static string Shape(Expression expression)
        {
            var retVal = new StringBuilder();
            void Walk(Expression e)
            {
                if (e == null)
                {
                    retVal.Append("null");
                    return;
                }

                retVal.Append(e.NodeType).Append('<').Append(TypeName(e.Type)).Append('>');
                switch (e)
                {
                    case LambdaExpression l:
                        retVal.Append('(').Append(string.Join(",", l.Parameters.Select(p => p.Type.Name + " " + p.Name))).Append(")=>");
                        Walk(l.Body);
                        break;
                    case ParameterExpression p:
                        retVal.Append(p.Name);
                        break;
                    case ConstantExpression c:
                        retVal.Append('[').Append(c.Value).Append(']');
                        break;
                    case MemberExpression m:
                        retVal.Append('.').Append(m.Member.Name).Append('(');
                        Walk(m.Expression);
                        retVal.Append(')');
                        break;
                    case BinaryExpression b:
                        retVal.Append('[').Append(b.Method?.Name).Append(b.IsLiftedToNull ? ",liftedToNull" : string.Empty).Append("](");
                        Walk(b.Left);
                        retVal.Append(", ");
                        Walk(b.Right);
                        retVal.Append(')');
                        break;
                    case UnaryExpression u:
                        retVal.Append('[').Append(u.Method?.Name).Append("](");
                        Walk(u.Operand);
                        retVal.Append(')');
                        break;
                    case MethodCallExpression call:
                        retVal.Append('.').Append(call.Method.DeclaringType?.Name).Append('.').Append(call.Method.Name).Append('(');
                        Walk(call.Object);
                        foreach (var a in call.Arguments)
                        {
                            retVal.Append(", ");
                            Walk(a);
                        }

                        retVal.Append(')');
                        break;
                    case ConditionalExpression c:
                        retVal.Append('(');
                        Walk(c.Test);
                        retVal.Append(" ? ");
                        Walk(c.IfTrue);
                        retVal.Append(" : ");
                        Walk(c.IfFalse);
                        retVal.Append(')');
                        break;
                    case NewExpression n:
                        if (n.Members != null)
                        {
                            retVal.Append('[').Append(string.Join(",", n.Members.Select(m => m.Name))).Append(']');
                        }

                        retVal.Append('(');
                        foreach (var a in n.Arguments)
                        {
                            Walk(a);
                            retVal.Append(", ");
                        }

                        retVal.Append(')');
                        break;
                    case MemberInitExpression mi:
                        Walk(mi.NewExpression);
                        foreach (MemberAssignment binding in mi.Bindings)
                        {
                            retVal.Append(" {").Append(binding.Member.Name).Append('=');
                            Walk(binding.Expression);
                            retVal.Append('}');
                        }

                        break;
                    case NewArrayExpression na:
                        retVal.Append('(');
                        foreach (var a in na.Expressions)
                        {
                            Walk(a);
                            retVal.Append(", ");
                        }

                        retVal.Append(')');
                        break;
                    default:
                        retVal.Append("{unhandled}");
                        break;
                }
            }

            Walk(expression);
            return retVal.ToString();
        }

        /// <summary>Anonyme Typen heissen beim Compiler und bei uns verschieden; verglichen wird nur, dass es einer ist.</summary>
        private static string TypeName(Type type)
        {
            if (type.Name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal))
            {
                return "Anonymous";
            }

            return type.IsGenericType ? $"{type.Name}[{string.Join(",", type.GetGenericArguments().Select(TypeName))}]" : type.Name;
        }

        [TestMethod]
        public void Shape_AnonymousProjection()
        {
            Expression<Func<DirectItem, object>> expected = t => new { t.Id, N = t.Name };
            var actual = (Expression<Func<DirectItem, object>>)Run(NewConfiguration(), "return (System.Linq.Expressions.Expression<Func<DirectItem, object>>)(t => new { t.Id, N = t.Name });");

            Assert.AreEqual(Shape(expected), Shape(actual));
        }

        #endregion

        #region scripts

        [TestMethod]
        public void Query_OverFieldsAndGlobals_RunsWithoutAssembly()
        {
            var configuration = NewConfiguration();
            var items = new List<DirectItem> { new() { Id = 1, Name = "a" }, new() { Id = 2, Name = "b" }, new() { Id = 3, Name = "c" } };
            var result = Run(configuration, "var data = Global.Items;\nint min = Global.Min;\nreturn data.AsQueryable().Where(i => i.Id > min).OrderByDescending(i => i.Id).Select(i => i.Name).ToList();",
                arguments: new Dictionary<string, object> { ["Items"] = items, ["Min"] = 1 });

            CollectionAssert.AreEqual(new[] { "c", "b" }, (List<string>)result);
            Assert.AreEqual(0, LoadedContextsOf(configuration));
        }

        [TestMethod]
        public void TrailingExpression_IsTheResult()
        {
            Assert.AreEqual(7, Run(NewConfiguration(), "int a = 3;\na + 4"));
        }

        [TestMethod]
        public void Statements_LoopsBranchesAndPatterns()
        {
            const string code = @"int sum = 0;
foreach (var v in new[] { 1, 2, 3, 4, 5 })
{
    if (v == 2) continue;
    if (v == 5) break;
    sum += v;
}
int n = 0;
while (n < 10) { n++; }
for (int i = 0; i < 3; i++) { sum += i; }
object o = ""text"";
string label = o is string s && s.Length == 4 ? s.ToUpper() : ""none"";
int.TryParse(""42"", out var parsed);
var list = new List<int> { 1, 2 };
foreach (var x in list) { sum += x; }
string nothing = null;
return $""{sum}|{n}|{label}|{parsed:D4}|{nothing?.Length ?? -1}"";";

            // sum: 1+3+4 = 8, + 0+1+2 = 11, + 1+2 = 14
            Assert.AreEqual("14|10|TEXT|0042|-1", Run(NewConfiguration(), code));
        }

        [TestMethod]
        public void Closures_CaptureEachIteration()
        {
            const string code = @"var functions = new List<Func<int>>();
foreach (var v in new[] { 1, 2, 3 }) { functions.Add(() => v * 10); }
Func<int, int> twiceIfBig = x => { if (x > 2) return x * 2; return x; };
return functions.Sum(f => f()) + twiceIfBig(1) + twiceIfBig(3);";

            Assert.AreEqual(60 + 1 + 6, Run(NewConfiguration(), code));
        }

        /// <summary>Der Vorspann der Diagnose-Abfragen: Dienste ueber einen internen Typ, typisiert gelesen, und Inject.</summary>
        [TestMethod]
        public void DiagnosticsPreamble_AndInject()
        {
            var services = new HiddenServiceProvider();
            var result = Run(NewConfiguration(), "IServiceProvider Services = Global.Services;\nreturn (string)Services.GetService(typeof(string)) + Inject<string>();",
                arguments: new Dictionary<string, object> { ["Services"] = services }, services: services);

            Assert.AreEqual("svcsvc", result);
        }

        [TestMethod]
        public void TargetObject_IsReadTyped()
        {
            var result = NativeScriptHelper.RunLinqQuery(NewConfiguration(), new List<int> { 1, 2, 3 }, "Items", "L", "return Global.Items.Where(i => i > 1).Sum();",
                new Dictionary<string, object>(), null, NativeScriptMode.DirectOnly);

            Assert.AreEqual(5, result);
        }

        [TestMethod]
        public void LinqFilterExpression_WorksAndCompiles()
        {
            var filter = NativeScriptHelper.CompileExpression<Func<DirectItem, bool>>(NewConfiguration(), "F", "t => t.Id > 1 && t.Name.StartsWith(\"b\")", NativeScriptMode.DirectOnly);
            var matches = new[] { new DirectItem { Id = 1, Name = "b" }, new DirectItem { Id = 2, Name = "b" }, new DirectItem { Id = 3, Name = "c" } }.AsQueryable().Where(filter).Select(i => i.Id).ToArray();

            CollectionAssert.AreEqual(new[] { 2 }, matches);
        }

        [TestMethod]
        public void DynamicValue_PreferDirect_FallsBackToCompiling()
        {
            var configuration = NewConfiguration();
            dynamic options = new ExpandoObject();
            options.Size = 41;
            var result = Run(configuration, "return (int)Global.Opt.Size + 1;", NativeScriptMode.PreferDirect, new Dictionary<string, object> { ["Opt"] = (object)options });

            Assert.AreEqual(42, result);
            Assert.AreEqual(1, LoadedContextsOf(configuration), "Der Rueckfall muss kompilieren.");
        }

        [TestMethod]
        public void DynamicValue_DirectOnly_Fails()
        {
            dynamic options = new ExpandoObject();
            options.Size = 41;
            var ex = Assert.ThrowsExactly<NotTranslatableException>(() => Run(NewConfiguration(), "return (int)Global.Opt.Size + 1;", NativeScriptMode.DirectOnly, new Dictionary<string, object> { ["Opt"] = (object)options }));

            StringAssert.Contains(ex.Message, "dynamic");
        }

        [TestMethod]
        public void Unsupported_PreferDirect_FallsBack_DirectOnly_Fails()
        {
            const string code = "try { return int.Parse(\"x\"); } catch (FormatException) { return -1; }";

            var configuration = NewConfiguration();
            Assert.AreEqual(-1, Run(configuration, code, NativeScriptMode.PreferDirect));
            Assert.AreEqual(1, LoadedContextsOf(configuration), "Der Rueckfall muss kompilieren.");
            var ex = Assert.ThrowsExactly<NotTranslatableException>(() => Run(NewConfiguration(), code));
            StringAssert.Contains(ex.Message, "Try");
        }

        [TestMethod]
        public void AnonymousTypes_RunDirectly()
        {
            var configuration = NewConfiguration();
            Assert.AreEqual(6, Run(configuration, "return new[] { 1, 2 }.Select(i => new { i, Twice = i * 2 }).Sum(a => a.Twice);"));
            Assert.AreEqual(2, Run(configuration, "return new[] { 1, 2, 3, 4 }.GroupBy(i => new { Even = i % 2 == 0 }).Count();"));
            Assert.AreEqual(0, LoadedContextsOf(configuration));
        }

        /// <summary>Ergebnisse mit anonymem Typ verhalten sich wie die des Compilers (Reflection, ToString, Gleichheit).</summary>
        [TestMethod]
        public void AnonymousTypes_BehaveLikeTheCompilers()
        {
            var configuration = NewConfiguration();
            var first = Run(configuration, "return new { A = 1, B = \"x\" };");
            var second = Run(NewConfiguration(), "var b = \"x\"; return new { A = 1, B = b };");

            Assert.AreEqual(1, first.GetType().GetProperty("A")?.GetValue(first));
            Assert.AreEqual("{ A = 1, B = x }", first.ToString());
            Assert.AreSame(first.GetType(), second.GetType(), "Dieselbe Form muss denselben Typ ergeben.");
            Assert.AreEqual(first, second);
            Assert.AreEqual(first.GetHashCode(), second.GetHashCode());
            Assert.AreNotEqual(first, Run(configuration, "return new { A = 2, B = \"x\" };"));
        }

        [TestMethod]
        public void AnonymousTypes_InAQueryableProjection()
        {
            var items = new List<DirectItem> { new() { Id = 1, Name = "a" }, new() { Id = 2, Name = "b" } };
            var result = (System.Collections.IEnumerable)Run(NewConfiguration(), "return ((List<DirectItem>)Global.Items).AsQueryable().Where(t => t.Id > 1).Select(t => new { t.Id, Upper = t.Name.ToUpper() }).ToList();",
                arguments: new Dictionary<string, object> { ["Items"] = items });

            var row = result.Cast<object>().Single();
            Assert.AreEqual("{ Id = 2, Upper = B }", row.ToString());
        }

        [TestMethod]
        public void CompileError_DirectOnly_IsACompilationError()
        {
            Assert.ThrowsExactly<CompilationErrorException>(() => Run(NewConfiguration(), "return undefinedName + 1;"));
        }

        [TestMethod]
        public void Modes_AreSeparateCacheEntries()
        {
            var configuration = NewConfiguration();
            Assert.AreEqual(3, Run(configuration, "return 1 + 2;", NativeScriptMode.Compile));
            Assert.AreEqual(3, Run(configuration, "return 1 + 2;", NativeScriptMode.DirectOnly));
            Assert.AreEqual(3, Run(configuration, "return 1 + 2;", NativeScriptMode.DirectOnly));

            Assert.AreEqual(2, NativeScriptHelper.GetCacheStatistics(configuration)?.Scripts);
            Assert.AreEqual(1, LoadedContextsOf(configuration), "Nur die kompilierte Fassung laedt ein Assembly.");
        }

        private sealed class HiddenServiceProvider : IServiceProvider
        {
            public object GetService(Type serviceType) => serviceType == typeof(string) ? "svc" : null;
        }

        #endregion
    }
}
