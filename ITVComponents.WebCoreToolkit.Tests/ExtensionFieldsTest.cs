using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ITVComponents.WebCoreToolkit.Configuration;
using ITVComponents.WebCoreToolkit.ExtensionFields;
using ITVComponents.WebCoreToolkit.ExtensionFields.Impl;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    [TestClass]
    public class ExtensionFieldsTest
    {
        private const string Key = "Test.CustomerFields";

        /// <summary>The JSON as MiniStore stores it today (CustomerFieldsDefinition): must read unchanged.</summary>
        private const string MiniStoreJson = """
            {"Tabs":[{"Label":"{\"de\":\"Vorlieben\",\"Default\":\"Preferences\"}","Groups":[{"Label":null,"Fields":[
              {"Name":"Color","Label":null,"Kind":"Choice","Required":true,"Retired":false,"HelpText":null,
               "Choices":[{"Value":"blue","Label":"Blau"},{"Value":"red","Label":null}],"ColumnSpan":6,"MaxLength":null,"Min":null,"Max":null,
               "Pattern":null,"PatternSyntax":"Wildcard","PatternMessage":null},
              {"Name":"Discount","Kind":"Number","Min":0,"Max":50,"PatternSyntax":"Regex"},
              {"Name":"OldCode","Kind":"Text","Retired":true}]}]}]}
            """;

        [TestMethod]
        public void DefinitionReadsTheMiniStoreShape()
        {
            var definition = ExtensionFieldsDefinition.FromJson(MiniStoreJson);
            var fields = definition.AllFields.ToList();
            Assert.HasCount(3, fields);
            Assert.AreEqual(ExtensionFieldKind.Choice, fields[0].Kind);
            Assert.AreEqual("Blau", fields[0].Choices[0].Label);
            Assert.AreEqual(ExtensionFieldKind.Number, fields[1].Kind);
            Assert.AreEqual(50m, fields[1].Max);
            Assert.AreEqual(ExtensionFieldPatternSyntax.Regex, fields[1].PatternSyntax);
            Assert.IsTrue(fields[2].Retired);
            Assert.AreSame(fields[1], definition.Find("discount"));

            var json = definition.ToJson();
            StringAssert.Contains(json, "\"Kind\":\"Number\"");
            StringAssert.Contains(json, "\"PatternSyntax\":\"Regex\"");
            Assert.DoesNotContain("AllFields", json);
            Assert.AreEqual(json, definition.Clone().ToJson());
        }

        [TestMethod]
        public void ValidatorChecksFieldsAndTheDefinitionInForce()
        {
            var previous = ExtensionFieldsDefinition.FromJson(MiniStoreJson);

            Assert.IsTrue(ExtensionFieldsValidator.Validate(previous.Clone(), previous).IsOk);

            var removed = previous.Clone();
            removed.Tabs[0].Groups[0].Fields.RemoveAt(2);
            Assert.AreEqual(new ExtensionFieldsCheck(ExtensionFieldsProblem.FieldRemoved, "OldCode"), ExtensionFieldsValidator.Validate(removed, previous));

            var kindChanged = previous.Clone();
            kindChanged.Find("Discount").Kind = ExtensionFieldKind.Text;
            Assert.AreEqual(ExtensionFieldsProblem.KindChanged, ExtensionFieldsValidator.Validate(kindChanged, previous).Problem);

            Assert.AreEqual(ExtensionFieldsProblem.NameInvalid, Check(new ExtensionField { Name = "1st" }));
            Assert.AreEqual(ExtensionFieldsProblem.NameInvalid, Check(new ExtensionField { Name = "a\"b" }));
            Assert.AreEqual(ExtensionFieldsProblem.NameMissing, Check(new ExtensionField { Name = " " }));
            Assert.AreEqual(ExtensionFieldsProblem.NameDuplicate, ExtensionFieldsValidator.ValidateField(new ExtensionField { Name = "color" }, new[] { "Color" }).Problem);
            Assert.AreEqual(ExtensionFieldsProblem.ChoicesMissing, Check(new ExtensionField { Name = "Tags", Kind = ExtensionFieldKind.MultiChoice }));
            Assert.AreEqual(ExtensionFieldsProblem.ChoiceDuplicate, Check(new ExtensionField
            {
                Name = "Tags", Kind = ExtensionFieldKind.Choice, Choices = new() { new() { Value = "a" }, new() { Value = " a " } }
            }));
            Assert.AreEqual(ExtensionFieldsProblem.RangeInvalid, Check(new ExtensionField { Name = "N", Kind = ExtensionFieldKind.Number, Min = 5, Max = 1 }));
            Assert.AreEqual(ExtensionFieldsProblem.PatternInvalid, Check(new ExtensionField { Name = "P", Pattern = "a(", PatternSyntax = ExtensionFieldPatternSyntax.Regex }));
            Assert.AreEqual(ExtensionFieldsProblem.None, Check(new ExtensionField { Name = "P", Pattern = "a(", PatternSyntax = ExtensionFieldPatternSyntax.Wildcard }));
        }

        [TestMethod]
        public void NormalizeTrimsAndDropsWhatDoesNotBelong()
        {
            var definition = new ExtensionFieldsDefinition
            {
                Tabs = new()
                {
                    null,
                    new ExtensionFieldTab
                    {
                        Label = "  ", Groups = new()
                        {
                            new ExtensionFieldGroup
                            {
                                Fields = new()
                                {
                                    null,
                                    new ExtensionField { Name = " Color ", Kind = ExtensionFieldKind.Choice, Choices = new() { new() { Value = " blue " }, new() { Value = "" }, null } },
                                    new ExtensionField { Name = "Text", Choices = new() { new() { Value = "x" } }, HelpText = " " }
                                }
                            }
                        }
                    }
                }
            };

            ExtensionFieldsValidator.Normalize(definition);
            var fields = definition.AllFields.ToList();
            Assert.HasCount(1, definition.Tabs);
            Assert.IsNull(definition.Tabs[0].Label);
            Assert.HasCount(2, fields);
            Assert.AreEqual("Color", fields[0].Name);
            Assert.AreEqual("blue", fields[0].Choices.Single().Value);
            Assert.IsNull(fields[1].Choices);
            Assert.IsNull(fields[1].HelpText);
        }

        [TestMethod]
        public async Task EffectiveDefinitionFollowsTheTreeAndStopsBelowTheBoundary()
        {
            var host = new Host();
            host.Rows.Add(1, Definition("OperatorField"));
            host.Rows.Add(2, Definition("ShopField"));

            Assert.AreEqual(2, (await host.Store.GetEffectiveAsync(Key, 3)).TenantId, "the branch inherits from its shop");
            Assert.AreEqual("Shop", (await host.Store.GetEffectiveAsync(Key, 3)).TenantName);
            Assert.AreEqual(1, (await host.Store.GetEffectiveAsync(Key, 4)).TenantId, "without boundary the operator's reaches every shop");

            var bounded = new Host(o => o.StopBelowTenant = "operator");
            bounded.Rows.Add(1, Definition("OperatorField"));
            bounded.Rows.Add(2, Definition("ShopField"));
            Assert.IsNull(await bounded.Store.GetEffectiveAsync(Key, 4), "the operator's definition is not the shops'");
            Assert.AreEqual(2, (await bounded.Store.GetEffectiveAsync(Key, 3)).TenantId);
            Assert.AreEqual("OperatorField", (await bounded.Store.GetEffectiveAsync(Key, 1)).Definition.AllFields.Single().Name, "the operator itself keeps its own");
        }

        [TestMethod]
        public async Task NonInheritableRowsAreSkippedAndABrokenOneIsADoorstop()
        {
            var host = new Host();
            host.Rows.Add(1, Definition("OperatorField"));
            host.Rows.Add(2, Definition("ShopField"), inheritable: false);

            Assert.AreEqual(1, (await host.Store.GetEffectiveAsync(Key, 3)).TenantId, "the shop keeps its own for itself");
            Assert.AreEqual(2, (await host.Store.GetEffectiveAsync(Key, 2)).TenantId);

            host.Rows.Add(3, "{ not json");
            Assert.IsNull(await host.Store.GetEffectiveAsync(Key, 3), "a broken own definition must not let the operator's apply");
        }

        [TestMethod]
        public async Task EditingAndSavingAtTheCurrentTenant()
        {
            var host = new Host();
            host.Rows.Add(2, Definition("ShopField"));
            host.Context.TenantName = "Branch";

            var state = await host.Store.GetForEditingAsync(Key);
            Assert.AreEqual(3, state.TenantId);
            Assert.IsNull(state.Own);
            Assert.AreEqual(2, state.Inherited.TenantId);

            Assert.AreEqual(ExtensionFieldsSaveOutcome.NotAllowed, (await host.Store.SaveAsync(Key, ExtensionFieldsDefinition.FromJson(Definition("X")))).Outcome, "no permission");
            host.Context.Permissions.Add("Customers.Fields.Write");
            Assert.AreEqual(ExtensionFieldsSaveOutcome.NotAllowed, (await host.Store.SaveAsync("Unknown.Key", ExtensionFieldsDefinition.FromJson(Definition("X")))).Outcome, "unregistered key");

            var invalid = await host.Store.SaveAsync(Key, ExtensionFieldsDefinition.FromJson(Definition("Other")));
            Assert.AreEqual(ExtensionFieldsSaveOutcome.Invalid, invalid.Outcome);
            Assert.AreEqual(new ExtensionFieldsCheck(ExtensionFieldsProblem.FieldRemoved, "ShopField"), invalid.Check);

            var mine = ExtensionFieldsDefinition.FromJson(Definition("ShopField"));
            mine.Tabs[0].Groups[0].Fields.Add(new ExtensionField { Name = " BranchField ", Kind = ExtensionFieldKind.Date });
            Assert.AreEqual(ExtensionFieldsSaveOutcome.Saved, (await host.Store.SaveAsync(Key, mine)).Outcome);
            Assert.AreEqual(Key, host.Settings.LastKey);

            state = await host.Store.GetForEditingAsync(Key);
            Assert.IsNotNull(state.Own);
            Assert.IsNull(state.Inherited);
            Assert.AreEqual("BranchField", state.Own.Find("branchfield").Name);
        }

        [TestMethod]
        public async Task CatalogFindsEntitiesAndTheirFields()
        {
            var host = new Host();
            var json = ExtensionFieldsDefinition.FromJson(MiniStoreJson).ToJson();
            host.Rows.Add(2, json);
            host.Context.TenantName = "Shop";

            var entity = host.Catalog.For(typeof(CustomerProxy)).Single();
            Assert.AreEqual(typeof(Customer), entity.EntityType);
            Assert.AreEqual(nameof(Customer.CustomFields), entity.PropertyName);
            Assert.AreEqual("Customer", entity.Label);
            Assert.IsEmpty(host.Catalog.For(typeof(string)));

            var fields = await host.Catalog.GetFieldsAsync(entity);
            Assert.HasCount(3, fields);
            Assert.AreEqual("Color", fields[0].Label, "no label: the name");
            Assert.HasCount(2, fields[0].Choices);
            Assert.AreEqual(typeof(decimal?), fields[1].ValueType);
            Assert.IsTrue(fields[2].Retired);

            Assert.IsEmpty(await host.Catalog.GetFieldsAsync(entity, 4), "nothing applies at the other shop");
        }

        [TestMethod]
        public void ValuesAreReadAndWrittenInvariant()
        {
            var values = ExtensionFieldValues.TryParse("{\"a\":\"x\",\"n\":7.5,\"b\":true,\"z\":null}");
            Assert.AreEqual("x", values["a"]);
            Assert.AreEqual("7.5", values["n"]);
            Assert.AreEqual("true", values["b"]);
            Assert.IsNull(values["z"]);
            Assert.IsEmpty(ExtensionFieldValues.TryParse(null));
            Assert.IsNull(ExtensionFieldValues.TryParse("[1]"));
            Assert.IsNull(ExtensionFieldValues.TryParse("{ broken"));

            Assert.AreEqual("{\"a\":\"x\"}", ExtensionFieldValues.ToJson(new Dictionary<string, string> { ["a"] = "x", ["b"] = "", ["c"] = null }));
            Assert.IsNull(ExtensionFieldValues.ToJson(new Dictionary<string, string>()));

            Assert.AreEqual("1234.5", ExtensionFieldValues.Format(1234.5m, ExtensionFieldKind.Number));
            Assert.AreEqual("2020-05-01", ExtensionFieldValues.Format(new DateTime(2020, 5, 1, 13, 0, 0), ExtensionFieldKind.Date));
            Assert.AreEqual("2020-05-01T13:00:00", ExtensionFieldValues.Format(new DateTime(2020, 5, 1, 13, 0, 0), ExtensionFieldKind.DateTime));
            Assert.AreEqual("[\"a\",\"b\"]", ExtensionFieldValues.Format(new[] { "a", "b" }, ExtensionFieldKind.MultiChoice));
            Assert.AreEqual("false", ExtensionFieldValues.Format(false, ExtensionFieldKind.Boolean));

            Assert.AreEqual(-7.5m, ExtensionFieldValues.AsNumber("-7.5"));
            Assert.IsNull(ExtensionFieldValues.AsNumber("1,000"), "no thousands separator: the SQL does not read it either");
            Assert.IsTrue(ExtensionFieldValues.AsBoolean("True"));
            Assert.AreEqual(new DateTime(2020, 5, 1), ExtensionFieldValues.AsDateTime("2020-05-01"));
            CollectionAssert.AreEqual(new[] { "a", "b" }, ExtensionFieldValues.AsList("[\"a\",\"b\"]").ToArray());
            Assert.IsEmpty(ExtensionFieldValues.AsList("a,b"));
        }

        [TestMethod]
        public void OptionsRejectWhatIsNoProperty()
        {
            var options = new ExtensionFieldsOptions();
            Assert.ThrowsExactly<ArgumentException>(() => options.Entity<Customer>(c => c.CustomFields.Trim(), Key));
            Assert.ThrowsExactly<ArgumentException>(() => options.Entity<Customer>(c => c.CustomFields, " "));
            options.Entity<Customer>(c => c.CustomFields, Key).Entity<Customer>(c => c.CustomFields, "Other");
            Assert.AreEqual("Other", options.Entities.Single().SettingsKey, "registering the same property again replaces it");
        }

        private static ExtensionFieldsProblem Check(ExtensionField field)
            => ExtensionFieldsValidator.ValidateField(field, Array.Empty<string>()).Problem;

        private static string Definition(params string[] fieldNames)
            => new ExtensionFieldsDefinition
            {
                Tabs = new()
                {
                    new ExtensionFieldTab
                    {
                        Groups = new() { new ExtensionFieldGroup { Fields = fieldNames.Select(n => new ExtensionField { Name = n }).ToList() } }
                    }
                }
            }.ToJson();

        public class Customer
        {
            public int Id { get; set; }

            public string CustomFields { get; set; }
        }

        public class CustomerProxy : Customer
        {
        }

        /// <summary>Operator (1) - Shop (2) - Branch (3), and OtherShop (4) below the operator.</summary>
        private sealed class Host
        {
            public Host(Action<ExtensionFieldsOptions> configure = null)
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddExtensionFields(o =>
                {
                    o.Entity<Customer>(c => c.CustomFields, Key, "Customers.Fields.Write");
                    configure?.Invoke(o);
                });
                services.AddSingleton<ITenantHierarchy>(new FakeHierarchy());
                services.AddSingleton<ITenantSettingRows>(Rows);
                services.AddSingleton<IExtensionFieldContext>(Context);
                Settings = new FakeSettings(Rows, Context);
                services.AddSingleton<IScopedSettingsProvider>(Settings);
                var provider = services.BuildServiceProvider();
                var scope = provider.CreateScope();
                Store = scope.ServiceProvider.GetRequiredService<IExtensionFieldDefinitionStore>();
                Catalog = scope.ServiceProvider.GetRequiredService<IExtensionFieldCatalog>();
            }

            public FakeRows Rows { get; } = new();

            public FakeContext Context { get; } = new();

            public FakeSettings Settings { get; }

            public IExtensionFieldDefinitionStore Store { get; }

            public IExtensionFieldCatalog Catalog { get; }
        }

        private sealed class FakeHierarchy : ITenantHierarchy
        {
            private static readonly Dictionary<int, (string Name, int? Parent)> Tenants = new()
            {
                [1] = ("Operator", null), [2] = ("Shop", 1), [3] = ("Branch", 2), [4] = ("OtherShop", 1)
            };

            public int? IdOf(string tenantName)
                => Tenants.Where(n => string.Equals(n.Value.Name, tenantName, StringComparison.OrdinalIgnoreCase)).Select(n => (int?)n.Key).FirstOrDefault();

            public string NameOf(int tenantId) => Tenants.TryGetValue(tenantId, out var t) ? t.Name : null;

            public IReadOnlyList<int> AncestorsOf(int tenantId)
            {
                var retVal = new List<int>();
                while (Tenants.TryGetValue(tenantId, out var t) && t.Parent is { } parent)
                {
                    retVal.Add(parent);
                    tenantId = parent;
                }

                return retVal;
            }
        }

        private sealed class FakeRows : ITenantSettingRows
        {
            private readonly List<(int TenantId, string Key, string Value, bool Inheritable)> rows = new();

            public void Add(int tenantId, string value, bool inheritable = true, string key = Key)
            {
                rows.RemoveAll(n => n.TenantId == tenantId && n.Key == key);
                rows.Add((tenantId, key, value, inheritable));
            }

            public Task<IReadOnlyList<TenantSettingRow>> ReadAsync(string key, IReadOnlyCollection<int> tenantIds, bool jsonSetting, CancellationToken cancellationToken = default)
            {
                Assert.IsTrue(jsonSetting);
                IReadOnlyList<TenantSettingRow> retVal = rows.Where(n => n.Key == key && tenantIds.Contains(n.TenantId))
                    .Select(n => new TenantSettingRow(n.TenantId, n.Value, n.Inheritable)).ToList();
                return Task.FromResult(retVal);
            }
        }

        private sealed class FakeContext : IExtensionFieldContext
        {
            public string TenantName { get; set; }

            public HashSet<string> Permissions { get; } = new();

            public string CurrentTenantName => TenantName;

            public bool HasAll(string[] permissions) => permissions.All(Permissions.Contains);
        }

        private sealed class FakeSettings : IScopedSettingsProvider
        {
            private readonly FakeRows rows;
            private readonly FakeContext context;

            public FakeSettings(FakeRows rows, FakeContext context)
            {
                this.rows = rows;
                this.context = context;
            }

            public string LastKey { get; private set; }

            public string GetJsonSetting(string key) => throw new NotSupportedException();

            public string GetLiteralSetting(string key) => throw new NotSupportedException();

            public string GetJsonSetting(string key, string explicitUserScope) => throw new NotSupportedException();

            public string GetLiteralSetting(string key, string explicitUserScope) => throw new NotSupportedException();

            public void UpdateJsonSetting(string key, string explicitUserScope, string value, SettingInheritance inheritance = SettingInheritance.Default)
            {
                Assert.IsNull(explicitUserScope);
                LastKey = key;
                rows.Add(new FakeHierarchy().IdOf(context.TenantName).Value, value, inheritance == SettingInheritance.Default, key);
            }

            public void UpdateLiteralSetting(string key, string explicitUserScope, string value, SettingInheritance inheritance = SettingInheritance.Default)
                => throw new NotSupportedException();
        }
    }
}
