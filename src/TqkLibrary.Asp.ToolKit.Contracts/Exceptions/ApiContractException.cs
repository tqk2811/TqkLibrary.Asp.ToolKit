namespace TqkLibrary.Asp.ToolKit.Contracts.Exceptions
{
    /// <summary>A contract interface breaks the contract rules (see <see cref="Helpers.ApiContractReader"/>).</summary>
    public sealed class ApiContractException : Exception
    {
        public ApiContractException(string message) : base(message) { }
    }
}
