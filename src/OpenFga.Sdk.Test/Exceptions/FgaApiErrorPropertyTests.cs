using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using OpenFga.Sdk.Constants;
using OpenFga.Sdk.Exceptions;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace OpenFga.Sdk.Test.Exceptions;

/// <summary>
/// Property-based tests for turning error responses, whose status and body are controlled by the server
/// (or a proxy in front of it), into <see cref="FgaApiError"/>s.
/// </summary>
public class FgaApiErrorPropertyTests {
    private static readonly Arbitrary<int> ErrorStatuses =
        Gen.OneOf(Gen.Elements(400, 401, 403, 404, 422, 429, 500, 501, 503), Gen.Choose(400, 599)).ToArbitrary();

    private static HttpResponseMessage CreateResponse(int status, string body) =>
        new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static async Task<ApiException> CreateErrorAsync(HttpResponseMessage response) {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{FgaConstants.TestApiUrl}/stores/01ARZ3NDEKTSV4RRFFQ69G5FAV/check");
        return await ApiException.CreateSpecificExceptionAsync(response, request, "Check");
    }

    [Property]
    public Property CreateSpecificException_ErrorEnvelope_SurfacesCodeAndMessageVerbatim() =>
        Prop.ForAll(ErrorStatuses, ArbMap.Default.ArbFor<string>(), ArbMap.Default.ArbFor<string>(), async (status, code, message) => {
            using var response = CreateResponse(status, JsonSerializer.Serialize(new { code, message }));
            var error = (FgaApiError)await CreateErrorAsync(response);

            Assert.Equal(code, error.ApiError.ErrorCode);
            Assert.Equal(message, error.ApiError.Message);
        });
}