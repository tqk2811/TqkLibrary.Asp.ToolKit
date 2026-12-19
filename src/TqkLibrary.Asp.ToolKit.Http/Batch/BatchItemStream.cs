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
        {
            if (count == 0) return 0;
            if (_finished) return 0;
            try
            {
                int read = _body.Read(buffer, offset, count);
                if (read == 0) Finish();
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

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        // Disposing before the end discards the rest. It is drained only when a later item may still be read from
        // the connection, and only up to BatchResult.MaxDrainBytes: past that the rest of the batch is dropped.
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_finished)
            {
                if (!NeedsDrain()) Finish();
                else
                {
                    long drained = 0;
                    byte[] skip = new byte[8192];
                    try
                    {
                        int read;
                        // Synchronous read all the way down (the section stream reads the connection synchronously).
                        while (drained <= _result.MaxDrainBytes && (read = Read(skip, 0, skip.Length)) > 0) drained += read;
                        if (!_finished) Abandon();
                    }
                    catch
                    {
                        // Already recorded as a batch fault by Read; disposing must not throw.
                    }
                }
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_finished)
            {
                if (!NeedsDrain()) Finish();
                else
                {
                    long drained = 0;
                    byte[] skip = new byte[8192];
                    try
                    {
                        int read;
                        while (drained <= _result.MaxDrainBytes && (read = await ReadAsync(skip, CancellationToken.None).ConfigureAwait(false)) > 0) drained += read;
                        if (!_finished) Abandon();
                    }
                    catch
                    {
                        // Already recorded as a batch fault by ReadAsync; disposing must not throw.
                    }
                }
            }
            await base.DisposeAsync().ConfigureAwait(false);
        }

        bool NeedsDrain() => !_result.IsDisposed && _result.HasUnreadItems(_handle);

        void Abandon()
        {
            _finished = true;
            _handle.MarkStreamFinished();
            _result.AbandonConnection(_handle);
        }

        /// <summary>
        /// Discards the rest for <see cref="BatchItemHandle.Skip"/>, up to <see cref="BatchResult.MaxDrainBytes"/>:
        /// past that the rest of the batch is dropped.
        /// </summary>
        internal async Task DrainAsync()
        {
            long drained = 0;
            byte[] skip = new byte[8192];
            try
            {
                int read;
                while (drained <= _result.MaxDrainBytes && (read = await ReadAsync(skip, CancellationToken.None).ConfigureAwait(false)) > 0) drained += read;
                if (!_finished)
                {
                    _finished = true;
                    _handle.MarkStreamFinished();
                    _result.AbandonConnection(_handle, "was skipped");
                }
            }
            catch
            {
                // Already recorded as a batch fault by ReadAsync.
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
