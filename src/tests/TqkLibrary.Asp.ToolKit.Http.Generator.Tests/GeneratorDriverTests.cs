using Microsoft.CodeAnalysis;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Infrastructure;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests
{
    /// <summary>Generator output compiles cleanly, and contract rule violations give the matching TQKHTTP diagnostic.</summary>
    public class GeneratorDriverTests
    {
        const string Usings = """
            using System;
            using System.Collections.Generic;
            using System.IO;
            using System.Net.Http;
            using System.Threading;
            using System.Threading.Tasks;
            using TqkLibrary.Asp.ToolKit.Contracts.Attributes;
            using TqkLibrary.Asp.ToolKit.Http;
            using TqkLibrary.Asp.ToolKit.Http.Attributes;

            """;

        static GeneratorRunner Run(string contract, string client = "[GenerateApiClient(typeof(IC))] public partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } }")
            => new(Usings + "namespace N {\n" + contract + "\n" + client + "\n}");

        static void AssertClean(GeneratorRunner run)
        {
            Assert.True(run.GeneratorDiagnostics.IsEmpty && run.CompilationDiagnostics.IsEmpty, run.Describe());
            Assert.Single(run.GeneratedSources);
        }

        static void AssertDiagnostic(GeneratorRunner run, string id)
        {
            Assert.True(run.GeneratorDiagnostics.Any(x => x.Id == id), $"expected {id}:" + Environment.NewLine + run.Describe());
            Assert.Empty(run.GeneratedSources);
        }

        [Fact]
        public void FullContract_CompilesWithoutDiagnostics()
        {
            GeneratorRunner run = Run("""
                public enum Kind { A, B }
                public sealed class Dto { public int Id { get; set; } }
                [ApiRoute("api/things")]
                public interface IBase
                {
                    [ApiGet("base/{id:int}")] Task<Dto> BaseAsync(int id);
                }
                [ApiRoute("/api/c/")]
                public interface IC : IBase
                {
                    [ApiGet("{id}/{name?}")] Task<Dto> GetAsync(int id, string? name, Kind kind = Kind.B, int page = 1, string sort = "a\"b", CancellationToken cancellationToken = default);
                    [ApiGet("~/root/{**rest}")] Task<string> CatchAllAsync(string rest, [ApiFromQuery("q")] Guid[] ids, DateTime? at);
                    [ApiPost] Task<Dto> CreateAsync(Dto body, [ApiFromHeader("X-Key")] string? key);
                    [ApiPut("{id}")] Task PutAsync([ApiFromRoute] int id, [ApiFromBody] string text);
                    [ApiPatch("{class}")] Task<int?> PatchAsync(string @class, decimal value = 1.5m);
                    [ApiDelete] Task DeleteAsync(IEnumerable<long> ids);
                    [ApiPost("upload")] Task<long> UploadAsync(Stream data, CancellationToken ct);
                    [ApiGet("download")] Task<Stream> DownloadAsync();
                    [ApiGet("{{literal}}/x")] Task<List<Dto>> ListAsync();
                }
                """);
            AssertClean(run);
            string source = run.GeneratedSources[0];
            Assert.Contains("public global::TqkLibrary.Asp.ToolKit.Http.Batch.BatchStreamHandle Download()", source);
            Assert.Contains("public global::TqkLibrary.Asp.ToolKit.Http.Batch.BatchResultHandle<global::N.Dto> Base(int id)", source);
            Assert.Contains("public new ClientBatch Batch()", source);
            Assert.DoesNotContain("Requests =>", source);
            Assert.Contains("\"api/things/base/\"", source);
            Assert.Contains("\"root/\"", source);
            Assert.Contains("\"api/c/{literal}/x\"", source);
        }

        [Fact]
        public void InternalClientInGlobalNamespace_Compiles()
        {
            GeneratorRunner run = new(Usings + """
                public interface IC { [ApiGet("x")] Task<string> GetAsync(); }
                [GenerateApiClient(typeof(IC))] internal partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } }
                """);
            AssertClean(run);
            Assert.Contains("internal sealed class ClientBatch", run.GeneratedSources[0]);
            Assert.Contains("internal static class __Client_Requests", run.GeneratedSources[0]);
        }

        [Fact]
        public void UserImplementedMethod_IsNotGenerated()
        {
            GeneratorRunner run = Run(
                "public interface IC { [ApiGet(\"x\")] Task<string> GetAsync(int id); }",
                "[GenerateApiClient(typeof(IC))] public partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } public Task<string> GetAsync(int id) => Task.FromResult(\"own\"); }");
            AssertClean(run);
            Assert.DoesNotContain("public global::System.Threading.Tasks.Task<string> GetAsync(", run.GeneratedSources[0]);
        }

        [Fact]
        public void ExplicitlyImplementedMethod_IsNotGenerated()
        {
            GeneratorRunner run = Run(
                "public interface IC { [ApiGet(\"x\")] Task<string> GetAsync(int id); }",
                "[GenerateApiClient(typeof(IC))] public partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } Task<string> IC.GetAsync(int id) => Task.FromResult(\"own\"); }");
            AssertClean(run);
            Assert.DoesNotContain("public global::System.Threading.Tasks.Task<string> GetAsync(", run.GeneratedSources[0]);
        }

        [Fact]
        public void AttributeOnTwoPartialDeclarations_GeneratesOnce()
        {
            GeneratorRunner run = Run("""
                public interface IC { [ApiGet("x")] Task<string> GetAsync(); }
                public interface IC2 { [ApiGet("y")] Task<string> OtherAsync(); }
                """,
                "[GenerateApiClient(typeof(IC))] public partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } }\n"
                + "[GenerateApiClient(typeof(IC2))] public partial class Client { }");
            AssertClean(run);
            Assert.Contains("OtherAsync", run.GeneratedSources[0]);
        }

        [Fact]
        public void SpecialDefaultValues_Compile()
        {
            GeneratorRunner run = Run("""
                public interface IC
                {
                    [ApiGet("x")] Task<string> GetAsync(double d = double.NaN, double n = double.NegativeInfinity, float f = float.PositiveInfinity,
                        decimal m = 79228162514264337593543950335m, decimal small = 0.1m, double plain = 0.1);
                }
                """);
            AssertClean(run);
            Assert.Contains("double.NaN", run.GeneratedSources[0]);
            Assert.Contains("79228162514264337593543950335m", run.GeneratedSources[0]);
        }

        [Fact]
        public void ParameterNamesOfGeneratedLocals_Compile()
        {
            GeneratorRunner run = Run("""
                public interface IC
                {
                    [ApiPost("{__path}")] Task<string> PostAsync(string __path, string? __query, [ApiFromHeader("X-B")] string? __builder, string? _api, [ApiFromBody] string? api);
                }
                """);
            AssertClean(run);
        }

        [Fact]
        public void BatchMemberOfUser_WarnsAndKeepsIt()
        {
            GeneratorRunner run = Run(
                "public interface IC { [ApiGet(\"x\")] Task<string> GetAsync(); }",
                "[GenerateApiClient(typeof(IC))] public partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } public new int Batch => 1; }");
            Assert.Contains(run.GeneratorDiagnostics, x => x.Id == "TQKHTTP019");
            Assert.True(run.CompilationDiagnostics.IsEmpty, run.Describe());
            Assert.DoesNotContain("Batch()", run.GeneratedSources[0]);
        }

        [Fact]
        public void OperationNamedLikeBatchBuilderMember_WarnsAndSkipsBatchMethod()
        {
            GeneratorRunner run = Run("public interface IC { [ApiGet(\"x\")] Task<int> CountAsync(); [ApiGet(\"y\")] Task<int> TotalAsync(); }");
            Assert.Contains(run.GeneratorDiagnostics, x => x.Id == "TQKHTTP020");
            Assert.True(run.CompilationDiagnostics.IsEmpty, run.Describe());
            Assert.Contains("CountAsync(", run.GeneratedSources[0]);
            Assert.Contains("BatchResultHandle<int> Total()", run.GeneratedSources[0]);
        }

        [Fact]
        public void TwoOperationsSameRequestName_ReportsDiagnostic()
        {
            AssertDiagnostic(Run("public interface IC { [ApiGet(\"a\")] Task<string> GetAsync(int id); [ApiGet(\"b\")] Task<string> Get(int id); }"), "TQKHTTP017");
            AssertDiagnostic(Run("public interface IC { [ApiGet(\"a\")] Task<string> GetAsync(int id); [ApiGet(\"b\")] Task<string> GetAsync(int id, CancellationToken ct); }"), "TQKHTTP017");
        }

        [Fact]
        public void SameMethodTwoContractsDifferentRoute_ReportsDiagnostic()
        {
            GeneratorRunner run = Run("""
                public interface IA { [ApiGet("a")] Task<string> GetAsync(int id); }
                public interface IC { [ApiGet("b")] Task<string> GetAsync(int id); }
                """,
                "[GenerateApiClient(typeof(IA))][GenerateApiClient(typeof(IC))] public partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } }");
            AssertDiagnostic(run, "TQKHTTP018");
        }

        [Theory]
        [InlineData("public class IC { }", "TQKHTTP001")]
        [InlineData("public interface IC { Task<string> GetAsync(); }", "TQKHTTP002")]
        [InlineData("public interface IC { [ApiGet][ApiPost] Task<string> GetAsync(); }", "TQKHTTP002")]
        [InlineData("public interface IC { [ApiGet] string Get(); }", "TQKHTTP003")]
        [InlineData("public interface IC { [ApiGet] ValueTask<string> GetAsync(); }", "TQKHTTP003")]
        [InlineData("public class D { } public interface IC { [ApiPost] Task PostAsync(D a, D b); }", "TQKHTTP004")]
        [InlineData("public class D { } public interface IC { [ApiGet] Task GetAsync([ApiFromBody] D a); }", "TQKHTTP005")]
        [InlineData("public interface IC { [ApiGet(\"x\")] Task GetAsync([ApiFromRoute] int id); }", "TQKHTTP006")]
        [InlineData("public interface IC { [ApiGet(\"{id}\")] Task GetAsync([ApiFromQuery] int id); }", "TQKHTTP007")]
        [InlineData("public interface IC { [ApiGet(\"{id\")] Task GetAsync(int id); }", "TQKHTTP008")]
        [InlineData("public interface IC { [ApiGet(\"{}\")] Task GetAsync(); }", "TQKHTTP008")]
        [InlineData("public interface IC { string Name { get; } }", "TQKHTTP009")]
        [InlineData("public interface IC { [ApiGet] Task<T> GetAsync<T>(); }", "TQKHTTP009")]
        [InlineData("public interface IC { [ApiGet] Task<MemoryStream> GetAsync(); }", "TQKHTTP010")]
        [InlineData("public class D { } public interface IC { [ApiGet] Task GetAsync(D filter); }", "TQKHTTP011")]
        [InlineData("public class D { } public interface IC { [ApiPost] Task PostAsync([ApiFromHeader] D h); }", "TQKHTTP011")]
        [InlineData("public interface IC { [ApiGet] Task GetAsync(ref int x); }", "TQKHTTP012")]
        public void ContractRuleViolation_ReportsDiagnostic(string contract, string id)
            => AssertDiagnostic(Run(contract), id);

        [Theory]
        [InlineData("[GenerateApiClient(typeof(IC))] public class Client : BaseApi { public Client(HttpClient h) : base(h) { } }", "TQKHTTP013")]
        [InlineData("[GenerateApiClient(typeof(IC))] public partial class Client { }", "TQKHTTP014")]
        [InlineData("public partial class Outer { [GenerateApiClient(typeof(IC))] public partial class Client : BaseApi { public Client(HttpClient h) : base(h) { } } }", "TQKHTTP015")]
        [InlineData("[GenerateApiClient(typeof(IC))] public partial class Client<T> : BaseApi { public Client(HttpClient h) : base(h) { } }", "TQKHTTP015")]
        public void ClientClassViolation_ReportsDiagnostic(string client, string id)
            => AssertDiagnostic(Run("public interface IC { [ApiGet] Task GetAsync(); }", client), id);

        [Fact]
        public void Diagnostic_PointsAtContractMethod()
        {
            GeneratorRunner run = Run("public interface IC { [ApiGet] string Get(); }");
            Diagnostic diagnostic = Assert.Single(run.GeneratorDiagnostics);
            FileLinePositionSpan span = diagnostic.Location.GetLineSpan();
            Assert.Equal(GeneratorRunner.FilePath, span.Path);
            Assert.Equal(10, span.StartLinePosition.Line); // 0-based: 9 usings, the namespace, then the contract
            Assert.Contains("IC.Get", diagnostic.GetMessage());
        }
    }
}
