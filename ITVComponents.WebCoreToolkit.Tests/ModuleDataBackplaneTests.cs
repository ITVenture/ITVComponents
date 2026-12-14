using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ITVComponents.WebCoreToolkit.Backplane;
using ITVComponents.WebCoreToolkit.Extensions;
using ITVComponents.WebCoreToolkit.Navigation.ModuleData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// Modul-Meldungen zwischen zwei Instanzen: A meldet, B bekommt sie als "von aussen" markiert, und nichts kreist.
    /// </summary>
    [TestClass]
    public class ModuleDataBackplaneTests
    {
        private static IModuleDataNotifier Node(TestBus bus, bool backplaneFirst = true)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IChangeBackplane>(new TestBackplane(bus));
            if (backplaneFirst)
            {
                services.AddModuleDataBackplane();
                services.AddModuleDataNotifications();
            }
            else
            {
                services.AddModuleDataNotifications();
                services.AddModuleDataBackplane();
            }

            return services.BuildServiceProvider().GetRequiredService<IModuleDataNotifier>();
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void ChangeReachesOtherNode_MarkedRemote(bool backplaneFirst)
        {
            var bus = new TestBus();
            var a = Node(bus, backplaneFirst);
            var b = Node(bus, backplaneFirst);
            var onA = new BlockingCollection<ModuleDataChange>();
            var onB = new BlockingCollection<ModuleDataChange>();
            a.Changed += onA.Add;
            b.Changed += onB.Add;

            a.Publish(new ModuleDataChange("/Calendar/Bookings", new[] { 3, 2 }, new[] { "Bookings.View" }, "Admin", "list", ModuleDataOrigins.Mvc));

            Assert.IsTrue(onA.TryTake(out var local, 5000), "A must see its own change");
            Assert.IsFalse(local.IsRemote);
            Assert.IsTrue(onB.TryTake(out var remote, 5000), "B must see A's change");
            Assert.IsTrue(remote.IsRemote);
            Assert.AreEqual("/Calendar/Bookings", remote.ModuleUrl);
            CollectionAssert.AreEquivalent(new[] { 3, 2 }, remote.TenantIds.ToArray());
            CollectionAssert.AreEqual(new[] { "Bookings.View" }, remote.RequiredPermissions);
            Assert.AreEqual("Admin", remote.RoleName);
            Assert.AreEqual("list", remote.ListName);
            Assert.AreEqual(ModuleDataOrigins.Mvc, remote.Origin);

            Thread.Sleep(200);
            Assert.AreEqual(0, onA.Count, "A must not receive its own echo");
            Assert.AreEqual(0, onB.Count, "B must see it once");
            Assert.AreEqual(1, bus.Published);
        }

        [TestMethod]
        public void GlobalChange_StaysGlobal()
        {
            var bus = new TestBus();
            var a = Node(bus);
            var b = Node(bus);
            var onB = new BlockingCollection<ModuleDataChange>();
            b.Changed += onB.Add;

            a.Publish(new ModuleDataChange("/m", null));

            Assert.IsTrue(onB.TryTake(out var remote, 5000));
            Assert.IsTrue(remote.IsGlobal);
        }

        [TestMethod]
        public void RemoteChangePublishedAgain_IsNotSentOut()
        {
            var bus = new TestBus();
            var a = Node(bus);
            var b = Node(bus);
            var onB = new BlockingCollection<ModuleDataChange>();
            b.Changed += onB.Add;
            a.Publish(new ModuleDataChange("/m", null));
            Assert.IsTrue(onB.TryTake(out var remote, 5000));

            b.Publish(remote);

            Assert.AreEqual(1, bus.Published);
        }

        internal sealed class TestBus
        {
            private readonly List<TestBackplane> members = new();

            public int Published;

            public void Join(TestBackplane member) => members.Add(member);

            public void Send(string channel, string message)
            {
                Interlocked.Increment(ref Published);
                foreach (var m in members.ToArray())
                {
                    m.Deliver(channel, message);
                }
            }
        }

        internal sealed class TestBackplane : IChangeBackplane
        {
            public TestBackplane(TestBus bus)
            {
                Bus = bus;
                bus.Join(this);
            }

            private TestBus Bus { get; }

            public event Action<string, string> Received;

            public void Publish(string channel, string message) => Bus.Send(channel, message);

            public void Subscribe(string channel)
            {
            }

            public void Deliver(string channel, string message) => Received?.Invoke(channel, message);
        }
    }
}
