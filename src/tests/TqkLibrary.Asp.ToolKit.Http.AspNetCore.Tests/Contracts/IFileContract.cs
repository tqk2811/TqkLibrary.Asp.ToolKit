using TqkLibrary.Asp.ToolKit.Contracts.Attributes;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts
{
    [ApiRoute("api/files")]
    public interface IFileContract
    {
        [ApiPost("upload")]
        Task<long> UploadAsync(Stream body);

        [ApiGet("download")]
        Task<Stream> DownloadAsync(int size, bool gated);

        [ApiGet("broken")]
        Task<Stream> BrokenAsync();
    }
}
