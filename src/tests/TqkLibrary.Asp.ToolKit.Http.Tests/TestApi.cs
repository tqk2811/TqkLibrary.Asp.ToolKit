namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    sealed class TestApi : BaseApi
    {
        public TestApi(HttpMessageHandler handler) : base(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") })
        {
            Handler = handler as FakeHandler;
        }

        public FakeHandler? Handler { get; }
    }

    public sealed class ProductDto
    {
        public string Name { get; set; } = string.Empty;
    }
}
