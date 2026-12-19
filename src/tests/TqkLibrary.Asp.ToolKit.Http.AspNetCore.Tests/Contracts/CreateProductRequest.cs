using System.ComponentModel.DataAnnotations;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts
{
    public sealed class CreateProductRequest
    {
        [Required]
        public string? Name { get; set; }
    }
}
