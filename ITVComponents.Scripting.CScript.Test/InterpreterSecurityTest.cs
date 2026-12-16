using System;
using System.Collections.Generic;
using ITVComponents.DataAccess;
using ITVComponents.Scripting.CScript.Core;
using ITVComponents.Scripting.CScript.Core.Methods;
using ITVComponents.Scripting.CScript.Exceptions;
using ITVComponents.Scripting.CScript;
using ITVComponents.Scripting.CScript.Security;
using ITVComponents.Scripting.CScript.Security.Extensions;
using ITVComponents.Scripting.CScript.Security.Restrictions;
using ITVComponents.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Scripting.CScript.Test
{
    /// <summary>
    /// Prueft, dass der Interpreter die Sperren der Policy durchsetzt.
    /// </summary>
    /// <remarks>
    /// Spiegelt SecurityTests. Eine Ausfuehrungsmaschine, die schneller oder sauberer ist, aber
    /// eine Sperre durchlaesst, waere unbrauchbar - deshalb wird hier jede Sperre einzeln
    /// geprueft.
    ///
    /// Wichtig fuer den Interpreter: die Policy gehoert in den Ausfuehrungspfad, nicht in die
    /// Bauphase. Derselbe zwischengespeicherte Baum kann unter verschiedenen Policies laufen -
    /// jeder Test, der eine Sperre nachweist, prueft deshalb auch, dass sie nicht am Baum
    /// haengenbleibt.
    /// </remarks>
    [TestClass]
    public class InterpreterSecurityTest
    {
        [TestMethod]
        public void DeniedMembersAreBlocked()
        {
            var vars = new Dictionary<string, object>
            {
                { "foo", new Dictionary<string, object>() },
                { "DBNull", typeof(DBNull) }
            };

            var policy = ScriptingPolicy.Default
                .WithMethodAccessRestriction<object>(n => n.ToString(), PolicyMode.Deny)
                .WithMethodAccessRestriction<IDictionary<string, object>>(o => o.Add(default, default),
                    PolicyMode.Deny)
                .WithPropertyAccessRestriction<IDictionary<string, object>>(o => o.Count,
                    PropertyAccessMode.Read, PolicyMode.Deny)
                .WithFieldAccessRestriction(() => DBNull.Value, FieldAccessMode.Read, PolicyMode.Deny);

            AssertDenied("foo.ToString()", vars, policy);
            AssertDenied("foo.Add(\"Hallo\",42)", vars, policy);
            AssertDenied("bar = foo.Count", vars, policy);
            AssertDenied("bar = DBNull.Value", vars, policy);
        }

        [TestMethod]
        public void DeniedMembersRemainAllowedWithoutPolicy()
        {
            // Die Gegenprobe zu DeniedMembersAreBlocked: ohne Sperre muessen dieselben
            // Ausdruecke laufen. Sonst bewiese der Sperrtest nur, dass irgendetwas schiefgeht.
            var vars = new Dictionary<string, object> { { "foo", new Dictionary<string, object>() } };
            Assert.AreEqual(0, ScriptInterpreter.Parse("foo.Count", Copy(vars)));
            Assert.AreEqual(0, ExpressionParser.Parse("foo.Count", Copy(vars)));
        }

        [TestMethod]
        public void TypeAndAssemblyAccess()
        {
            var vars = new Dictionary<string, object>
            {
                { "foo", new Dictionary<string, object>() },
                { "DBNull", typeof(DBNull) }
            };

            var policy = ScriptingPolicy.Default
                .Configure(n => { n.TypeLoading = PolicyMode.Deny; })
                .WithAssemblyRestriction(typeof(PasswordSecurity), PolicyMode.Allow)
                .WithTypeRestriction(typeof(IDbWrapper), TypeAccessMode.Direct, PolicyMode.Allow);

            // Ausdruecklich erlaubte Assembly: der Aufruf muss durchgehen.
            const string encrypt =
                "bar = 'ITVComponents.Security.PasswordSecurity@@\"ITVComponents.dll\"'.Encrypt(\"Huhu!\")";
            Assert.AreEqual("Huhu!", ((string)ScriptInterpreter.Parse(encrypt, Copy(vars), policy: policy)).Decrypt());

            // Ausdruecklich erlaubter Typ.
            const string typeAccess =
                "bar = 'ITVComponents.DataAccess.IDbWrapper@@\"ITVComponents.DataAccess.dll\"'";
            Assert.AreEqual(typeof(IDbWrapper), ScriptInterpreter.Parse(typeAccess, Copy(vars), policy: policy));

            // Nicht freigegebener Typ: TypeLoading steht auf Deny.
            AssertDenied(
                "bar = new 'ITVComponents.DataAccess.Where@@\"ITVComponents.DataAccess.dll\"'()", vars, policy);
        }

        [TestMethod]
        public void PolicyIsNotBakedIntoTheCompiledTree()
        {
            // Der Uebersetzungs-Zwischenspeicher haelt den Baum ueber Laeufe hinweg. Wuerde die
            // Policy beim Bauen ausgewertet, entschiede der erste Lauf ueber alle spaeteren -
            // je nach Reihenfolge entweder eine unterlaufene Sperre oder eine falsche Sperrung.
            var vars = new Dictionary<string, object> { { "foo", new Dictionary<string, object>() } };
            var denied = ScriptingPolicy.Default
                .WithPropertyAccessRestriction<IDictionary<string, object>>(o => o.Count,
                    PropertyAccessMode.Read, PolicyMode.Deny);

            Assert.AreEqual(0, ScriptInterpreter.Parse("foo.Count", Copy(vars)));
            Assert.ThrowsExactly<ScriptSecurityException>(
                () => ScriptInterpreter.Parse("foo.Count", Copy(vars), policy: denied),
                "Die Sperre muss auch fuer einen bereits uebersetzten Baum greifen.");
            Assert.AreEqual(0, ScriptInterpreter.Parse("foo.Count", Copy(vars)),
                "Die Sperre darf nicht am Baum haengenbleiben.");
        }

        [TestMethod]
        public void ScriptMethodsCanBeDenied()
        {
            var denied = ScriptingPolicy.Default.Configure(n => n.ScriptMethods = PolicyMode.Deny);
            Assert.ThrowsExactly<ScriptSecurityException>(
                () => ScriptInterpreter.ParseBlock("function f() { return 1; } return f();",
                    new Dictionary<string, object>(), policy: denied),
                "Das Definieren von Script-Methoden muss unterbunden werden koennen.");
        }

        /// <summary>
        /// Prueft, dass der Interpreter den Ausdruck unter der Policy abweist.
        /// </summary>
        /// <remarks>
        /// Geprueft wird auf ScriptException einschliesslich Unterklassen, nicht auf den genauen
        /// Typ: je nach Denial-Pfad wirft der Interpreter ScriptSecurityException oder eine
        /// generische ScriptException. Siehe SecurityExceptionsArePropagatedUnwrapped.
        /// </remarks>
        private static void AssertDenied(string expression, IDictionary<string, object> variables,
            ScriptingPolicy policy)
        {
            AssertThrows(() => ScriptInterpreter.Parse(expression, Copy(variables), policy: policy),
                $"Interpreter sollte '{expression}' abweisen.");
        }

        private static void AssertThrows(Action action, string message)
        {
            try
            {
                action();
            }
            catch (ScriptSecurityException)
            {
                // genau die Sperre, nicht irgendein Folgefehler (der auch als ScriptException ankaeme)
                return;
            }

            Assert.Fail(message);
        }

        /// <summary>
        /// Sicherheitsausnahmen werden unverpackt durchgereicht - ueber beide Einstiegspunkte.
        /// </summary>
        /// <remarks>
        /// Der abgeloeste ScriptVisitor fing beim Methodenaufruf jede Ausnahme und verpackte sie
        /// in eine ScriptException ("Method-Call failed!"); der Sicherheitsgrund landete in der
        /// InnerException, und wer gezielt auf ScriptSecurityException pruefte, sah ihn nicht.
        ///
        /// Der Interpreter reicht ScriptSecurityException unveraendert durch, und seit
        /// ExpressionParser ueber den Interpreter ausfuehrt, gilt das auch dort. Da
        /// ScriptSecurityException von ScriptException erbt, faengt bestehender Code sie
        /// weiterhin - betroffen war nur, wer auf den genauen Typ prueft, und der sieht jetzt
        /// ueberall den praezisen Typ.
        /// </remarks>
        [TestMethod]
        public void SecurityExceptionsArePropagatedUnwrapped()
        {
            var vars = new Dictionary<string, object> { { "foo", new Dictionary<string, object>() } };
            var policy = ScriptingPolicy.Default
                .WithMethodAccessRestriction<IDictionary<string, object>>(o => o.Add(default, default),
                    PolicyMode.Deny);

            var fromInterpreter = Assert.ThrowsExactly<ScriptSecurityException>(
                () => ScriptInterpreter.Parse("foo.Add(\"Hallo\",42)", Copy(vars), policy: policy),
                "Der Interpreter soll den Sicherheitsgrund direkt melden.");
            Assert.IsTrue(fromInterpreter.Message.Contains("denied"),
                "Die Meldung soll den Grund nennen.");

            // ExpressionParser fuehrt ueber denselben Interpreter aus: auch hier kommt die
            // ScriptSecurityException unverpackt an, mit demselben Grund in der Meldung.
            var fromExpressionParser = Assert.ThrowsExactly<ScriptSecurityException>(
                () => ExpressionParser.Parse("foo.Add(\"Hallo\",42)", Copy(vars), policy: policy),
                "ExpressionParser soll den Sicherheitsgrund ebenfalls direkt melden.");
            Assert.IsTrue(fromExpressionParser.Message.Contains("denied"),
                "Die Meldung soll den Grund nennen.");
        }

        /// <summary>
        /// Der Inline-Cache (Pragma @@LAZYINVOKATION) darf eine Sperre nicht unterlaufen.
        /// </summary>
        /// <remarks>
        /// Der Cache haengt am Knoten, und der Baum ist ueber Laeufe hinweg gepuffert. Ein
        /// Executor, der in einem freizuegigen Lauf entstand, darf in einem spaeteren Lauf unter
        /// einer strengeren Policy nicht ungeprueft weiterlaufen. Das Pragma setzt das Skript
        /// selbst - also genau der, gegen den die Policy schuetzen soll.
        /// </remarks>
        [TestMethod]
        public void InlineCacheDoesNotBypassPolicy()
        {
            var vars = new Dictionary<string, object> { { "foo", new Dictionary<string, object>() } };
            var denied = ScriptingPolicy.Default
                .WithMethodAccessRestriction<object>(n => n.ToString(), PolicyMode.Deny);
            const string script = "\"@@LAZYINVOKATION ON\"; return foo.ToString();";

            Assert.IsNotNull(ScriptInterpreter.ParseBlock(script, Copy(vars)));
            Assert.ThrowsExactly<ScriptSecurityException>(
                () => ScriptInterpreter.ParseBlock(script, Copy(vars), policy: denied),
                "Ein im freizuegigen Lauf gespeicherter Methoden-Executor darf die Sperre nicht umgehen.");
            Assert.IsNotNull(ScriptInterpreter.ParseBlock(script, Copy(vars)),
                "Ohne Sperre muss derselbe Baum danach wieder laufen.");
        }

        /// <summary>
        /// Wie <see cref="InlineCacheDoesNotBypassPolicy"/>, fuer gespeicherte Konstruktoren.
        /// </summary>
        [TestMethod]
        public void InlineCacheDoesNotBypassConstructPolicy()
        {
            var vars = new Dictionary<string, object> { { "SB", typeof(System.Text.StringBuilder) } };
            var denied = ScriptingPolicy.Default
                .WithTypeRestriction(typeof(System.Text.StringBuilder), TypeAccessMode.Construct, PolicyMode.Deny);
            const string script = "\"@@LAZYINVOKATION ON\"; return new SB();";

            Assert.IsInstanceOfType<System.Text.StringBuilder>(ScriptInterpreter.ParseBlock(script, Copy(vars)));
            Assert.ThrowsExactly<ScriptSecurityException>(
                () => ScriptInterpreter.ParseBlock(script, Copy(vars), policy: denied),
                "Ein im freizuegigen Lauf gespeicherter Konstruktor-Executor darf die Sperre nicht umgehen.");
            Assert.IsInstanceOfType<System.Text.StringBuilder>(ScriptInterpreter.ParseBlock(script, Copy(vars)),
                "Ohne Sperre muss derselbe Baum danach wieder laufen.");
        }

        /// <summary>
        /// Eine Regel auf der Klasse einer Erweiterungsmethode greift. Frueher prueften die Policy-Methoden bei
        /// abweichendem Zieltyp den Zieltyp ein zweites Mal statt des deklarierenden Typs.
        /// </summary>
        [TestMethod]
        public void RuleOnExtensionClassApplies()
        {
            ExtensionMethod.RegisterAllMethods(typeof(PolicyTestExtensions));
            var vars = new Dictionary<string, object> { { "x", "a" } };

            Assert.AreEqual("A!", ScriptInterpreter.Parse("x.PolicyShout()", Copy(vars)));

            var denied = ScriptingPolicy.Default
                .WithTypeRestriction(typeof(PolicyTestExtensions), TypeAccessMode.StaticMethod, PolicyMode.Deny);
            AssertDenied("x.PolicyShout()", vars, denied);

            // Whitelist: nur die Erweiterungsklasse freigegeben, der Empfaenger string hat keine Regel.
            var whitelist = new ScriptingPolicy { PolicyMode = PolicyMode.Deny }
                .WithTypeRestriction(typeof(PolicyTestExtensions), TypeAccessMode.StaticMethod, PolicyMode.Allow);
            Assert.AreEqual("A!", ScriptInterpreter.Parse("x.PolicyShout()", Copy(vars), policy: whitelist));
        }

        /// <summary>
        /// Ein gespeicherter Methodenaufruf darf nicht ungeprueft auf ein Ziel eines anderen Typs treffen - auch nicht
        /// mit umgangener Kompatibilitaetspruefung (@@LAZYINVOKATIONSTATICBIND).
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void InlineCacheRechecksOnOtherTargetType(bool staticBind)
        {
            var vars = new Dictionary<string, object> { { "items", new object[] { new PolicyBase(), new PolicyDerived() } } };
            var denied = ScriptingPolicy.Default
                .WithTypeRestriction(typeof(PolicyDerived), TypeAccessMode.InstanceMethod, PolicyMode.Deny);
            string script = "\"@@LAZYINVOKATION ON\"; " + (staticBind ? "\"@@LAZYINVOKATIONSTATICBIND ON\"; " : "")
                            + "s=0; foreach(i in items) { s=s+i.Value(); } return s;";

            Assert.AreEqual(2, ScriptInterpreter.ParseBlock(script, Copy(vars)));
            Assert.ThrowsExactly<ScriptSecurityException>(() => ScriptInterpreter.ParseBlock(script, Copy(vars), policy: denied),
                "Der fuer PolicyBase gespeicherte Aufruf darf fuer PolicyDerived nicht ungeprueft laufen.");
        }

        private static Dictionary<string, object> Copy(IDictionary<string, object> variables)
        {
            return new Dictionary<string, object>(variables);
        }
    }

    public class PolicyBase
    {
        public int Value() => 1;
    }

    public class PolicyDerived : PolicyBase
    {
    }

    public static class PolicyTestExtensions
    {
        public static string PolicyShout(this string value) => value.ToUpperInvariant() + "!";
    }
}
