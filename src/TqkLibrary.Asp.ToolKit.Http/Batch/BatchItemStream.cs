namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// Body of a stream batch item, bound to the batch connection. Read it to end or dispose it (which discards the
    /// rest) before reading later items.
    /// </summary>
    sealed class BatchItemStream : Stream
    {
        readonly BatchResult _result;
        readonly BatchItemHandle _handle;
        readonly Stream _body;
        bool _finished;

        public BatchItemStream(BatchResult result, BatchItemHandle handle, Stream body)
        {
            _result = result;
            _handle = handle;
            _body = body;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_finished) return 0;
            try
            {
                int read = await _body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0 && buffer.Length > 0) Finish();
                return read;
            }
            catch (Exception ex)
            {
                _finished = true;
                _handle.MarkStreamFinished();
                _result.OnStreamFault(ex);
                throw;
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_finished) DrainAsync().GetAwaiter().GetResult();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_finished) await DrainAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }

        async Task DrainAsync()
        {
            byte[] skip = new byte[8192];
            try
            {
                while (await ReadAsync(skip, CancellationToken.None).ConfigureAwait(false) > 0) { }
            }
            catch
            {
                // Already recorded as a batch fault by ReadAsync; disposing must not throw.
            }
        }

        void Finish()
        {
            _finished = true;
            _handle.MarkStreamFinished();
            _result.OnStreamFinished(_handle);
        }
    }
}
