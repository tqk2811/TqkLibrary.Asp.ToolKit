using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Security.Claims;

namespace TqkLibrary.Asp.ToolKit.Mcp.Sample
{
    [McpServerToolType]
    public sealed class OrderTools
    {
        [McpServerTool(Name = "list_orders"), Need("Orders.View"), Description("Lists the orders.")]
        public static string List(ClaimsPrincipal user) => $"orders of {user.FindFirstValue(ClaimTypes.NameIdentifier)}: 1, 2, 3";

        [McpServerTool(Name = "delete_order"), Need("Orders.Delete"), Description("Deletes an order.")]
        public static string Delete(int id) => $"order {id} deleted";
    }
}
