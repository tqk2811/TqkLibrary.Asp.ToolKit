namespace TqkLibrary.Asp.ToolKit.Http.Generator.Enums
{
    /// <summary>What a contract method returns.</summary>
    internal enum ResultKind
    {
        /// <summary><c>Task</c>.</summary>
        Void,
        /// <summary><c>Task&lt;T&gt;</c> read from the JSON envelope.</summary>
        Json,
        /// <summary><c>Task&lt;Stream&gt;</c> (download).</summary>
        Stream,
    }
}
