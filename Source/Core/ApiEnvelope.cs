using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace RimAssistant.Core
{
    /// <summary>
    /// Standardized API envelope representing an operation result without payload data.
    /// </summary>
    public class ApiResult
    {
        public bool Success { get; set; }

        [JsonIgnore]
        public int? StatusCode { get; set; }

        public List<string> Errors { get; set; } = new List<string>();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Creates a successful operation result.
        /// </summary>
        public static ApiResult Ok() => new ApiResult
        {
            Success = true,
            Errors = new List<string>()
        };

        /// <summary>
        /// Creates a failed operation result with a single error message.
        /// </summary>
        public static ApiResult Fail(string error) => new ApiResult
        {
            Success = false,
            Errors = string.IsNullOrEmpty(error) ? new List<string>() : new List<string> { error }
        };

        /// <summary>
        /// Creates a failed operation result with a single error message and explicit HTTP status code.
        /// </summary>
        public static ApiResult Fail(string error, int statusCode) => new ApiResult
        {
            Success = false,
            StatusCode = statusCode,
            Errors = string.IsNullOrEmpty(error) ? new List<string>() : new List<string> { error }
        };

        /// <summary>
        /// Creates a failed operation result with multiple error messages.
        /// </summary>
        public static ApiResult Fail(IEnumerable<string> errors) => new ApiResult
        {
            Success = false,
            Errors = errors?.ToList() ?? new List<string>()
        };

        /// <summary>
        /// Creates a failed operation result with multiple error messages and explicit HTTP status code.
        /// </summary>
        public static ApiResult Fail(IEnumerable<string> errors, int statusCode) => new ApiResult
        {
            Success = false,
            StatusCode = statusCode,
            Errors = errors?.ToList() ?? new List<string>()
        };
    }

    /// <summary>
    /// Standardized API envelope representing an operation result with typed payload data.
    /// </summary>
    /// <typeparam name="T">Payload data type.</typeparam>
    public class ApiResult<T>
    {
        public bool Success { get; set; }

        [JsonIgnore]
        public int? StatusCode { get; set; }

        [JsonProperty("data", NullValueHandling = NullValueHandling.Include)]
        public T Data { get; set; }

        public List<string> Errors { get; set; } = new List<string>();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Creates a successful operation result with the specified payload data.
        /// </summary>
        public static ApiResult<T> Ok(T data) => new ApiResult<T>
        {
            Success = true,
            Data = data,
            Errors = new List<string>()
        };

        /// <summary>
        /// Creates a failed operation result with a single error message.
        /// </summary>
        public static ApiResult<T> Fail(string error) => new ApiResult<T>
        {
            Success = false,
            Errors = string.IsNullOrEmpty(error) ? new List<string>() : new List<string> { error }
        };

        /// <summary>
        /// Creates a failed operation result with a single error message and explicit HTTP status code.
        /// </summary>
        public static ApiResult<T> Fail(string error, int statusCode) => new ApiResult<T>
        {
            Success = false,
            StatusCode = statusCode,
            Errors = string.IsNullOrEmpty(error) ? new List<string>() : new List<string> { error }
        };

        /// <summary>
        /// Creates a failed operation result with multiple error messages.
        /// </summary>
        public static ApiResult<T> Fail(IEnumerable<string> errors) => new ApiResult<T>
        {
            Success = false,
            Errors = errors?.ToList() ?? new List<string>()
        };

        /// <summary>
        /// Creates a failed operation result with multiple error messages and explicit HTTP status code.
        /// </summary>
        public static ApiResult<T> Fail(IEnumerable<string> errors, int statusCode) => new ApiResult<T>
        {
            Success = false,
            StatusCode = statusCode,
            Errors = errors?.ToList() ?? new List<string>()
        };
    }
}
