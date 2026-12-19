namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    /// <summary>Scoped service: every DI scope gets a new id.</summary>
    public sealed class ScopedCounter
    {
        static int _last;

        public int Id { get; } = Interlocked.Increment(ref _last);
    }
}
