using TqkLibrary.Asp.ToolKit.Contracts.Attributes;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts
{
    [ApiRoute("api/conflict")]
    public interface IConflictContract
    {
        [ApiGet("a")]
        Task<int> GetAsync();
    }
}
