namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    public sealed class TestApi : BaseApi
    {
        public TestApi(HttpMessageHandler handler) : base(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") }) { }
    }
}
