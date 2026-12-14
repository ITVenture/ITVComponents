using System;
using System.Collections.Generic;
using System.Linq;
using ITVComponents.WebCoreToolkit.Caching;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// Wann eine mandantenbezogene Aenderung einen Empfaenger betrifft. Baum: root(1) - branch(2) - shop(3),
    /// daneben other(4).
    /// </summary>
    [TestClass]
    public class TenantChangeConcernsTests
    {
        private static readonly FakeHierarchy Tree = new();

        [TestMethod]
        public void GlobalConcernsEverybody()
            => Assert.IsTrue(new TenantChange("Security", null, false).Concerns("other", Tree));

        [TestMethod]
        public void OwnTenantConcerns()
            => Assert.IsTrue(new TenantChange("Data", new[] { 3 }, false).Concerns("shop", Tree));

        [TestMethod]
        public void OtherTenantDoesNotConcern()
            => Assert.IsFalse(new TenantChange("Data", new[] { 3 }, false).Concerns("other", Tree));

        [TestMethod]
        public void AncestorConcernsWhenInheritedDownwards()
            => Assert.IsTrue(new TenantChange("Security", new[] { 1 }, true).Concerns("shop", Tree));

        [TestMethod]
        public void AncestorDoesNotConcernWhenNotInherited()
            => Assert.IsFalse(new TenantChange("Data", new[] { 1 }, false).Concerns("shop", Tree));

        [TestMethod]
        public void DescendantNeverConcernsTheParent()
            => Assert.IsFalse(new TenantChange("Security", new[] { 3 }, true).Concerns("root", Tree));

        [TestMethod]
        public void UnknownTenantConcerns()
            => Assert.IsTrue(new TenantChange("Data", new[] { 3 }, false).Concerns("nobody", Tree));

        [TestMethod]
        public void NoTenantConcerns()
            => Assert.IsTrue(new TenantChange("Data", new[] { 3 }, false).Concerns(null, Tree));

        [TestMethod]
        public void NoHierarchyConcerns()
            => Assert.IsTrue(new TenantChange("Data", new[] { 3 }, false).Concerns("other", null));

        private sealed class FakeHierarchy : ITenantHierarchy
        {
            private readonly Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase)
            {
                ["root"] = 1, ["branch"] = 2, ["shop"] = 3, ["other"] = 4
            };

            private readonly Dictionary<int, int?> parents = new() { [1] = null, [2] = 1, [3] = 2, [4] = null };

            public int? IdOf(string tenantName) => ids.TryGetValue(tenantName, out var id) ? id : null;

            public string NameOf(int tenantId) => ids.FirstOrDefault(kv => kv.Value == tenantId).Key;

            public IReadOnlyList<int> AncestorsOf(int tenantId)
            {
                var result = new List<int>();
                while (parents.TryGetValue(tenantId, out var parent) && parent != null)
                {
                    result.Add(parent.Value);
                    tenantId = parent.Value;
                }

                return result;
            }
        }
    }
}
