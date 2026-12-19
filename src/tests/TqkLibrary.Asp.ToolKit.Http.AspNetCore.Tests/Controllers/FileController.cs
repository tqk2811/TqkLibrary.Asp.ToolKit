using Microsoft.AspNetCore.Mvc;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers
{
    [ApiController]
    public sealed class FileController : ControllerBase, IFileContract
    {
        readonly DownloadGate _gate;

        public FileController(DownloadGate gate) => _gate = gate;

        public async Task<long> UploadAsync(Stream body)
        {
            byte[] buffer = new byte[8192];
            long total = 0;
            int read;
            while ((read = await body.ReadAsync(buffer)) > 0) total += read;
            return total;
        }

        public Task<Stream> DownloadAsync(int size, bool gated)
            => Task.FromResult<Stream>(new GeneratedStream(size, gated ? _gate : null, failAfter: null));

        public Task<Stream> BrokenAsync()
            => Task.FromResult<Stream>(new GeneratedStream(1_000_000, null, failAfter: 20_000));
    }
}
