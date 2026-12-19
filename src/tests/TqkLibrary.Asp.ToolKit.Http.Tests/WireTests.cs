using System.Text;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    public class WireTests
    {
        [Fact]
        public async Task RequestParts_RoundTrip_StreamedBodiesAcrossBufferBoundaries()
        {
            byte[] big = new byte[300_000];
            new Random(1).NextBytes(big);
            // Bytes that look like the start of a delimiter must stay in the body.
            byte[] tricky = Encoding.ASCII.GetBytes("a\r\n--not-the-boundary\r\n-");
            MultipartContent content = MultipartMixedWriter.CreateContent(
            [
                new("1", ApplicationHttpContent.CreateRequest("GET", "api/x?y=1", [new("Accept-Language", "vi")], null)),
                new("2", ApplicationHttpContent.CreateRequest("POST", "/api/upload", [], new StreamContent(new MemoryStream(big)))),
                new("3", ApplicationHttpContent.CreateRequest("PUT", "api/t", [], new ByteArrayContent(tricky))),
            ], boundary: "not-the-boundary-x");
            byte[] wire = await content.ReadAsByteArrayAsync();

            MultipartMixedReader reader = new(new MemoryStream(wire), "not-the-boundary-x");
            List<(string? Id, string Method, string Path, string? Lang, byte[] Body)> parts = new();
            while (await reader.ReadNextSectionAsync() is MultipartMixedSection section)
            {
                Assert.StartsWith("application/http", section.ContentType);
                ApplicationHttpHead head = await ApplicationHttpReader.ReadHeadAsync(section.Body);
                (string method, string path) = head.ParseRequestLine();
                using MemoryStream body = new();
                await section.Body.CopyToAsync(body, 7);
                parts.Add((section.ContentId, method, path, head.GetHeader("Accept-Language"), body.ToArray()));
            }

            Assert.Equal(3, parts.Count);
            Assert.Equal(("1", "GET", "api/x?y=1", "vi"), (parts[0].Id, parts[0].Method, parts[0].Path, parts[0].Lang));
            Assert.Empty(parts[0].Body);
            Assert.Equal("api/upload", parts[1].Path);
            Assert.Equal(big, parts[1].Body);
            Assert.Equal(tricky, parts[2].Body);
        }

        [Fact]
        public async Task Reader_SkipsUnreadBodies()
        {
            MultipartContent content = MultipartMixedWriter.CreateContent(
            [
                new("a", ApplicationHttpContent.CreateResponse(200, "OK", [], new ByteArrayContent(new byte[100_000]))),
                new("b", ApplicationHttpContent.CreateResponse(404, null, [], null)),
            ]);
            string boundary = MultipartMixedWriter.GetBoundary(content.Headers.ContentType!.ToString());
            MultipartMixedReader reader = new(new MemoryStream(await content.ReadAsByteArrayAsync()), boundary);
            Assert.Equal("a", (await reader.ReadNextSectionAsync())!.ContentId);
            MultipartMixedSection b = (await reader.ReadNextSectionAsync())!;
            Assert.Equal("b", b.ContentId);
            Assert.Equal((404, "NotFound"), (await ApplicationHttpReader.ReadHeadAsync(b.Body)).ParseStatusLine());
            Assert.Null(await reader.ReadNextSectionAsync());
        }

        [Fact]
        public async Task Reader_UnclosedBody_Throws()
        {
            byte[] wire = Encoding.ASCII.GetBytes("--x\r\nContent-Type: application/http\r\nContent-ID: <1>\r\n\r\nHTTP/1.1 200 OK\r\n\r\nabc");
            MultipartMixedReader reader = new(new MemoryStream(wire), "x");
            MultipartMixedSection section = (await reader.ReadNextSectionAsync())!;
            await Assert.ThrowsAsync<FormatException>(() => section.Body.CopyToAsync(Stream.Null));
        }

        [Fact]
        public void HeaderWithLineBreak_Throws()
            => Assert.Throws<ArgumentException>(() => ApplicationHttpContent.CreateRequest("GET", "api/x", [new("X", "a\r\nInjected: 1")], null));
    }
}
