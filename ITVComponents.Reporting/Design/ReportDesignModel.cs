using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using ITVComponents.Reporting.Model;
using ITVComponents.Reporting.Model.Elements;
using ITVComponents.Reporting.Serialization;

namespace ITVComponents.Reporting.Design
{
    /// <summary>
    /// The state of a report designer, independent of the UI: the report, the selection, the changes with undo and redo
    /// </summary>
    /// <remarks>
    /// Every change goes through this class, so it can be undone: before a change the markup is kept. Undo and redo load a
    /// kept markup, so they create new objects; the selection is cleared then.
    /// </remarks>
    public sealed class ReportDesignModel
    {
        private const int MaxUndo = 100;

        private readonly List<string> undo = new();
        private readonly List<string> redo = new();
        private Dictionary<object, int> ids = new(ReferenceEqualityComparer.Instance);
        private Dictionary<int, object> objects = new();
        private int nextId;

        /// <summary>
        /// Initializes a new design model
        /// </summary>
        /// <param name="registry">the registry with the element kinds the designer offers</param>
        /// <param name="report">the report to edit, or null for a new one</param>
        public ReportDesignModel(ReportElementRegistry registry, ReportDefinition report = null)
        {
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            Report = report ?? CreateNew();
        }

        /// <summary>Raised after every change, undo and redo, and when the selection changes</summary>
        public event Action Changed;

        /// <summary>Gets the registry</summary>
        public ReportElementRegistry Registry { get; }

        /// <summary>Gets the report</summary>
        public ReportDefinition Report { get; private set; }

        /// <summary>Gets the selected object: an element, a group (case of a switch) or the report itself</summary>
        public object Selected { get; private set; }

        /// <summary>Gets whether there is a change to undo</summary>
        public bool CanUndo => undo.Count != 0;

        /// <summary>Gets whether there is an undone change to redo</summary>
        public bool CanRedo => redo.Count != 0;

        /// <summary>
        /// Gets the kinds of flow elements the designer offers
        /// </summary>
        public IEnumerable<KeyValuePair<string, Type>> FlowKinds => Registry.Kinds.Where(n => typeof(IFlowElement).IsAssignableFrom(n.Value)).OrderBy(n => n.Key);

        /// <summary>
        /// Gets the kinds of positioned elements the designer offers
        /// </summary>
        public IEnumerable<KeyValuePair<string, Type>> PositionedKinds => Registry.Kinds.Where(n => typeof(IPositionedElement).IsAssignableFrom(n.Value)).OrderBy(n => n.Key);

        /// <summary>
        /// Writes the report as markup
        /// </summary>
        public string GetMarkup() => ReportMarkup.Write(Report, Registry);

        /// <summary>
        /// Loads a report from markup, replacing the current one. Can be undone
        /// </summary>
        /// <exception cref="ReportMarkupException">the markup is invalid</exception>
        public void Load(string markup)
        {
            var report = ReportMarkup.Read(markup, Registry);
            KeepForUndo();
            Replace(report);
        }

        /// <summary>
        /// Starts with a new, empty report. Can be undone
        /// </summary>
        public void New()
        {
            KeepForUndo();
            Replace(CreateNew());
        }

        /// <summary>
        /// Gets a stable id of an object of the report, e.g. for the UI to name it
        /// </summary>
        public int IdOf(object item)
        {
            if (!ids.TryGetValue(item, out var retVal))
            {
                retVal = ++nextId;
                ids.Add(item, retVal);
                objects.Add(retVal, item);
            }

            return retVal;
        }

        /// <summary>
        /// Gets the object with an id, or null
        /// </summary>
        public object ById(int id) => objects.TryGetValue(id, out var retVal) ? retVal : null;

        /// <summary>
        /// Selects an object (null: nothing)
        /// </summary>
        public void Select(object item)
        {
            if (!ReferenceEquals(Selected, item))
            {
                Selected = item;
                OnChanged();
            }
        }

        /// <summary>
        /// Gets the list holding an element or group, or null when it is not part of the report
        /// </summary>
        public DesignSlot SlotOf(object item)
        {
            return FindSlot(Report, item);
        }

        /// <summary>
        /// Gets the band an element is placed in, or null
        /// </summary>
        public object OwnerOf(object item) => SlotOf(item)?.Owner;

        /// <summary>
        /// Creates an element of a registered kind and adds it to a list
        /// </summary>
        /// <param name="slot">the list</param>
        /// <param name="kind">the registered kind</param>
        /// <param name="index">the position, -1 for the end</param>
        /// <returns>the new element, selected</returns>
        public IDocumentElement AddElement(DesignSlot slot, string kind, int index = -1)
        {
            if (!Registry.Kinds.TryGetValue(kind, out var type))
            {
                throw new ArgumentException($"The kind '{kind}' is not registered.", nameof(kind));
            }

            if (!slot.ItemType.IsAssignableFrom(type))
            {
                throw new ArgumentException($"A {kind} cannot be placed in {slot.Name}.", nameof(kind));
            }

            var element = (IDocumentElement)Activator.CreateInstance(type);
            KeepForUndo();
            Insert(slot.Items, element, index);
            Selected = element;
            OnChanged();
            return element;
        }

        /// <summary>
        /// Adds a positioned element at a position of a band
        /// </summary>
        public IPositionedElement AddPositioned(DesignSlot slot, string kind, float x, float y)
        {
            var element = (IPositionedElement)AddElementSilently(slot, kind);
            element.X = Math.Max(0, x);
            element.Y = Math.Max(0, y);
            Selected = element;
            OnChanged();
            return element;
        }

        /// <summary>
        /// Adds a new item to a list of plain objects (a case of a switch, a layer)
        /// </summary>
        public object AddItem(DesignSlot slot)
        {
            var item = Activator.CreateInstance(slot.ItemType);
            KeepForUndo();
            slot.Items.Add(item);
            if (slot.Kind == SlotKind.Groups)
            {
                Selected = item;
            }

            OnChanged();
            return item;
        }

        /// <summary>
        /// Adds a new item to a list property of an object (edited in the property grid)
        /// </summary>
        public object AddItem(object owner, PropertyInfo listProperty)
        {
            var slot = DesignReflection.SlotsOf(owner).First(n => n.Property == listProperty);
            return AddItem(slot);
        }

        /// <summary>
        /// Removes an element or group from its list
        /// </summary>
        public void Remove(object item)
        {
            var slot = SlotOf(item) ?? throw new InvalidOperationException("The object is not part of the report.");
            KeepForUndo();
            slot.Items.Remove(item);
            if (ReferenceEquals(Selected, item) || Selected != null && Contains(item, Selected))
            {
                Selected = null;
            }

            OnChanged();
        }

        /// <summary>
        /// Removes an item from a list property of an object (edited in the property grid)
        /// </summary>
        public void RemoveItem(object owner, PropertyInfo listProperty, object item)
        {
            KeepForUndo();
            ((IList)listProperty.GetValue(owner))?.Remove(item);
            OnChanged();
        }

        /// <summary>
        /// Moves an element or group within its list
        /// </summary>
        /// <param name="item">the element</param>
        /// <param name="delta">-1: one up, 1: one down</param>
        /// <returns>whether it moved</returns>
        public bool Move(object item, int delta)
        {
            var slot = SlotOf(item);
            if (slot == null)
            {
                return false;
            }

            var items = slot.Items;
            int index = items.IndexOf(item);
            int target = index + delta;
            if (target < 0 || target >= items.Count)
            {
                return false;
            }

            KeepForUndo();
            items.RemoveAt(index);
            items.Insert(target, item);
            OnChanged();
            return true;
        }

        /// <summary>
        /// Moves an element into another list (e.g. a band into a loop)
        /// </summary>
        public void MoveTo(IDocumentElement element, DesignSlot target, int index = -1)
        {
            var source = SlotOf(element) ?? throw new InvalidOperationException("The element is not part of the report.");
            if (!target.ItemType.IsInstanceOfType(element))
            {
                throw new ArgumentException($"{element.GetType().Name} cannot be placed in {target.Name}.", nameof(target));
            }

            if (ReferenceEquals(target.Owner, element) || Contains(element, target.Owner))
            {
                throw new ArgumentException("An element cannot be moved into itself.", nameof(target));
            }

            KeepForUndo();
            source.Items.Remove(element);
            Insert(target.Items, element, index);
            OnChanged();
        }

        /// <summary>
        /// Copies an element (with everything it contains) and inserts the copy after it
        /// </summary>
        /// <returns>the copy, selected</returns>
        public IDocumentElement Duplicate(IDocumentElement element)
        {
            var slot = SlotOf(element) ?? throw new InvalidOperationException("The element is not part of the report.");
            var json = JsonSerializer.Serialize<IDocumentElement>(element, Registry.Options);
            var copy = JsonSerializer.Deserialize<IDocumentElement>(json, Registry.Options);
            if (copy is IPositionedElement positioned)
            {
                positioned.X += 2;
                positioned.Y += 2;
            }

            KeepForUndo();
            slot.Items.Insert(slot.Items.IndexOf(element) + 1, copy);
            Selected = copy;
            OnChanged();
            return copy;
        }

        /// <summary>
        /// Sets position and size of a positioned element (moved or resized on the canvas)
        /// </summary>
        public void SetBounds(IPositionedElement element, float x, float y, float width, float height)
        {
            KeepForUndo();
            element.X = Math.Max(0, x);
            element.Y = Math.Max(0, y);
            element.Width = Math.Max(0, width);
            element.Height = Math.Max(0, height);
            Selected = element;
            OnChanged();
        }

        /// <summary>
        /// Sets a property of an object of the report
        /// </summary>
        public void SetValue(object target, PropertyInfo property, object value)
        {
            if (Equals(property.GetValue(target), value))
            {
                return;
            }

            KeepForUndo();
            property.SetValue(target, value);
            OnChanged();
        }

        /// <summary>
        /// Runs several changes as one step: they are undone together. Inside, change the objects directly (not through
        /// the other methods of the model). When the changes fail, the report is restored and the exception passed on
        /// </summary>
        public void Batch(Action change)
        {
            if (change == null)
            {
                throw new ArgumentNullException(nameof(change));
            }

            KeepForUndo();
            try
            {
                change();
            }
            catch
            {
                // restore what was kept; the selection is lost because the objects are created anew
                var kept = undo[^1];
                undo.RemoveAt(undo.Count - 1);
                Replace(ReportMarkup.Read(kept, Registry));
                throw;
            }

            OnChanged();
        }

        /// <summary>
        /// Sets one entry of the sample data (the variable of that name in the preview and in the completion)
        /// </summary>
        /// <param name="name">the name of the entry</param>
        /// <param name="value">the value; null removes the entry</param>
        public void SetSampleData(string name, JsonElement? value)
        {
            Batch(() => Report.SampleData = ReportPreview.WithSampleValue(Report.SampleData, name, value));
        }

        /// <summary>
        /// Undoes the last change
        /// </summary>
        public void Undo()
        {
            if (undo.Count == 0)
            {
                return;
            }

            redo.Add(GetMarkup());
            var markup = undo[^1];
            undo.RemoveAt(undo.Count - 1);
            Replace(ReportMarkup.Read(markup, Registry));
        }

        /// <summary>
        /// Redoes the last undone change
        /// </summary>
        public void Redo()
        {
            if (redo.Count == 0)
            {
                return;
            }

            undo.Add(GetMarkup());
            var markup = redo[^1];
            redo.RemoveAt(redo.Count - 1);
            Replace(ReportMarkup.Read(markup, Registry));
        }

        private static ReportDefinition CreateNew()
        {
            return new ReportDefinition { Body = { new BandElement { Height = 20 } } };
        }

        private IDocumentElement AddElementSilently(DesignSlot slot, string kind)
        {
            if (!Registry.Kinds.TryGetValue(kind, out var type) || !slot.ItemType.IsAssignableFrom(type))
            {
                throw new ArgumentException($"A '{kind}' cannot be placed in {slot.Name}.", nameof(kind));
            }

            var element = (IDocumentElement)Activator.CreateInstance(type);
            KeepForUndo();
            slot.Items.Add(element);
            return element;
        }

        private static void Insert(IList items, object item, int index)
        {
            if (index < 0 || index > items.Count)
            {
                items.Add(item);
            }
            else
            {
                items.Insert(index, item);
            }
        }

        private void Replace(ReportDefinition report)
        {
            Report = report;
            Selected = null;
            ids = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            objects = new Dictionary<int, object>();
            OnChanged();
        }

        private void KeepForUndo()
        {
            undo.Add(GetMarkup());
            if (undo.Count > MaxUndo)
            {
                undo.RemoveAt(0);
            }

            redo.Clear();
        }

        private void OnChanged() => Changed?.Invoke();

        private static DesignSlot FindSlot(object owner, object item)
        {
            foreach (var slot in DesignReflection.SlotsOf(owner))
            {
                if (slot.Kind == SlotKind.Items)
                {
                    continue;
                }

                var items = (IList)slot.Property.GetValue(owner);
                if (items == null)
                {
                    continue;
                }

                foreach (var child in items)
                {
                    if (ReferenceEquals(child, item))
                    {
                        return slot;
                    }

                    if (child != null)
                    {
                        var found = FindSlot(child, item);
                        if (found != null)
                        {
                            return found;
                        }
                    }
                }
            }

            return null;
        }

        private static bool Contains(object container, object item)
        {
            return container != null && FindSlot(container, item) != null;
        }
    }
}
