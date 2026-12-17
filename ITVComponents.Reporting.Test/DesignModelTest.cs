using System;
using System.Linq;
using ITVComponents.Reporting.Design;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ITVComponents.Reporting.Test
{
    [TestClass]
    public class DesignModelTest
    {
        /// <summary>
        /// The lists of the elements are found by their types, so extensions need no designer code of their own
        /// </summary>
        [TestMethod]
        public void SlotsAreFoundByType()
        {
            Assert.AreEqual("Header:Flow, Body:Flow, Footer:Flow, Empty:Flow",
                string.Join(", ", DesignReflection.SlotsOf(new LoopElement()).Select(n => $"{n.Property.Name}:{n.Kind}")));
            Assert.AreEqual("Cases:Groups, Default:Flow",
                string.Join(", ", DesignReflection.SlotsOf(new SwitchElement()).Select(n => $"{n.Property.Name}:{n.Kind}")));
            Assert.AreEqual("Elements:Positioned",
                string.Join(", ", DesignReflection.SlotsOf(new BandElement()).Select(n => $"{n.Property.Name}:{n.Kind}")));
            Assert.AreEqual("Layers:Items, PageHeader:Flow, PageFooter:Flow, Body:Flow",
                string.Join(", ", DesignReflection.SlotsOf(new ReportDefinition()).Select(n => $"{n.Property.Name}:{n.Kind}")));
        }

        /// <summary>
        /// The property grid gets the editable values; lists of elements are left to the outline, hidden properties are left out
        /// </summary>
        [TestMethod]
        public void PropertiesForTheGrid()
        {
            var text = DesignReflection.PropertiesOf(typeof(TextElement)).ToDictionary(n => n.Property.Name);
            Assert.AreEqual("Name", DesignReflection.PropertiesOf(typeof(TextElement)).First().Property.Name, "base class first");
            Assert.AreEqual(PropertyEditorKind.Nested, text["Font"].Editor);
            Assert.AreEqual(PropertyEditorKind.Number, text["MaxHeight"].Editor);
            Assert.IsTrue(text["MaxHeight"].IsNullable);
            Assert.AreEqual(PropertyEditorKind.Enum, text["HorizontalAlignment"].Editor);
            Assert.AreEqual(PropertyEditorKind.Binary, DesignReflection.PropertiesOf(typeof(ImageElement)).Single(n => n.Property.Name == "Data").Editor);

            var report = DesignReflection.PropertiesOf(typeof(ReportDefinition)).ToDictionary(n => n.Property.Name);
            CollectionAssert.AreEquivalent(new[] { "Name", "Page", "Layers" }, report.Keys.ToArray());
            Assert.AreEqual(PropertyEditorKind.ItemList, report["Layers"].Editor);
            Assert.IsFalse(DesignReflection.PropertiesOf(typeof(SwitchElement)).Any(n => n.Property.Name == "Cases"), "cases are edited in the outline");
            Assert.AreEqual("Visible when", DesignReflection.DisplayName("VisibleWhen"));
        }

        /// <summary>
        /// Changes can be undone and redone; undo gives back exactly the earlier markup
        /// </summary>
        [TestMethod]
        public void ChangesUndoAndRedo()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            var initial = model.GetMarkup();
            var body = DesignReflection.SlotsOf(model.Report).Single(n => n.Property.Name == "Body");

            var loop = (LoopElement)model.AddElement(body, "loop");
            Assert.AreSame(loop, model.Selected);
            var loopBody = DesignReflection.SlotsOf(loop).Single(n => n.Property.Name == "Body");
            var band = (BandElement)model.AddElement(loopBody, "band");
            var text = model.AddPositioned(DesignReflection.SlotsOf(band).Single(), "text", 5, 2);
            model.SetBounds(text, 10, 3, 50, 6);
            model.SetValue(text, typeof(TextElement).GetProperty("Text"), "{Item.Name}");
            Assert.AreSame(band, model.OwnerOf(text));
            Assert.AreSame(loopBody.Items, model.SlotOf(band).Items);
            var changed = model.GetMarkup();

            for (int i = 0; i < 5; i++)
            {
                model.Undo();
            }

            Assert.AreEqual(initial, model.GetMarkup());
            Assert.IsFalse(model.CanUndo);
            Assert.IsNull(model.Selected);
            for (int i = 0; i < 5; i++)
            {
                model.Redo();
            }

            Assert.AreEqual(changed, model.GetMarkup());
            Assert.IsFalse(model.CanRedo);
        }

        /// <summary>
        /// Move within a list, into another list, remove; never into itself
        /// </summary>
        [TestMethod]
        public void MoveAndRemove()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            var body = DesignReflection.SlotsOf(model.Report).Single(n => n.Property.Name == "Body");
            var first = (BandElement)body.Items[0];
            var section = (SectionElement)model.AddElement(body, "section");
            var inner = DesignReflection.SlotsOf(section).Single();

            Assert.IsTrue(model.Move(section, -1));
            Assert.AreSame(section, body.Items[0]);
            Assert.IsFalse(model.Move(section, -1), "already first");
            model.MoveTo(first, inner);
            Assert.AreSame(first, inner.Items.Cast<object>().Single());
            Assert.AreEqual(1, body.Items.Count);
            Assert.ThrowsExactly<ArgumentException>(() => model.MoveTo(section, inner));
            Assert.ThrowsExactly<ArgumentException>(() => model.AddElement(inner, "text"), "a text is no flow element");

            model.Select(first);
            model.Remove(section);
            Assert.AreEqual(0, body.Items.Count);
            Assert.IsNull(model.Selected, "the selection was inside the removed section");
        }

        /// <summary>
        /// A copy is deep and independent of the original
        /// </summary>
        [TestMethod]
        public void DuplicateIsDeep()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            var band = (BandElement)model.Report.Body[0];
            var text = (TextElement)model.AddPositioned(DesignReflection.SlotsOf(band).Single(), "text", 1, 1);

            var copy = (BandElement)model.Duplicate(band);

            Assert.AreEqual(2, model.Report.Body.Count);
            Assert.AreNotSame(text, copy.Elements.Single());
            Assert.AreNotSame(text.Font, ((TextElement)copy.Elements.Single()).Font);
            Assert.AreSame(copy, model.Selected);
        }

        /// <summary>
        /// Groups (cases of a switch) and plain items (layers) are added as objects of their type
        /// </summary>
        [TestMethod]
        public void GroupsAndItems()
        {
            var model = new ReportDesignModel(new ReportElementRegistry());
            var body = DesignReflection.SlotsOf(model.Report).Single(n => n.Property.Name == "Body");
            var switchElement = (SwitchElement)model.AddElement(body, "switch");

            var switchCase = model.AddItem(DesignReflection.SlotsOf(switchElement).Single(n => n.Kind == SlotKind.Groups));
            var layer = model.AddItem(model.Report, typeof(ReportDefinition).GetProperty("Layers"));

            Assert.IsInstanceOfType<SwitchCase>(switchCase);
            Assert.AreSame(switchCase, model.Selected);
            Assert.AreSame(switchElement, model.OwnerOf(switchCase));
            Assert.IsInstanceOfType<LayerDefinition>(layer);
            model.RemoveItem(model.Report, typeof(ReportDefinition).GetProperty("Layers"), layer);
            Assert.AreEqual(0, model.Report.Layers.Count);
        }
    }
}
