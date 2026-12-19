namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>Names shared by the batch client and the batch endpoint.</summary>
    public static class BatchWireConstants
    {
        /// <summary>Media type of the batch request and response.</summary>
        public const string MultipartMixed = "multipart/mixed";

        /// <summary>Media type of a part.</summary>
        public const string ApplicationHttp = "application/http";

        /// <summary><c>msgtype</c> parameter of a request part.</summary>
        public const string MsgTypeRequest = "request";

        /// <summary><c>msgtype</c> parameter of a response part.</summary>
        public const string MsgTypeResponse = "response";

        /// <summary>Part header carrying the item id as <c>&lt;id&gt;</c>.</summary>
        public const string ContentId = "Content-ID";

        /// <summary>Batch request header: <c>false</c> stops the server after the first failed item.</summary>
        public const string ContinueOnErrorHeader = "X-Batch-Continue-On-Error";

        /// <summary>Default relative path of the batch endpoint.</summary>
        public const string DefaultBatchPath = "api/$batch";
    }
}
