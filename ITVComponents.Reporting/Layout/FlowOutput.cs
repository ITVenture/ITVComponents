using System.Collections.Generic;
using System.Linq;

namespace ITVComponents.Reporting.Layout
{
    /// <summary>
    /// A piece of the flow with a fixed height: one instance of a band. X of its primitives is relative to the left edge of
    /// the content area, Y to the top of the block
    /// </summary>
    public sealed class LayoutBlock
    {
        /// <summary>Gets or sets the height</summary>
        public float Height { get; set; }

        /// <summary>Gets what the block draws</summary>
        public List<LayoutPrimitive> Primitives { get; } = new();

        /// <summary>
        /// Gets or sets whether the block starts on a new page (unless the page is still empty)
        /// </summary>
        public bool BreakBefore { get; set; }

        /// <summary>
        /// Gets or sets whether the block must be on the same page as the block that follows it (a loop header with its first item)
        /// </summary>
        public bool KeepWithNext { get; set; }

        /// <summary>
        /// Gets or sets a description of where the block comes from, for messages
        /// </summary>
        public string Source { get; set; }
    }

    /// <summary>
    /// One entry of the flow
    /// </summary>
    public abstract class FlowItem
    {
    }

    /// <summary>A block in the flow</summary>
    public sealed class BlockItem : FlowItem
    {
        internal BlockItem(LayoutBlock block) => Block = block;

        /// <summary>Gets the block</summary>
        public LayoutBlock Block { get; }
    }

    /// <summary>A forced page break</summary>
    public sealed class PageBreakItem : FlowItem
    {
    }

    /// <summary>From here on, these blocks are repeated at the top of every new page (a loop header)</summary>
    public sealed class BeginRepeatItem : FlowItem
    {
        internal BeginRepeatItem(IReadOnlyList<LayoutBlock> blocks) => Blocks = blocks;

        /// <summary>Gets the blocks to repeat</summary>
        public IReadOnlyList<LayoutBlock> Blocks { get; }
    }

    /// <summary>Ends the innermost repetition</summary>
    public sealed class EndRepeatItem : FlowItem
    {
    }

    /// <summary>
    /// The flow the elements of a report write to, in order
    /// </summary>
    public sealed class FlowOutput
    {
        private readonly List<FlowItem> items = new();

        /// <summary>Gets the entries</summary>
        public IReadOnlyList<FlowItem> Items => items;

        /// <summary>Gets the blocks of the entries</summary>
        public IEnumerable<LayoutBlock> Blocks => items.OfType<BlockItem>().Select(n => n.Block);

        /// <summary>Gets the total height of the blocks</summary>
        public float Height => Blocks.Sum(n => n.Height);

        /// <summary>Adds a block</summary>
        public void Add(LayoutBlock block) => items.Add(new BlockItem(block));

        /// <summary>Adds a forced page break</summary>
        public void PageBreak() => items.Add(new PageBreakItem());

        /// <summary>Repeats the given blocks on every new page until <see cref="EndRepeat"/></summary>
        public void BeginRepeat(IReadOnlyList<LayoutBlock> blocks) => items.Add(new BeginRepeatItem(blocks));

        /// <summary>Ends the innermost repetition</summary>
        public void EndRepeat() => items.Add(new EndRepeatItem());

        /// <summary>Appends all entries of another output</summary>
        public void Append(FlowOutput other) => items.AddRange(other.items);
    }
}
