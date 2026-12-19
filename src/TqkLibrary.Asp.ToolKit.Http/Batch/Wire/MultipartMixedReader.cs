using System.Text;

namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>
    /// Forward-only reader of a <c>multipart/mixed</c> stream. Part bodies are streamed, not buffered: read each
    /// <see cref="MultipartMixedSection.Body"/> before asking for the next part (the rest is skipped otherwise).
    /// Not thread-safe.
    /// </summary>
    public sealed class MultipartMixedReader
    {
        const int MaxLineLength = 16 * 1024;
        readonly Stream _stream;
        readonly byte[] _delimiter;
        readonly byte[] _buffer = new byte[64 * 1024];
        int _start;
        int _end;
        bool _eof;
        bool _started;
        bool _finished;
        bool _sectionOpen;
        SectionStream? _current;

        public MultipartMixedReader(Stream stream, string boundary)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            ArgumentException.ThrowIfNullOrEmpty(boundary);
            // A delimiter is CRLF + "--" + boundary; the CRLF before it belongs to the delimiter, not the body.
            _delimiter = Encoding.ASCII.GetBytes("\r\n--" + boundary);
        }

        /// <summary>Next part, or null after the close delimiter.</summary>
        /// <exception cref="FormatException">Malformed multipart body.</exception>
        public async Task<MultipartMixedSection?> ReadNextSectionAsync(CancellationToken cancellationToken = default)
        {
            if (_finished) return null;
            if (!_started)
            {
                await SkipPreambleAsync(cancellationToken).ConfigureAwait(false);
                _started = true;
            }
            else if (_sectionOpen)
            {
                byte[] skip = new byte[8192];
                while (await ReadBodyAsync(skip, cancellationToken).ConfigureAwait(false) > 0) { }
            }
            _current?.Close();

            // Right after a delimiter: "--" closes the body, otherwise the rest of the line is transport padding.
            await EnsureAsync(2, cancellationToken).ConfigureAwait(false);
            if (_end - _start >= 2 && _buffer[_start] == '-' && _buffer[_start + 1] == '-')
            {
                _finished = true;
                return null;
            }
            await ReadLineAsync(cancellationToken).ConfigureAwait(false);

            List<KeyValuePair<string, string>> headers = new();
            while (true)
            {
                string line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line.Length == 0) break;
                int colon = line.IndexOf(':');
                if (colon <= 0) throw new FormatException($"Invalid part header line '{line}'.");
                headers.Add(new(line.Substring(0, colon).Trim(), line.Substring(colon + 1).Trim()));
            }
            _sectionOpen = true;
            _current = new SectionStream(this);
            return new MultipartMixedSection(headers, _current);
        }

        async Task SkipPreambleAsync(CancellationToken cancellationToken)
        {
            // The first delimiter may start the body without the leading CRLF.
            ReadOnlyMemory<byte> first = _delimiter.AsMemory(2);
            while (true)
            {
                int index = _buffer.AsSpan(_start, _end - _start).IndexOf(first.Span);
                if (index >= 0)
                {
                    _start += index + first.Length;
                    return;
                }
                if (_eof) throw new FormatException("multipart/mixed body has no boundary line.");
                _start = Math.Max(_start, _end - first.Length);
                await FillAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        internal async ValueTask<int> ReadBodyAsync(Memory<byte> destination, CancellationToken cancellationToken)
        {
            if (!_sectionOpen || destination.Length == 0) return 0;
            while (true)
            {
                int taken = TakeBody(destination.Span, out bool needMore);
                if (!needMore) return taken;
                if (_eof) throw new FormatException("multipart/mixed body is not closed.");
                await FillAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        int TakeBody(Span<byte> destination, out bool needMore)
        {
            needMore = false;
            ReadOnlySpan<byte> available = _buffer.AsSpan(_start, _end - _start);
            int index = available.IndexOf(_delimiter);
            if (index == 0)
            {
                _start += _delimiter.Length;
                _sectionOpen = false;
                return 0;
            }
            // Bytes that cannot be the start of a delimiter are safe to hand out.
            int safe = index > 0 ? index : available.Length - (_delimiter.Length - 1);
            if (safe <= 0)
            {
                needMore = true;
                return 0;
            }
            int count = Math.Min(safe, destination.Length);
            available.Slice(0, count).CopyTo(destination);
            _start += count;
            return count;
        }

        async Task<string> ReadLineAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                int index = _buffer.AsSpan(_start, _end - _start).IndexOf("\r\n"u8);
                if (index >= 0)
                {
                    string line = Encoding.UTF8.GetString(_buffer, _start, index);
                    _start += index + 2;
                    return line;
                }
                if (_end - _start >= MaxLineLength) throw new FormatException("multipart/mixed header line is too long.");
                if (_eof) throw new FormatException("multipart/mixed body ends inside a header block.");
                await FillAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        async Task EnsureAsync(int count, CancellationToken cancellationToken)
        {
            while (_end - _start < count && !_eof)
                await FillAsync(cancellationToken).ConfigureAwait(false);
        }

        async Task FillAsync(CancellationToken cancellationToken)
        {
            if (_start > 0)
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
                _end -= _start;
                _start = 0;
            }
            if (_end == _buffer.Length) throw new FormatException("multipart/mixed reader buffer is full.");
            int read = await _stream.ReadAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
            if (read == 0) _eof = true;
            _end += read;
        }

        sealed class SectionStream : Stream
        {
            MultipartMixedReader? _reader;

            public SectionStream(MultipartMixedReader reader) => _reader = reader;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
                => (_reader ?? throw new ObjectDisposedException(nameof(SectionStream), "The next part was already read.")).ReadBodyAsync(buffer, cancellationToken);

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

            public override int Read(byte[] buffer, int offset, int count)
                => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override void Close()
            {
                _reader = null;
                base.Close();
            }
        }
    }
}
