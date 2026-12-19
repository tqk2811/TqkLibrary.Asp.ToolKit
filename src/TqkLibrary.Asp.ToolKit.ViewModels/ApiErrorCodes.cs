namespace TqkLibrary.Asp.ToolKit.ViewModels
{
    /// <summary>Generic error codes for <see cref="ApiError.Code"/> and <see cref="FieldError.Code"/>.</summary>
    public static class ApiErrorCodes
    {
        public const string ValidationFailed = "VALIDATION_FAILED";
        public const string InternalError = "INTERNAL_ERROR";
        public const string Unauthorized = "UNAUTHORIZED";
        public const string Forbidden = "FORBIDDEN";
        public const string NotFound = "NOT_FOUND";
        public const string Conflict = "CONFLICT";

        public const string FieldRequired = "FIELD_REQUIRED";
        public const string FieldInvalidValue = "FIELD_INVALID_VALUE";
        public const string FieldInvalidFormat = "FIELD_INVALID_FORMAT";
        public const string FieldOutOfRange = "FIELD_OUT_OF_RANGE";
        public const string FieldTooLong = "FIELD_TOO_LONG";
        public const string FieldTooShort = "FIELD_TOO_SHORT";

        /// <summary>Batch has more items than the server allows.</summary>
        public const string BatchTooLarge = "BATCH_TOO_LARGE";
        /// <summary>A batch item targets the batch endpoint itself.</summary>
        public const string BatchNestedNotAllowed = "BATCH_NESTED_NOT_ALLOWED";
        /// <summary>A batch item path is outside the allowed prefixes.</summary>
        public const string BatchPathNotAllowed = "BATCH_PATH_NOT_ALLOWED";
        /// <summary>A batch item was not run because an earlier item failed and continueOnError is false.</summary>
        public const string BatchItemSkipped = "BATCH_ITEM_SKIPPED";
        /// <summary>A batch item request or response is not JSON (file/stream endpoints cannot be batched).</summary>
        public const string BatchItemNotJson = "BATCH_ITEM_NOT_JSON";
    }
}
