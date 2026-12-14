using ITVComponents.WebCoreToolkit.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.WebCoreToolkit.Tests
{
    /// <summary>
    /// Die Zahl am Menueintrag: das "..." der Eltern steht fuer die Zahlen der Kinder und muss mit ihnen kommen
    /// und gehen. Die eigene Zahl eines Eintrags wird dabei nie ueberschrieben.
    /// </summary>
    [TestClass]
    public class NavigationMenuCounterTests
    {
        private static NavigationMenu Tree(out NavigationMenu parent, out NavigationMenu child)
        {
            var root = new NavigationMenu { DisplayName = "root" };
            parent = new NavigationMenu { DisplayName = "Kalender" };
            child = new NavigationMenu { DisplayName = "Buchungen", Url = "/Calendar/Bookings", ModuleUrl = "/Calendar/Bookings" };
            parent.Children.Add(child);
            root.Children.Add(parent);
            return root;
        }

        [TestMethod]
        public void ParentShowsDotsWhileChildHasNumber()
        {
            var root = Tree(out var parent, out var child);
            child.CounterVal = "3";
            root.CleanUp("/Home", "de");

            Assert.AreEqual("...", parent.CounterVal);
            Assert.IsTrue(parent.CounterIsAggregate);
        }

        [TestMethod]
        public void DotsDisappearWhenChildLosesItsNumber()
        {
            var root = Tree(out var parent, out var child);
            child.CounterVal = "3";
            root.CleanUp("/Home", "de");

            child.CounterVal = null;
            root.RecalculateAggregateCounters();

            Assert.IsNull(parent.CounterVal);
            Assert.IsFalse(parent.CounterIsAggregate);
        }

        [TestMethod]
        public void DotsAppearWhenChildGetsANumberLater()
        {
            var root = Tree(out var parent, out var child);
            root.CleanUp("/Home", "de");
            Assert.IsNull(parent.CounterVal);

            child.CounterVal = "1";
            root.RecalculateAggregateCounters();

            Assert.AreEqual("...", parent.CounterVal);
        }

        [TestMethod]
        public void OwnNumberIsNeverReplaced()
        {
            var root = Tree(out var parent, out var child);
            parent.CounterVal = "7";
            child.CounterVal = "3";
            root.CleanUp("/Home", "de");

            child.CounterVal = null;
            root.RecalculateAggregateCounters();

            Assert.AreEqual("7", parent.CounterVal);
            Assert.IsFalse(parent.CounterIsAggregate);
        }

        [TestMethod]
        public void ActiveChildDoesNotRaiseDots()
        {
            var root = Tree(out var parent, out var child);
            child.CounterVal = "3";
            root.CleanUp("/Calendar/Bookings", "de");

            Assert.IsTrue(child.Active);
            Assert.IsNull(parent.CounterVal);
        }
    }
}
