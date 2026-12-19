using TqkLibrary.Asp.ToolKit.Http.Requests.Helpers;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    public class ContractRequestHelperTests
    {
        [Theory]
        [InlineData(".")]
        [InlineData("..")]
        public void DotSegments_Rejected(string value)
        {
            Assert.Throws<ArgumentException>(() => ContractRequestHelper.Route(value, "id"));
            Assert.Throws<ArgumentException>(() => ContractRequestHelper.OptionalRoute(value));
            Assert.Throws<ArgumentException>(() => ContractRequestHelper.CatchAllRoute("a/" + value + "/b", "path", optional: false));
        }

        [Fact]
        public void DotsInsideSegments_Kept()
        {
            Assert.Equal("a.b", ContractRequestHelper.Route("a.b", "id"));
            Assert.Equal("...", ContractRequestHelper.OptionalRoute("..."));
            Assert.Equal("dir/a b.txt".Replace(" ", "%20"), ContractRequestHelper.CatchAllRoute("dir/a b.txt", "path", optional: false));
        }
    }
}
