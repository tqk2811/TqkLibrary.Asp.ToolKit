using TqkLibrary.Asp.ToolKit.Mcp.Extensions;
using TqkLibrary.Asp.ToolKit.Mcp.Sample;

// Try it: claude mcp add --transport http sample http://localhost:5210/mcp --header "Authorization: Bearer demo-viewer"
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<OrderTools>()
    .WithTqkAccess<SampleAccessProvider>();

var app = builder.Build();
app.MapTqkMcp("/mcp");
app.Run();
