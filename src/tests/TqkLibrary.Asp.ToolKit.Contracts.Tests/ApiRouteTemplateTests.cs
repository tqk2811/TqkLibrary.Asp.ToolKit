using TqkLibrary.Asp.ToolKit.Contracts.Helpers;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Contracts.Tests
{
    public class ApiRouteTemplateTests
    {
        [Theory]
        [InlineData("api/users", "{id}", "api/users/{id}")]
        [InlineData("/api/users/", null, "api/users")]
        [InlineData(null, "api/x", "api/x")]
        [InlineData("api/users", "/api/other", "api/other")]
        [InlineData("api/users", "~/api/other", "api/other")]
        public void Combine(string? prefix, string? template, string expected)
            => Assert.Equal(expected, ApiRouteTemplate.Combine(prefix, template));

        [Fact]
        public void GetParameterNames_HandlesConstraintsDefaultsCatchAllAndEscapes()
        {
            IReadOnlyList<string> names = ApiRouteTemplate.GetParameterNames("a/{id:int}/{slug?}/{page=1}/{{literal}}/{**rest}");
            Assert.Equal(["id", "slug", "page", "rest"], names);
        }

        [Fact]
        public void GetParameterNames_Unclosed_Throws()
            => Assert.Throws<FormatException>(() => ApiRouteTemplate.GetParameterNames("a/{id"));
    }
}
