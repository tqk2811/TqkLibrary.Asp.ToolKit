using Microsoft.CodeAnalysis;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Analyzers.Tests.Infrastructure;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Analyzers.Tests
{
    /// <summary>A controller repeating its contract is clean; each kind of contradiction gives its TQKASP diagnostic.</summary>
    public class ContractControllerAnalyzerTests
    {
        const string Usings = """
            using System.IO;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using TqkLibrary.Asp.ToolKit.Contracts.Attributes;

            """;

        const string Contract = """
            public sealed class Dto { public string? Name { get; set; } }
            [ApiRoute("api/things")]
            public interface IThings
            {
                [ApiGet("{id}")] Task<string> GetAsync(int id, [ApiFromHeader("X-Tenant")] string? tenant, CancellationToken cancellationToken);
                [ApiPost("items")] [ApiStatusCode(201)] Task<string> CreateAsync(Dto request);
                [ApiGet("search")] Task<string> SearchAsync([ApiFromQuery("q")] string? query, int page);
            }
            """;

        /// <summary>Clean implementation of <c>IThings.CreateAsync</c> and <c>SearchAsync</c> for tests that vary <c>GetAsync</c>.</summary>
        const string OtherMembers = """
                public Task<string> CreateAsync(Dto request) => Task.FromResult("");
                public Task<string> SearchAsync(string? query, int page) => Task.FromResult("");
            """;

        static AnalyzerRunner Run(string controller)
        {
            AnalyzerRunner run = new(Usings + "namespace N {\n" + Contract + "\n" + controller + "\n}");
            Assert.True(run.CompilationDiagnostics.IsEmpty, run.Describe());
            return run;
        }

        static Diagnostic AssertSingle(AnalyzerRunner run, string id)
        {
            Assert.True(run.AnalyzerDiagnostics.Length == 1 && run.AnalyzerDiagnostics[0].Id == id, $"expected one {id}:" + Environment.NewLine + run.Describe());
            Assert.Equal(DiagnosticSeverity.Error, run.AnalyzerDiagnostics[0].Severity);
            return run.AnalyzerDiagnostics[0];
        }

        static string Located(Diagnostic diagnostic)
            => diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan);

        [Fact]
        public void NoOwnRouting_IsClean()
        {
            AnalyzerRunner run = Run("""
                [ApiController]
                public sealed class ThingsController : ControllerBase, IThings
                {
                    public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                """ + OtherMembers + "}");
            Assert.True(run.AnalyzerDiagnostics.IsEmpty, run.Describe());
        }

        [Fact]
        public void RedundantDeclarationsEqualToContract_AreClean()
        {
            AnalyzerRunner run = Run("""
                [ApiController]
                [Route("/api/things/")]
                public sealed class ThingsController : ControllerBase, IThings
                {
                    [HttpGet("{id}")]
                    public Task<string> GetAsync([FromRoute] int id, [FromHeader(Name = "x-tenant")] string? tenant, [FromServices] CancellationToken cancellationToken) => Task.FromResult("");
                    [AcceptVerbs("post", Route = "items")]
                    [ProducesResponseType(typeof(string), 201)]
                    [ProducesResponseType(400)]
                    [ProducesResponseType(typeof(string), 404)]
                    public Task<string> CreateAsync([FromBody] Dto request) => Task.FromResult("");
                    [HttpGet("~/api/things/search")]
                    public Task<string> SearchAsync([FromQuery(Name = "q")] string? query, [FromQuery] int page) => Task.FromResult("");
                    [HttpGet("other")]
                    public Task<string> NotInContractAsync([FromQuery] string x) => Task.FromResult("");
                }
                """);
            Assert.True(run.AnalyzerDiagnostics.IsEmpty, run.Describe());
        }

        [Fact]
        public void NotAController_IsIgnored()
        {
            AnalyzerRunner run = Run("""
                [NonController]
                public sealed class ThingsController : ControllerBase, IThings
                {
                    [HttpPut("x")]
                    public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                """ + OtherMembers + "}");
            Assert.True(run.AnalyzerDiagnostics.IsEmpty, run.Describe());
        }

        [Fact]
        public void ExplicitImplementationAndNonAction_AreIgnored()
        {
            AnalyzerRunner run = Run("""
                public sealed class ThingsController : ControllerBase, IThings
                {
                    [HttpPut("x")]
                    Task<string> IThings.GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                    [NonAction] [HttpPut("y")]
                    public Task<string> CreateAsync(Dto request) => Task.FromResult("");
                    public Task<string> SearchAsync(string? query, int page) => Task.FromResult("");
                }
                """);
            Assert.True(run.AnalyzerDiagnostics.IsEmpty, run.Describe());
        }

        [Fact]
        public void ControllerRouteDifferentFromPrefix_IsTQKASP001()
        {
            Diagnostic d = AssertSingle(Run("""
                [Route("api/other")]
                public sealed class ThingsController : ControllerBase, IThings
                {
                    public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                """ + OtherMembers + "}"), "TQKASP001");
            Assert.Equal("Route(\"api/other\")", Located(d));
            Assert.Contains("'api/other'", d.GetMessage());
            Assert.Contains("'api/things'", d.GetMessage());
        }

        [Fact]
        public void ActionRouteDifferentFromContract_IsTQKASP002()
        {
            Diagnostic d = AssertSingle(Run("""
                public sealed class ThingsController : ControllerBase, IThings
                {
                    [HttpGet("api/things/by-id/{id}")]
                    public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                """ + OtherMembers + "}"), "TQKASP002");
            Assert.Contains("'ThingsController.GetAsync' implements 'IThings.GetAsync'", d.GetMessage());
            Assert.Contains("'api/things/{id}'", d.GetMessage());
        }

        [Fact]
        public void ActionRouteCombinedWithControllerRoute_IsTQKASP002()
        {
            Diagnostic d = AssertSingle(Run("""
                [Route("api/things")]
                public sealed class ThingsController : ControllerBase, IThings
                {
                    [Route("{id}/x")]
                    public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                """ + OtherMembers + "}"), "TQKASP002");
            Assert.Contains("'api/things/{id}/x'", d.GetMessage());
        }

        [Theory]
        [InlineData("[HttpPost]", "'POST'")]
        [InlineData("[AcceptVerbs(\"GET\", \"PUT\")]", "'GET,PUT'")]
        public void HttpMethodDifferentFromContract_IsTQKASP003(string attribute, string expected)
        {
            Diagnostic d = AssertSingle(Run("public sealed class ThingsController : ControllerBase, IThings {\n" + attribute + "\n"
                + "public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult(\"\");\n"
                + OtherMembers + "}"), "TQKASP003");
            Assert.Contains(expected, d.GetMessage());
            Assert.Contains("'GET'", d.GetMessage());
        }

        [Theory]
        [InlineData("[FromQuery] int id, string? tenant", "parameter 'id' is bound from Query but the contract binds it from Route")]
        [InlineData("int id, [FromQuery] string? tenant", "parameter 'tenant' is bound from Query but the contract binds it from Header")]
        [InlineData("int id, [FromServices] string? tenant", "parameter 'tenant' is bound from Services but the contract binds it from Header")]
        public void BindingSourceDifferentFromContract_IsTQKASP004(string parameters, string expected)
        {
            Diagnostic d = AssertSingle(Run("public sealed class ThingsController : ControllerBase, IThings {\n"
                + "public Task<string> GetAsync(" + parameters + ", CancellationToken cancellationToken) => Task.FromResult(\"\");\n"
                + OtherMembers + "}"), "TQKASP004");
            Assert.Contains(expected, d.GetMessage());
        }

        [Fact]
        public void InferredBodyAgainstFromQuery_IsTQKASP004()
        {
            Diagnostic d = AssertSingle(Run("""
                public sealed class ThingsController : ControllerBase, IThings
                {
                    public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                    public Task<string> CreateAsync([FromQuery] Dto request) => Task.FromResult("");
                    public Task<string> SearchAsync(string? query, int page) => Task.FromResult("");
                }
                """), "TQKASP004");
            Assert.Contains("bound from Query but the contract binds it from Body", d.GetMessage());
            Assert.Equal("FromQuery", Located(d));
        }

        [Theory]
        [InlineData("int id, [FromHeader(Name = \"X-Other\")] string? tenant", "'X-Other' but the contract name is 'X-Tenant'")]
        [InlineData("[FromRoute(Name = \"key\")] int id, string? tenant", "'key' but the contract name is 'id'")]
        public void BindingNameDifferentFromContract_IsTQKASP005(string parameters, string expected)
        {
            Diagnostic d = AssertSingle(Run("public sealed class ThingsController : ControllerBase, IThings {\n"
                + "public Task<string> GetAsync(" + parameters + ", CancellationToken cancellationToken) => Task.FromResult(\"\");\n"
                + OtherMembers + "}"), "TQKASP005");
            Assert.Contains(expected, d.GetMessage());
        }

        [Fact]
        public void QueryNameDifferentFromContract_IsTQKASP005()
        {
            Diagnostic d = AssertSingle(Run("""
                public sealed class ThingsController : ControllerBase, IThings
                {
                    public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                    public Task<string> CreateAsync(Dto request) => Task.FromResult("");
                    public Task<string> SearchAsync([FromQuery(Name = "query")] string? query, int page) => Task.FromResult("");
                }
                """), "TQKASP005");
            Assert.Contains("'query' but the contract name is 'q'", d.GetMessage());
        }

        [Theory]
        [InlineData("[ProducesResponseType(typeof(string), 200)]", "200")]
        [InlineData("[ProducesResponseType<string>(202)]", "202")]
        public void SuccessStatusDifferentFromContract_IsTQKASP006(string attribute, string expected)
        {
            Diagnostic d = AssertSingle(Run("public sealed class ThingsController : ControllerBase, IThings {\n"
                + "public Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult(\"\");\n"
                + attribute + "\npublic Task<string> CreateAsync(Dto request) => Task.FromResult(\"\");\n"
                + "public Task<string> SearchAsync(string? query, int page) => Task.FromResult(\"\");\n}"), "TQKASP006");
            Assert.Contains($"success status {expected} but the contract status is 201", d.GetMessage());
        }

        [Fact]
        public void InheritedActionAttributes_AreChecked()
        {
            Diagnostic d = AssertSingle(Run("""
                public abstract class ThingsBase : ControllerBase
                {
                    [HttpDelete]
                    public virtual Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                }
                public sealed class ThingsController : ThingsBase, IThings
                {
                    public override Task<string> GetAsync(int id, string? tenant, CancellationToken cancellationToken) => Task.FromResult("");
                """ + OtherMembers + "}"), "TQKASP003");
            Assert.Contains("'DELETE'", d.GetMessage());
        }

        [Fact]
        public void ContractWithoutPrefix_RejectsAnyControllerRoute()
        {
            AnalyzerRunner run = new(Usings + """
                namespace N {
                public interface IPlain { [ApiGet("ping")] Task<string> PingAsync(); }
                [Route("api")]
                public sealed class PlainController : ControllerBase, IPlain
                {
                    public Task<string> PingAsync() => Task.FromResult("");
                }
                }
                """);
            Assert.True(run.CompilationDiagnostics.IsEmpty, run.Describe());
            Diagnostic d = AssertSingle(run, "TQKASP001");
            Assert.Contains("prefix is '(none)'", d.GetMessage());
        }
    }
}
