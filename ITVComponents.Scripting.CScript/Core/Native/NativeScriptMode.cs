namespace ITVComponents.Scripting.CScript.Core.Native
{
    /// <summary>
    /// How the <see cref="NativeScriptHelper"/> runs a script
    /// </summary>
    public enum NativeScriptMode
    {
        /// <summary>
        /// Compiled with roslyn into an assembly that is loaded (and unloaded again when it leaves the cache)
        /// </summary>
        Compile,

        /// <summary>
        /// Translated directly into an expression tree, without an assembly; compiled when the script uses something
        /// the translation does not support
        /// </summary>
        PreferDirect,

        /// <summary>
        /// Translated directly into an expression tree; a script the translation does not support fails
        /// </summary>
        DirectOnly
    }
}
