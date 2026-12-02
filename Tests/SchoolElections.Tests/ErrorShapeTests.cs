using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

// Every API error body is JSON with a "message" the frontend shows (getErrorMessage reads data.message).
[Collection("SueIntegration")]
public class ErrorShapeTests
{
    private readonly TestWebAppFactory _factory;

    public ErrorShapeTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    private static async Task<JsonElement> JsonBodyAsync(HttpResponseMessage resp)
    {
        Assert.Equal("application/json", resp.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    [TestDbFact]
    public async Task OwnClassFilter_Returns403WithMessageJson()
    {
        var teacher = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));

        using var resp = await teacher.GetAsync("/api/Admin/classes/2/non-voters");

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        var body = await JsonBodyAsync(resp);
        Assert.Equal("You can only manage your own class.", body.GetProperty("message").GetString());
    }

    [TestDbFact]
    public async Task ModelValidation_Returns400WithMessageAndFieldErrors()
    {
        using var client = _factory.CreateClient();

        using var invalid = await client.PostAsJsonAsync("/api/Auth/login", new { email = "", password = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var body = await JsonBodyAsync(invalid);
        Assert.Equal("One or more validation errors occurred.", body.GetProperty("message").GetString());
        var errors = body.GetProperty("errors");
        Assert.True(errors.TryGetProperty("Email", out var emailErrors) && emailErrors.GetArrayLength() > 0, errors.ToString());

        // A body that can't even be parsed gets the same shape.
        using var malformed = await client.PostAsync("/api/Auth/login",
            new StringContent("{\"email\": 5", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        var malformedBody = await JsonBodyAsync(malformed);
        Assert.False(string.IsNullOrWhiteSpace(malformedBody.GetProperty("message").GetString()));
    }
}
