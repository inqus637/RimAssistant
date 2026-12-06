using System.Collections.Generic;
using RimAssistant.Agent;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class HttpStatusMapperTests
    {
        [Fact]
        public void DetermineStatusCode_NonGeneric_ReturnsExpectedCodes()
        {
            // Null result defaults to 200
            Assert.Equal(200, HttpStatusMapper.DetermineStatusCode(null));

            // Success result -> 200
            Assert.Equal(200, HttpStatusMapper.DetermineStatusCode(ApiResult.Ok()));

            // "not found" (case-insensitive) -> 404
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("Pawn not found on map")));
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("RESOURCE NOT FOUND: steel")));
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail(new[] { "ok so far", "Designation Not Found" })));

            // "validation..." (case-insensitive) -> 400
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("Validation failed: radius too small")));
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("VALIDATION ERROR: missing center")));
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail(new[] { "validation issue detected" })));

            // Generic/other failure -> 500
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("Internal game crash")));
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("NullReferenceException occurred")));
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail(new List<string>())));
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail(new string[] { null })));
        }

        [Fact]
        public void DetermineStatusCode_Generic_ReturnsExpectedCodes()
        {
            // Null result defaults to 200
            Assert.Equal(200, HttpStatusMapper.DetermineStatusCode<string>(null));

            // Success result -> 200
            Assert.Equal(200, HttpStatusMapper.DetermineStatusCode(ApiResult<string>.Ok("sample payload")));

            // "not found" -> 404
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult<int>.Fail("Item not found")));
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult<int>.Fail("NOT FOUND: ThingDef")));

            // "validation..." -> 400
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult<object>.Fail("Validation error: bad coordinate")));
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult<object>.Fail("VALIDATION: x must be positive")));

            // Other failure -> 500
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(ApiResult<string>.Fail("Unexpected failure")));
        }

        [Fact]
        public void DetermineStatusCode_ExplicitStatusCode_OverridesSubstringHeuristic()
        {
            // Explicit 500 overrides "not found" (which would normally map to 404)
            var failNotFound500 = ApiResult.Fail("item not found", 500);
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(failNotFound500));

            // Explicit 422 overrides "validation" (which would normally map to 400)
            var failValidation422 = ApiResult.Fail("validation: value out of bounds", 422);
            Assert.Equal(422, HttpStatusMapper.DetermineStatusCode(failValidation422));

            // Generic overload with explicit code
            var genericNotFound200 = ApiResult<string>.Fail("user not found", 200);
            Assert.Equal(200, HttpStatusMapper.DetermineStatusCode(genericNotFound200));

            var genericValidation409 = ApiResult<int>.Fail("validation conflict", 409);
            Assert.Equal(409, HttpStatusMapper.DetermineStatusCode(genericValidation409));

            // Explicit code on success result is also respected
            var success201 = ApiResult.Ok();
            success201.StatusCode = 201;
            Assert.Equal(201, HttpStatusMapper.DetermineStatusCode(success201));
        }

        [Fact]
        public void DetermineStatusCode_RequiredContracts_MappedCorrectly()
        {
            // message too long -> 400
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail(ConversationErrors.MessageTooLong)));
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult<object>.Fail(ConversationErrors.MessageTooLong)));
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("context error: message too long")));

            // conversation not found: x -> 404
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("conversation not found: conv_12345")));
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult<string>.Fail("conversation not found: conv_99999")));

            // validation: ... -> 400
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("validation: 'message' field is required")));
            Assert.Equal(400, HttpStatusMapper.DetermineStatusCode(ApiResult<object>.Fail("validation: request body is required")));

            // Not Found in another casing -> 404
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("ThingDef Not Found")));
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("RESOURCE NOT FOUND")));
            Assert.Equal(404, HttpStatusMapper.DetermineStatusCode(ApiResult<int>.Fail("zone NOT FOUND: 7")));

            // Cancelled. does not map to 4xx (remains 200 on success, 500 on fail)
            Assert.Equal(200, HttpStatusMapper.DetermineStatusCode(ApiResult<string>.Ok("Cancelled.")));
            Assert.Equal(200, HttpStatusMapper.DetermineStatusCode(ApiResult<object>.Ok(new { reply = "Cancelled." })));
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(ApiResult.Fail("Cancelled.")));
            Assert.Equal(500, HttpStatusMapper.DetermineStatusCode(ApiResult<string>.Fail("Cancelled.")));
        }
    }
}
