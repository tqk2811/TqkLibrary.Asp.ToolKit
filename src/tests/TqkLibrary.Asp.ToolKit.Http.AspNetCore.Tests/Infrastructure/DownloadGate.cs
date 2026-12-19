namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    /// <summary>Holds a gated download after its first chunk until the test released it.</summary>
    public sealed class DownloadGate
    {
        readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _released.TrySetResult();

        public Task WaitAsync() => _released.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
