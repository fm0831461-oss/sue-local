using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

[Collection("SueIntegration")]
public class VotingHubTests
{
    private const char RecordSeparator = '\u001e';
    private readonly TestWebAppFactory _factory;

    public VotingHubTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task Negotiate_WithoutToken_Returns401()
    {
        using var client = _factory.CreateClient();
        using var resp = await client.PostAsync("/hubs/voting/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [TestDbFact]
    public async Task VotingHub_JoinGroupAuthorization_EnforcesRoleAndClassBoundaries()
    {
        var stuTok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");
        var teachTok = await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123");
        var superTok = await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123");

        // Student: denied admin group and class 2, allowed class 1
        var (stuAdminOk, stuAdminErr) = await InvokeHubAsync(stuTok, "JoinAdminGroup");
        Assert.False(stuAdminOk);
        Assert.False(string.IsNullOrEmpty(stuAdminErr));

        var (stuClass2Ok, stuClass2Err) = await InvokeHubAsync(stuTok, "JoinClassGroup", 2L);
        Assert.False(stuClass2Ok);
        Assert.Contains("not authorized", stuClass2Err, StringComparison.OrdinalIgnoreCase);

        var (stuClass1Ok, _) = await InvokeHubAsync(stuTok, "JoinClassGroup", 1L);
        Assert.True(stuClass1Ok);

        // Teacher S1 (Admin): denied class 2, allowed class 1 and admin group
        var (t1Class2Ok, _) = await InvokeHubAsync(teachTok, "JoinClassGroup", 2L);
        Assert.False(t1Class2Ok);

        var (t1Class1Ok, _) = await InvokeHubAsync(teachTok, "JoinClassGroup", 1L);
        Assert.True(t1Class1Ok);

        var (t1AdminOk, _) = await InvokeHubAsync(teachTok, "JoinAdminGroup");
        Assert.True(t1AdminOk);

        // SuperAdmin: allowed any class and admin group
        var (supClass2Ok, _) = await InvokeHubAsync(superTok, "JoinClassGroup", 2L);
        Assert.True(supClass2Ok);

        var (supAdminOk, _) = await InvokeHubAsync(superTok, "JoinAdminGroup");
        Assert.True(supAdminOk);
    }

    // Minimal SignalR JSON Hub Protocol over TestServer WebSocket (no extra client packages required).
    private async Task<(bool Ok, string? Error)> InvokeHubAsync(string token, string target, params object[] args)
    {
        var wsClient = _factory.Server.CreateWebSocketClient();
        var uri = new Uri(_factory.Server.BaseAddress, $"/hubs/voting?access_token={Uri.EscapeDataString(token)}");
        using var ws = await wsClient.ConnectAsync(uri, CancellationToken.None);

        // 1. Handshake
        await SendFrameAsync(ws, "{\"protocol\":\"json\",\"version\":1}");
        _ = await ReadNextMessageAsync(ws);

        // 2. Invocation (type 1)
        var invocation = JsonSerializer.Serialize(new
        {
            type = 1,
            invocationId = "1",
            target,
            arguments = args
        });
        await SendFrameAsync(ws, invocation);

        // 3. Read until Completion (type 3) for invocationId "1"
        for (int i = 0; i < 10; i++)
        {
            var raw = await ReadNextMessageAsync(ws);
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.TryGetProperty("type", out var t) && t.GetInt32() == 3)
            {
                var err = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String
                    ? e.GetString()
                    : null;
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
                return (err == null, err);
            }
        }

        throw new InvalidOperationException($"No SignalR completion frame received for {target}.");
    }

    private static async Task SendFrameAsync(WebSocket ws, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json + RecordSeparator);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static async Task<string> ReadNextMessageAsync(WebSocket ws)
    {
        var sb = new StringBuilder();
        var buffer = new byte[4096];
        while (true)
        {
            var result = await ws.ReceiveAsync(buffer, CancellationToken.None);
            sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            var text = sb.ToString();
            var idx = text.IndexOf(RecordSeparator);
            if (idx >= 0) return text[..idx];
            if (result.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException("WebSocket closed before completion frame.");
        }
    }
}
