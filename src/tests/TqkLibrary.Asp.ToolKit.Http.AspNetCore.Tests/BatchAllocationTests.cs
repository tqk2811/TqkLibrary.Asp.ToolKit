using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests
{
    [CollectionDefinition(nameof(BatchAllocationTests), DisableParallelization = true)]
    public sealed class BatchAllocationCollection { }

    // Measures process wide allocations: runs alone, after the parallel tests.
    [Collection(nameof(BatchAllocationTests))]
    public class BatchAllocationTests
    {
        [Fact]
        public async Task SmallItems_DoNotAllocateTheWholeRequestBuffer()
        {
            await using TestApp app = await TestApp.StartAsync(o => o.MaxBufferedRequestSize = 16 * 1024 * 1024, typeof(ConcurrencyController));
            string[] heads = Enumerable.Range(1, 10).Select(i => $"GET /api/concurrency/work?name=w{i}&delay=1 HTTP/1.1\r\n\r\n").ToArray();
            await BatchTests.SendRawAsync(app, heads);
            long before = GC.GetTotalAllocatedBytes(precise: true);
            var items = await BatchTests.SendRawAsync(app, heads);
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            Assert.All(items, x => Assert.Equal(200, x.Status));
            // A 16 MiB buffer per item would be 160 MiB.
            Assert.True(allocated < 32L * 1024 * 1024, $"Allocated {allocated} bytes.");
        }
    }
}
