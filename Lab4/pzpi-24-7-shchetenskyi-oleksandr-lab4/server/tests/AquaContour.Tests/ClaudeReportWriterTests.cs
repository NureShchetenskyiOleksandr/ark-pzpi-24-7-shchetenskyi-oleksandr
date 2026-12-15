using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AquaContour.Api.Services.Reports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace AquaContour.Tests;

/// <summary>Перевірка запиту до мовної моделі на локальному імітаторі сервісу.</summary>
public class ClaudeReportWriterTests
{
    private static readonly ReportFacts Facts = new("DryRun: Main", "Fountain", "",
        ["DryRun: no flow for 12 s"], [], [], "", "en");

    private static ClaudeReportWriter Writer(string key, string url) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ANTHROPIC_API_KEY"] = key,
            ["LanguageModel:BaseUrl"] = url
        }).Build(),
        NullLogger<ClaudeReportWriter>.Instance);

    [Fact]
    public async Task WithoutKey_NothingIsSent() =>
        Assert.Null(await Writer("", "http://127.0.0.1:1").WriteAsync(Facts, default));

    [Fact]
    public async Task Request_CarriesFacts_AndTextIsReturned()
    {
        var port = FreePort();
        var url = $"http://127.0.0.1:{port}";
        using var listener = new HttpListener();
        listener.Prefixes.Add(url + "/");
        listener.Start();
        var request = ServeAsync(listener);

        var draft = await Writer("test-key", url).WriteAsync(Facts, default);
        var (path, beta, body) = await request;

        Assert.Equal("Draft text", draft!.Text);
        Assert.Equal("/v1/messages", path);
        Assert.Contains("server-side-fallback-2026-07-01", beta);
        Assert.Equal("claude-opus-5-5", body.GetProperty("model").GetString());
        Assert.Equal("default", body.GetProperty("fallbacks").GetString());
        Assert.Contains("no flow for 12 s", body.GetProperty("messages").ToString());
    }

    private static async Task<(string Path, string Beta, JsonElement Body)> ServeAsync(
        HttpListener listener)
    {
        var context = await listener.GetContextAsync();
        using var reader = new StreamReader(context.Request.InputStream);
        var body = JsonDocument.Parse(await reader.ReadToEndAsync()).RootElement;
        var answer = Encoding.UTF8.GetBytes("""
            {"id":"msg_test","type":"message","role":"assistant",
             "model":"claude-opus-5-5","content":[{"type":"text","text":"Draft text"}],
             "stop_reason":"end_turn","stop_sequence":null,
             "usage":{"input_tokens":1,"output_tokens":1}}
            """);
        context.Response.ContentType = "application/json";
        await context.Response.OutputStream.WriteAsync(answer);
        context.Response.Close();
        return (context.Request.Url!.AbsolutePath,
            context.Request.Headers["anthropic-beta"] ?? "", body);
    }

    private static int FreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }
}
