using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ITVComponents.Scripting.CScript.Core.Native;
using ITVComponents.Scripting.CScript.Core.Native.Direct;
using ITVComponents.Scripting.CScript.Exceptions;
using ITVComponents.Scripting.CScript.Security;
using ITVComponents.Scripting.CScript.Security.Extensions;
using ITVComponents.Scripting.CScript.Security.Restrictions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Scripting.CScript.Test
{
    /// <summary>
    /// Die ScriptingPolicy beim direkten Uebersetzen: geprueft wird, was Roslyn gebunden hat, bevor etwas laeuft. Eine
    /// Whitelist ist PolicyMode.Deny plus ausdrueckliche Allow-Regeln.
    /// </summary>
    [TestClass]
    public class DirectTranslationPolicyTest
    {
        private static readonly MethodInfo EnumerableWhere = typeof(Enumerable).GetMethods()
            .Single(m => m.Name == nameof(Enumerable.Where) && m.GetParameters()[1].ParameterType.GetGenericArguments().Length == 2);

        private static readonly MethodInfo EnumerableCount = typeof(Enumerable).GetMethods()
            .Single(m => m.Name == nameof(Enumerable.Count) && m.GetParameters().Length == 1);

        private static readonly MethodInfo StringStartsWith = typeof(string).GetMethod(nameof(string.StartsWith), new[] { typeof(string) });

        private static string NewConfiguration()
        {
            string retVal = $"POLICY-{Guid.NewGuid():N}";
            NativeScriptHelper.AddAutoRef(retVal, typeof(DirectItem), true);
            return retVal;
        }

        /// <summary>
        /// Alles verboten, ausser den Eigenschaften von DirectItem und string.StartsWith
        /// </summary>
        private static ScriptingPolicy ItemWhitelist()
        {
            return new ScriptingPolicy { PolicyMode = PolicyMode.Deny }
                .WithTypeRestriction(typeof(DirectItem), TypeAccessMode.InstanceMember, PolicyMode.Allow)
                .WithMethodAccessRestriction(StringStartsWith, PolicyMode.Allow);
        }

        private static List<DirectItem> Items()
        {
            return new List<DirectItem> { new() { Id = 1, Name = "a" }, new() { Id = 2, Name = "b" }, new() { Id = 3, Name = "c" } };
        }

        private static object RunOnItems(string configuration, string code, ScriptingPolicy policy)
        {
            return NativeScriptHelper.RunLinqQuery(configuration, Items(), "Items", "L", code, new Dictionary<string, object>(), null, NativeScriptMode.DirectOnly, policy);
        }

        [TestMethod]
        public void Whitelist_AllowsWhatIsListed()
        {
            var filter = NativeScriptHelper.CompileExpression<Func<DirectItem, bool>>(NewConfiguration(), "F",
                "t => t.Id > 1 && t.Name.StartsWith(\"b\")", NativeScriptMode.DirectOnly, ItemWhitelist().Lock());

            CollectionAssert.AreEqual(new[] { 2 }, Items().AsQueryable().Where(filter).Select(i => i.Id).ToArray());
        }

        [TestMethod]
        public void Whitelist_DeniesWhatIsNotListed()
        {
            var ex = Assert.ThrowsExactly<ScriptSecurityException>(() => NativeScriptHelper.CompileExpression<Func<DirectItem, bool>>(NewConfiguration(), "F",
                "t => t.Name.ToUpper().StartsWith(\"B\")", NativeScriptMode.DirectOnly, ItemWhitelist().Lock()));

            StringAssert.Contains(ex.Message, "ToUpper");
        }

        [TestMethod]
        public void OpenGenericRule_CoversEveryConstruction()
        {
            // Die Regel steht auf Where<> / Count<>, aufgerufen wird Where<DirectItem> / Count<DirectItem>: eine Regel auf
            // der Definition gilt fuer jede Konstruktion. Die Erweiterungsmethode zeigt sich im Text nicht als Aufruf von
            // Enumerable - geprueft wird trotzdem, weil Roslyn sie so gebunden hat.
            var policy = ItemWhitelist()
                .WithMethodAccessRestriction(EnumerableWhere, PolicyMode.Allow)
                .WithMethodAccessRestriction(EnumerableCount, PolicyMode.Allow)
                .Lock();

            Assert.AreEqual(2, RunOnItems(NewConfiguration(), "return Global.Items.Where(i => i.Id > 1).Count();", policy));
        }

        [TestMethod]
        public void OpenGenericRule_DoesNotCoverOtherMethods()
        {
            var policy = ItemWhitelist().WithMethodAccessRestriction(EnumerableWhere, PolicyMode.Allow).Lock();

            var ex = Assert.ThrowsExactly<ScriptSecurityException>(() => RunOnItems(NewConfiguration(), "return Global.Items.Where(i => i.Id > 1).Count();", policy));
            StringAssert.Contains(ex.Message, "Count");
        }

        [TestMethod]
        public void ConstructedRule_CoversOnlyItsOwnConstruction()
        {
            // Where<int> freigegeben heisst nicht Where<DirectItem>.
            var policy = ItemWhitelist()
                .WithMethodAccessRestriction(EnumerableWhere.MakeGenericMethod(typeof(int)), PolicyMode.Allow)
                .WithMethodAccessRestriction(EnumerableCount, PolicyMode.Allow)
                .Lock();

            Assert.ThrowsExactly<ScriptSecurityException>(() => RunOnItems(NewConfiguration(), "return Global.Items.Where(i => i.Id > 1).Count();", policy));
        }

        [TestMethod]
        public void PropertyWrite_IsCheckedSeparatelyFromRead()
        {
            var policy = new ScriptingPolicy { PolicyMode = PolicyMode.Deny }
                .WithTypeRestriction(typeof(DirectItem), TypeAccessMode.Construct | TypeAccessMode.InstanceMember, PolicyMode.Allow)
                .WithPropertyAccessRestriction<DirectItem>(d => d.Name, PropertyAccessMode.Write, PolicyMode.Deny)
                .Lock();
            var configuration = NewConfiguration();

            Assert.IsNull(NativeScriptHelper.RunLinqQuery(configuration, "R", "var d = new DirectItem(); return d.Name;", new Dictionary<string, object>(), null, NativeScriptMode.DirectOnly, policy));
            var ex = Assert.ThrowsExactly<ScriptSecurityException>(() => NativeScriptHelper.RunLinqQuery(configuration, "W", "var d = new DirectItem(); d.Name = \"x\"; return d.Name;",
                new Dictionary<string, object>(), null, NativeScriptMode.DirectOnly, policy));
            StringAssert.Contains(ex.Message, "writing");
        }

        [TestMethod]
        public void Construct_IsChecked()
        {
            var policy = ItemWhitelist().Lock();

            Assert.ThrowsExactly<ScriptSecurityException>(() => NativeScriptHelper.RunLinqQuery(NewConfiguration(), "C", "return new DirectItem();",
                new Dictionary<string, object>(), null, NativeScriptMode.DirectOnly, policy));
        }

        [TestMethod]
        public void SameText_UnderAnotherPolicy_IsCheckedAgain()
        {
            // Der Pufferschluessel enthaelt die Policy: ein ungeprueft (oder unter freizuegiger Policy) uebersetztes
            // Skript darf unter einer strengeren nicht aus dem Puffer kommen.
            var configuration = NewConfiguration();
            const string code = "return Global.Items.Where(i => i.Id > 1).Count();";
            var permissive = ItemWhitelist()
                .WithMethodAccessRestriction(EnumerableWhere, PolicyMode.Allow)
                .WithMethodAccessRestriction(EnumerableCount, PolicyMode.Allow)
                .Lock();
            var strict = ItemWhitelist().Lock();

            Assert.AreEqual(2, NativeScriptHelper.RunLinqQuery(configuration, Items(), "Items", "L", code, new Dictionary<string, object>(), null, NativeScriptMode.DirectOnly));
            Assert.AreEqual(2, RunOnItems(configuration, code, permissive));
            Assert.ThrowsExactly<ScriptSecurityException>(() => RunOnItems(configuration, code, strict));
            Assert.AreEqual(2, RunOnItems(configuration, code, permissive), "Die freizuegige Policy muss danach weiter durchgehen.");
        }

        [TestMethod]
        public void Operators_ComeWithTheirType()
        {
            // DateTime.op_GreaterThan: ohne Regel auf DateTime verboten, mit irgendeiner Freigabe fuer DateTime erlaubt,
            // eine ausdrueckliche Regel auf dem Operator geht vor.
            const string code = "t => t.When > t.When";
            var greaterThan = typeof(DateTime).GetMethod("op_GreaterThan", new[] { typeof(DateTime), typeof(DateTime) });

            var ex = Assert.ThrowsExactly<ScriptSecurityException>(() => NativeScriptHelper.CompileExpression<Func<DirectItem, bool>>(NewConfiguration(), "O", code,
                NativeScriptMode.DirectOnly, ItemWhitelist().Lock()));
            StringAssert.Contains(ex.Message, "op_GreaterThan");

            var withDateTime = ItemWhitelist().WithTypeRestriction(typeof(DateTime), TypeAccessMode.InstanceMember, PolicyMode.Allow).Lock();
            Assert.IsNotNull(NativeScriptHelper.CompileExpression<Func<DirectItem, bool>>(NewConfiguration(), "O", code, NativeScriptMode.DirectOnly, withDateTime));

            var operatorDenied = ItemWhitelist()
                .WithTypeRestriction(typeof(DateTime), TypeAccessMode.InstanceMember, PolicyMode.Allow)
                .WithMethodAccessRestriction(greaterThan, PolicyMode.Deny)
                .Lock();
            Assert.ThrowsExactly<ScriptSecurityException>(() => NativeScriptHelper.CompileExpression<Func<DirectItem, bool>>(NewConfiguration(), "O", code,
                NativeScriptMode.DirectOnly, operatorDenied));
        }

        [TestMethod]
        public void Policy_RequiresDirectTranslation()
        {
            Assert.ThrowsExactly<ArgumentException>(() => RunWithMode(NativeScriptMode.Compile, ItemWhitelist().Lock()));
        }

        [TestMethod]
        public void Policy_MustBeLocked()
        {
            Assert.ThrowsExactly<ArgumentException>(() => RunWithMode(NativeScriptMode.DirectOnly, ItemWhitelist()));
        }

        [TestMethod]
        public void Policy_DisablesFallbackToCompiling()
        {
            // dynamic ist nicht direkt uebersetzbar. Ohne Policy kompiliert PreferDirect dann - mit Policy waere das ein
            // ungeprueftes Skript, also schlaegt es fehl.
            var options = (IDictionary<string, object>)new System.Dynamic.ExpandoObject();
            options["Size"] = 41;
            var policy = new ScriptingPolicy().Lock();

            Assert.ThrowsExactly<NotTranslatableException>(() => NativeScriptHelper.RunLinqQuery(NewConfiguration(), "D", "return (int)Global.Opt.Size + 1;",
                new Dictionary<string, object> { ["Opt"] = options }, null, NativeScriptMode.PreferDirect, policy));
        }

        private static object RunWithMode(NativeScriptMode mode, ScriptingPolicy policy)
        {
            return NativeScriptHelper.RunLinqQuery(NewConfiguration(), "M", "return 1;", new Dictionary<string, object>(), null, mode, policy);
        }
    }
}
