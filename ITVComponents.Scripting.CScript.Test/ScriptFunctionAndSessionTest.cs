using System;
using System.Collections.Generic;
using System.IO;
using ITVComponents.Scripting.CScript.Core;
using ITVComponents.Scripting.CScript.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Scripting.CScript.Test
{
    /// <summary>
    /// Regressions from PRE304: script functions passed to delegate parameters of .NET methods, and the session that
    /// ScriptFile.Execute(variables, prepare) hands to its callbacks
    /// </summary>
    [TestClass]
    public class ScriptFunctionAndSessionTest
    {
        private readonly List<string> tempFiles = new List<string>();

        [TestCleanup]
        public void Cleanup()
        {
            foreach (string file in tempFiles)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException ex)
                {
                    Console.WriteLine($"Unable to delete test file '{file}': {ex.Message}");
                }
            }

            tempFiles.Clear();
            ScriptFile<object>.ClearCache();
        }

        [TestMethod]
        public void ScriptFunctionAsAction()
        {
            var host = new DelegateHost();
            Run("host.ApplyAction(5, function(v){ host.Add(v); }); return host.Total;", host);
            Assert.AreEqual(5, host.Total);
        }

        [TestMethod]
        public void ScriptFunctionAsActionWithTwoParameters()
        {
            var host = new DelegateHost();
            Run("host.Pair(3, function(a, b){ host.AddText(b + a); }); return null;", host);
            Assert.AreEqual("x3", host.Text);
        }

        [TestMethod]
        public void ScriptFunctionAsFunc()
        {
            Assert.AreEqual(12, Run("return host.Map(4, function(v){ return v*3; });", new DelegateHost()));
        }

        /// <summary>
        /// The pattern of the CPS render scripts: DrawRecordset(data, null, fx, null)
        /// </summary>
        [TestMethod]
        public void ScriptFunctionBesideNullArguments()
        {
            var host = new DelegateHost();
            Run("host.Recordset(data, null, function(item, index){ host.Add(item*10+index); }, null); return null;", host);
            Assert.AreEqual(63, host.Total);
        }

        /// <summary>
        /// A script function may declare fewer parameters than the delegate provides (DrawListHead(renderContext) for Action&lt;RenderContext,bool&gt;)
        /// </summary>
        [TestMethod]
        public void ScriptFunctionWithFewerParametersThanDelegate()
        {
            var host = new DelegateHost();
            Run("host.Pair(3, function(a){ host.Add(a); }); return null;", host);
            Assert.AreEqual(3, host.Total);
        }

        /// <summary>
        /// $$ and Parse evaluate against the session of the callbacks. With Execute(variables, prepare) that session must be a real repl session
        /// </summary>
        [TestMethod]
        public void ParseInSessionOfExecuteWithVariables()
        {
            IDisposable session = null;
            var variables = new Dictionary<string, object>
            {
                { "ParseInSession", new Func<string, object>(e => ExpressionParser.Parse(e, session)) },
                { "ParseCallback", new Func<string, object>(e => DefaultCallbacks.Parse(session, e)) }
            };

            var result = ScriptFile<object>.FromText("obj = {Value: 41}; f = function(){ return ParseInSession(\"obj.Value + 1\") + ParseCallback(\"obj.Value\"); }; return f();")
                .Execute(variables, a =>
                {
                    session = a.ReplSession;
                    DefaultCallbacks.PrepareDefaultCallbacks(a.Scope, a.ReplSession);
                });
            Assert.AreEqual(83, result);
            Assert.IsTrue(ExpressionParser.IsReplSession(session), "the callbacks must receive a repl session");
        }

        /// <summary>
        /// A nested RunScript (DefaultCallbacks) from a script that was started with Execute(variables, prepare)
        /// </summary>
        [TestMethod]
        public void NestedRunScriptFromExecuteWithVariables()
        {
            string nested = Path.Combine(Path.GetTempPath(), $"cscript_nested_{Guid.NewGuid():N}.cs");
            File.WriteAllText(nested, "return obj.Value * 2;");
            tempFiles.Add(nested);
            IDisposable session = null;
            var variables = new Dictionary<string, object>
            {
                { "RunNested", new Func<string, object>(p => DefaultCallbacks.RunScript(session, p)) },
                { "nestedPath", nested }
            };

            var result = ScriptFile<object>.FromText("obj = {Value: 21}; return RunNested(nestedPath);")
                .Execute(variables, a =>
                {
                    session = a.ReplSession;
                    DefaultCallbacks.PrepareDefaultCallbacks(a.Scope, a.ReplSession);
                });
            Assert.AreEqual(42, result);
        }

        private static object Run(string script, DelegateHost host)
        {
            return ScriptFile<object>.FromText(script).Execute(new Dictionary<string, object>
            {
                { "host", host },
                { "data", new[] { 1, 2, 3 } }
            });
        }

        public class DelegateHost
        {
            public int Total { get; private set; }

            public string Text { get; private set; } = string.Empty;

            public void Add(int value)
            {
                Total += value;
            }

            public void AddText(string value)
            {
                Text += value;
            }

            public int ApplyAction(int value, Action<int> action)
            {
                action(value);
                return value;
            }

            public void Pair(int value, Action<int, string> action)
            {
                action(value, "x");
            }

            public int Map(int value, Func<int, int> map)
            {
                return map(value);
            }

            public void Recordset(int[] data, Action<int, bool> header, Action<int, int> row, Action<int, bool> bottom)
            {
                header?.Invoke(data.Length, false);
                for (int i = 0; i < data.Length; i++)
                {
                    row(data[i], i);
                }

                bottom?.Invoke(data.Length, true);
            }
        }
    }
}
