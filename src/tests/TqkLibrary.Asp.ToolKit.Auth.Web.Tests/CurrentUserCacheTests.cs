using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using TqkLibrary.Asp.ToolKit.Auth.Web.Models;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Auth.Web.Tests
{
    /// <summary>The current-user cache writes into the app's shared IMemoryCache, which may have a SizeLimit.</summary>
    public class CurrentUserCacheTests
    {
        [Fact]
        public void SetAndSetFailure_SharedCacheWithSizeLimit_DoNotThrow()
        {
            using var memory = new MemoryCache(new MemoryCacheOptions { SizeLimit = 100 });
            var cache = new CurrentUserCache(memory, Options.Create(new WebAuthOptions()));

            cache.SetFailure("s-1", TimeSpan.FromMinutes(1));
            Assert.True(cache.HasFailure("s-1"));

            cache.Set("s-1", new CurrentUserInfo { Id = "u-1", UserName = "user" });
            Assert.Equal("u-1", cache.Get("s-1")?.Id);
            Assert.False(cache.HasFailure("s-1"));
        }
    }
}
