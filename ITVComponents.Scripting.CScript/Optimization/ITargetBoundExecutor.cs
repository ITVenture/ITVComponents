namespace ITVComponents.Scripting.CScript.Optimization
{
    /// <summary>
    /// An executor whose policy check depended on the target it was resolved for
    /// </summary>
    /// <remarks>
    /// The policy checks a member against the runtime type of its target (for an extension method, of its first argument).
    /// A cached executor may therefore only run again on a target of that same type - also when the compatibility check is
    /// bypassed (pragma @@LAZYINVOKATIONSTATICBIND): otherwise a call checked for one type would run on another one
    /// unchecked. On any other target the call takes the checked path again.
    /// </remarks>
    internal interface ITargetBoundExecutor
    {
        /// <summary>
        /// Gets whether the executor was checked for the given target
        /// </summary>
        /// <param name="value">the target the executor is about to run on</param>
        /// <returns>true when it was resolved and checked for a target of the same type</returns>
        bool IsBoundTo(object value);
    }
}
