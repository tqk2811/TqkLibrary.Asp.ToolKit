using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System.Text.Json;
using TqkLibrary.Asp.ToolKit.ViewModels.Batch;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.ViewModels.Tests
{
    public class BatchSerializationTests
    {
        static readonly JsonSerializerSettings NewtonsoftSettings = new()
        {
            // CamelCasePropertyNamesContractResolver would also camelCase dictionary keys ("accept-Language"):
            // harmless for header names (case-insensitive) but it breaks an exact round trip.
            ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy { ProcessDictionaryKeys = false } },
            NullValueHandling = NullValueHandling.Ignore,
        };

        static readonly JsonSerializerOptions SystemTextJsonOptions = new(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        const string RequestJson =
            """{"items":[{"id":"1","method":"GET","path":"api/users/5?x=1"},{"id":"2","method":"POST","path":"api/orders","headers":{"Accept-Language":["vi"]},"body":{"productId":3}}],"continueOnError":false}""";

        [Fact]
        public void Request_Newtonsoft_RoundTrip_BodyIsJToken()
        {
            BatchRequest request = JsonConvert.DeserializeObject<BatchRequest>(RequestJson, NewtonsoftSettings)!;
            Assert.Equal(2, request.Items.Count);
            Assert.False(request.ContinueOnError);
            Assert.Null(request.Items[0].Body);
            Assert.Equal("vi", request.Items[1].Headers!["Accept-Language"][0]);
            JToken body = Assert.IsAssignableFrom<JToken>(request.Items[1].Body);
            Assert.Equal(3, body.Value<int>("productId"));

            string json = JsonConvert.SerializeObject(request, NewtonsoftSettings);
            Assert.True(JToken.DeepEquals(JToken.Parse(RequestJson), JToken.Parse(json)));
        }

        [Fact]
        public void Request_SystemTextJson_RoundTrip_BodyIsJsonElement()
        {
            BatchRequest request = System.Text.Json.JsonSerializer.Deserialize<BatchRequest>(RequestJson, SystemTextJsonOptions)!;
            JsonElement body = Assert.IsType<JsonElement>(request.Items[1].Body);
            Assert.Equal(3, body.GetProperty("productId").GetInt32());

            string json = System.Text.Json.JsonSerializer.Serialize(request, SystemTextJsonOptions);
            Assert.True(JToken.DeepEquals(JToken.Parse(RequestJson), JToken.Parse(json)));
        }

        [Fact]
        public void Request_SerializesPlainObjectBody()
        {
            BatchRequest request = new()
            {
                Items = [new BatchRequestItem { Id = "a", Method = "PUT", Path = "api/x", Body = new { Name = "n" } }],
            };
            JObject json = JObject.Parse(JsonConvert.SerializeObject(request, NewtonsoftSettings));
            Assert.Equal("n", json["items"]![0]!["body"]!["name"]!.Value<string>());
            Assert.Null(json["continueOnError"]);
        }

        [Fact]
        public void Response_BodyHoldsSingleCallEnvelope()
        {
            const string responseJson =
                """{"requestId":"req_1","items":[{"id":"1","status":200,"body":{"requestId":"req_1:1","data":{"name":"a"}}},{"id":"2","status":404,"body":{"requestId":"req_1:2","error":{"code":"NOT_FOUND","message":"m"}}},{"id":"3","status":204}]}""";

            BatchResponse response = JsonConvert.DeserializeObject<BatchResponse>(responseJson, NewtonsoftSettings)!;
            Assert.Equal("req_1", response.RequestId);
            Assert.Equal(3, response.Items.Count);
            Assert.Equal(404, response.Items[1].Status);
            Assert.Null(response.Items[2].Body);

            ApiResponse<Dictionary<string, string>> ok = ((JToken)response.Items[0].Body!).ToObject<ApiResponse<Dictionary<string, string>>>()!;
            Assert.Equal("a", ok.Data!["name"]);
            ApiErrorResponse error = ((JToken)response.Items[1].Body!).ToObject<ApiErrorResponse>()!;
            Assert.Equal(ApiErrorCodes.NotFound, error.Error.Code);
            Assert.Equal("req_1:2", error.RequestId);

            BatchResponse stj = System.Text.Json.JsonSerializer.Deserialize<BatchResponse>(responseJson, SystemTextJsonOptions)!;
            Assert.Equal(204, stj.Items[2].Status);
        }
    }
}
