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
        public async Task HeadReadByteByByte_ScansLinearly()
        {
            // 99 headers of ~600 bytes: a ~60 KiB head read one byte at a time must not rescan the buffered window per byte
            // (linear: each read rechecks at most the few bytes that could start a delimiter).
            StringBuilder head = new("GET /api/x HTTP/1.1\r\n");
            for (int i = 0; i < 99; i++) head.Append("X-H").Append(i).Append(": ").Append('v', 600).Append("\r\n");
            head.Append("\r\n");
            byte[] wire = Encoding.ASCII.GetBytes("--b1\r\nContent-Type: application/http\r\n\r\n" + head + "body\r\n--b1--\r\n");
            MultipartMixedReader reader = new(new MemoryStream(wire), "b1");
            MultipartMixedSection section = (await reader.ReadNextSectionAsync())!;
            ApplicationHttpHead parsed = await ApplicationHttpReader.ReadHeadAsync(section.Body);
            Assert.Equal(99, parsed.Headers.Count);
            Assert.True(reader.ScannedBytes < 16L * wire.Length, $"Scanned {reader.ScannedBytes} bytes for a {wire.Length} byte body.");
        }

        [Fact]
        public async Task TooManyPartHeaders_Throws()
        {
            StringBuilder wire = new("--b1\r\n");
            for (int i = 0; i <= MultipartMixedReader.MaxPartHeaderCount; i++) wire.Append("X-").Append(i).Append(": 1\r\n");
            wire.Append("\r\n\r\n--b1--\r\n");
            MultipartMixedReader reader = new(new MemoryStream(Encoding.ASCII.GetBytes(wire.ToString())), "b1");
            await Assert.ThrowsAsync<FormatException>(() => reader.ReadNextSectionAsync());
        }

        [Fact]
        public async Task TooLargePartHeaderBlock_Throws()
        {
            StringBuilder wire = new("--b1\r\n");
            for (int i = 0; i < 20; i++) wire.Append("X-").Append(i).Append(": ").Append('v', 1000).Append("\r\n");
            wire.Append("\r\n\r\n--b1--\r\n");
            MultipartMixedReader reader = new(new MemoryStream(Encoding.ASCII.GetBytes(wire.ToString())), "b1");
            await Assert.ThrowsAsync<FormatException>(() => reader.ReadNextSectionAsync());
        }

        [Fact]
        public async Task TooManyHeadHeaders_Throws()
        {
            StringBuilder head = new("GET /api/x HTTP/1.1\r\n");
            for (int i = 0; i <= ApplicationHttpReader.MaxHeaderCount; i++) head.Append("X-").Append(i).Append(": 1\r\n");
            head.Append("\r\n");
            await Assert.ThrowsAsync<FormatException>(() => ApplicationHttpReader.ReadHeadAsync(new MemoryStream(Encoding.ASCII.GetBytes(head.ToString()))));
        }

        [Fact]
        public async Task Delimiter_OnlyAtLineStartAndWithValidTail()
        {
            // "xx--b1" in the preamble is not at a line start; "\r\n--b1x" in the body is a longer boundary.
            byte[] wire = Encoding.ASCII.GetBytes("xx--b1\r\nignored\r\n--b1 \t\r\nContent-ID: <1>\r\n\r\nA\r\n--b1x\r\nB\r\n--b1--\r\n");
            MultipartMixedReader reader = new(new MemoryStream(wire), "b1");
            MultipartMixedSection section = (await reader.ReadNextSectionAsync())!;
            Assert.Equal("1", section.ContentId);
            using StreamReader body = new(section.Body);
            Assert.Equal("A\r\n--b1x\r\nB", await body.ReadToEndAsync());
            Assert.Null(await reader.ReadNextSectionAsync());
        }

        [Fact]
        public void SectionBody_SyncRead()
        {
            byte[] wire = Encoding.ASCII.GetBytes("--b1\r\n\r\nhello\r\n--b1--\r\n");
            MultipartMixedReader reader = new(new MemoryStream(wire), "b1");
            MultipartMixedSection section = reader.ReadNextSectionAsync().GetAwaiter().GetResult()!;
            using StreamReader body = new(section.Body);
            Assert.Equal("hello", body.ReadToEnd());
        }

        [Fact]
        public void HeaderWithLineBreak_Throws()
            => Assert.Throws<ArgumentException>(() => ApplicationHttpContent.CreateRequest("GET", "api/x", [new("X", "a\r\nInjected: 1")], null));
    }
}
