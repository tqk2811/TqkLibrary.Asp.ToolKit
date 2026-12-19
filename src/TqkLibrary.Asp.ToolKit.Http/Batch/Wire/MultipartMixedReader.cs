using System.Text;

namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>
    /// Forward-only reader of a <c>multipart/mixed</c> stream. Part bodies are streamed, not buffered: read each
    /// <see cref="MultipartMixedSection.Body"/> before asking for the next part (the rest is skipped otherwise).
    /// A delimiter counts only at the start of a line (after CRLF, or at the very start of the body) and when it is
    /// followed by <c>--</c>, a space, a tab or CRLF. Part header blocks are limited to
    /// <see cref="MaxPartHeaderCount"/> lines and <see cref="MaxPartHeaderBytes"/> bytes. Not thread-safe.
    /// </summary>
    public sealed class MultipartMixedReader
    {
        const int MaxLineLength = 16 * 1024;

        /// <summary>Most header lines of one part.</summary>
        public const int MaxPartHeaderCount = 100;

        /// <summary>Most bytes of one part header block.</summary>
        public const int MaxPartHeaderBytes = 16 * 1024;

        enum Tail { Valid, Invalid, NeedMore }

        readonly Stream _stream;
        readonly byte[] _delimiter;
        readonly byte[] _buffer = new byte[64 * 1024];
        int _start;
        int _end;
        // No delimiter starts in [_start, _scanPos): searches resume there, so reading a body in small pieces scans
        // every byte about once instead of rescanning the whole buffered window on each read.
        int _scanPos;
        // Read position inside a part head (see ReadLineAsync).
        int _cursor;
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

        /// <summary>Bytes compared while looking for delimiters (test hook for the linear scan).</summary>
        internal long ScannedBytes { get; private set; }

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
            // The head is parsed from a cursor and committed at the end: a cancelled call leaves the reader where it
            // was, so ReadNextSectionAsync can simply be called again (skipping a body is resumable too).
            _cursor = _start;
            string padding = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (padding.AsSpan().Trim(" \t").Length != 0) throw new FormatException("multipart/mixed delimiter line has extra characters.");

            List<KeyValuePair<string, string>> headers = new();
            int headerBytes = 0;
            while (true)
            {
                string line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line.Length == 0) break;
                headerBytes += line.Length + 2;
                if (headers.Count >= MaxPartHeaderCount || headerBytes > MaxPartHeaderBytes)
                    throw new FormatException("multipart/mixed part headers are too large.");
                int colon = line.IndexOf(':');
                if (colon <= 0) throw new FormatException($"Invalid part header line '{line}'.");
                headers.Add(new(line.Substring(0, colon).Trim(), line.Substring(colon + 1).Trim()));
            }
            _start = _cursor;
            _sectionOpen = true;
            _current = new SectionStream(this);
            return new MultipartMixedSection(headers, _current);
        }

        async Task SkipPreambleAsync(CancellationToken cancellationToken)
        {
            // The first delimiter may start the body without the leading CRLF.
            int bare = _delimiter.Length - 2;
            await EnsureAsync(bare + 2, cancellationToken).ConfigureAwait(false);
            if (_buffer.AsSpan(_start, _end - _start).StartsWith(_delimiter.AsSpan(2)) && GetTail(_start + bare) == Tail.Valid)
            {
                _start += bare;
                return;
            }
            while (true)
            {
                int found = FindDelimiter();
                if (found >= 0)
                {
                    _start = found + _delimiter.Length;
                    return;
                }
                if (_eof) throw new FormatException("multipart/mixed body has no boundary line.");
                // The preamble is ignored: drop what was scanned so a long preamble cannot fill the buffer.
                _start = _scanPos;
                await FillAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Buffer index of the next valid delimiter, or -1 when there is none yet (then <see cref="_scanPos"/> marks
        /// where a delimiter may still begin once more bytes arrive).
        /// </summary>
        int FindDelimiter()
        {
            while (true)
            {
                int from = Math.Max(_start, _scanPos);
                int index = _buffer.AsSpan(from, _end - from).IndexOf(_delimiter);
                if (index < 0)
                {
                    ScannedBytes += _end - from;
                    _scanPos = Math.Max(from, _end - (_delimiter.Length - 1));
                    return -1;
                }
                ScannedBytes += index + _delimiter.Length;
                int position = from + index;
                switch (GetTail(position + _delimiter.Length))
                {
                    case Tail.Invalid:
                        _scanPos = position + 1;
                        continue;
                    case Tail.NeedMore:
                        _scanPos = position;
                        return -1;
                    default:
                        _scanPos = position;
                        return position;
                }
            }
        }

        /// <summary>Whether the bytes at <paramref name="index"/> (right after a boundary) end a delimiter.</summary>
        Tail GetTail(int index)
        {
            if (index >= _end) return _eof ? Tail.Valid : Tail.NeedMore;
            byte c = _buffer[index];
            if (c == ' ' || c == '\t' || c == '\r') return Tail.Valid;
            if (c != '-') return Tail.Invalid;
            if (index + 1 >= _end) return _eof ? Tail.Invalid : Tail.NeedMore;
            return _buffer[index + 1] == '-' ? Tail.Valid : Tail.Invalid;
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

        internal int ReadBody(Span<byte> destination)
        {
            if (!_sectionOpen || destination.Length == 0) return 0;
            while (true)
            {
                int taken = TakeBody(destination, out bool needMore);
                if (!needMore) return taken;
                if (_eof) throw new FormatException("multipart/mixed body is not closed.");
                Fill();
            }
        }

        int TakeBody(Span<byte> destination, out bool needMore)
        {
            needMore = false;
            int found = FindDelimiter();
            if (found == _start)
            {
                _start += _delimiter.Length;
                _sectionOpen = false;
                return 0;
            }
            // Bytes before the delimiter (or before where one could still begin) are safe to hand out.
            int safe = (found >= 0 ? found : _scanPos) - _start;
            if (safe <= 0)
            {
                needMore = true;
                return 0;
            }
            int count = Math.Min(safe, destination.Length);
            _buffer.AsSpan(_start, count).CopyTo(destination);
            _start += count;
            return count;
        }

        // Reads a head line at _cursor; _start does not move, so the head bytes stay in the buffer until committed.
        async Task<string> ReadLineAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                int index = _buffer.AsSpan(_cursor, _end - _cursor).IndexOf("\r\n"u8);
                if (index >= 0)
                {
                    string line = Encoding.UTF8.GetString(_buffer, _cursor, index);
                    _cursor += index + 2;
                    return line;
                }
                if (_end - _cursor >= MaxLineLength) throw new FormatException("multipart/mixed header line is too long.");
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
            Compact();
            int read = await _stream.ReadAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
            if (read == 0) _eof = true;
            _end += read;
        }

        void Fill()
        {
            Compact();
            int read = _stream.Read(_buffer.AsSpan(_end));
            if (read == 0) _eof = true;
            _end += read;
        }

        void Compact()
        {
            if (_start > 0)
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
                _end -= _start;
                _scanPos = Math.Max(0, _scanPos - _start);
                _cursor = Math.Max(0, _cursor - _start);
                _start = 0;
            }
            if (_end == _buffer.Length) throw new FormatException("multipart/mixed reader buffer is full.");
        }

        sealed class SectionStream : Stream
        {
            MultipartMixedReader? _reader;

            public SectionStream(MultipartMixedReader reader) => _reader = reader;

            MultipartMixedReader Reader => _reader ?? throw new ObjectDisposedException(nameof(SectionStream), "The next part was already read.");

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
                => Reader.ReadBodyAsync(buffer, cancellationToken);

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

            // Synchronous all the way down (the source stream's own Read), never sync-over-async.
            public override int Read(Span<byte> buffer) => Reader.ReadBody(buffer);

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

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
