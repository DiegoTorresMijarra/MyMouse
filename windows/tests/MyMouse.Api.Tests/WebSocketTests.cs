using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;

namespace MyMouse.Api.Tests;

/// <summary>El WebSocket de los servicios de plugins (docs/spec-v8-plugins-aiverse.md §2.3): la subida y lo que rechaza.</summary>
public sealed class WebSocketTests
{
    private static string Head(params string[] headers) =>
        "GET / HTTP/1.1\r\n" + string.Join("\r\n", headers);

    private static readonly string[] Good =
    [
        "Host: 127.0.0.1:4000", "Upgrade: websocket", "Connection: keep-alive, Upgrade", "Sec-WebSocket-Version: 13",
        "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==",
    ];

    [Fact]
    public void The_accept_key_is_the_one_of_the_RFC() =>
        Assert.Equal("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", ApiWebSocketServer.AcceptKey("dGhlIHNhbXBsZSBub25jZQ=="));

    [Fact]
    public void A_good_request_is_accepted()
    {
        var (status, _, key) = ApiWebSocketServer.CheckRequest(Head(Good), 4000);
        Assert.Equal(101, status);
        Assert.Equal("dGhlIHNhbXBsZSBub25jZQ==", key);
        Assert.Equal(101, ApiWebSocketServer.CheckRequest(Head([.. Good.Skip(1), "Host: localhost:4000"]), 4000).Status);
    }

    [Fact]
    public void A_browser_is_rejected_by_its_Origin() =>
        Assert.Equal(403, ApiWebSocketServer.CheckRequest(Head([.. Good, "Origin: http://example.com"]), 4000).Status);

    [Theory]
    [InlineData("Host: evil.example:4000")]
    [InlineData("Host: 127.0.0.1:4001")]
    public void Another_host_is_rejected_against_DNS_rebinding(string host) =>
        Assert.Equal(403, ApiWebSocketServer.CheckRequest(Head([.. Good.Skip(1), host]), 4000).Status);

    [Fact]
    public void Without_host_or_upgrade_it_is_not_a_websocket()
    {
        Assert.Equal(403, ApiWebSocketServer.CheckRequest(Head([.. Good.Skip(1)]), 4000).Status);
        Assert.Equal(400, ApiWebSocketServer.CheckRequest(Head([.. Good.Where(h => !h.StartsWith("Upgrade"))]), 4000).Status);
        Assert.Equal(426, ApiWebSocketServer.CheckRequest(Head([.. Good.Where(h => !h.StartsWith("Sec-WebSocket-Version")), "Sec-WebSocket-Version: 8"]), 4000).Status);
        Assert.Equal(400, ApiWebSocketServer.CheckRequest("POST / HTTP/1.1\r\n" + string.Join("\r\n", Good), 4000).Status);
    }

    [Fact]
    public async Task A_request_with_Origin_gets_403_from_the_server()
    {
        var (server, cts, task) = Start();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", server.Port);
        var stream = tcp.GetStream();
        var request = $"GET / HTTP/1.1\r\nHost: 127.0.0.1:{server.Port}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
            + "Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nOrigin: https://example.com\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        var buffer = new byte[256];
        var read = await stream.ReadAsync(buffer);
        Assert.StartsWith("HTTP/1.1 403", Encoding.ASCII.GetString(buffer, 0, read));
        await cts.CancelAsync();
        await task;
    }

    [Fact]
    public async Task Before_initialize_nothing_else_works()
    {
        var (server, cts, task) = Start();
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}/"), CancellationToken.None);
        await using var channel = new WebSocketChannel(socket);
        await channel.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"ping"}""");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Contains("not_initialized", await channel.ReceiveAsync(timeout.Token));
        await cts.CancelAsync();
        await task;
    }

    [Fact]
    public async Task A_binary_frame_closes_the_connection()
    {
        var (server, cts, task) = Start();
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}/"), CancellationToken.None);
        await socket.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, true, CancellationToken.None);
        var buffer = new byte[64];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        Assert.Equal(WebSocketCloseStatus.InvalidMessageType, result.CloseStatus);
        await cts.CancelAsync();
        await task;
    }

    private static (ApiWebSocketServer Server, CancellationTokenSource Cts, Task Task) Start()
    {
        var host = new ApiHost(new FixtureBackend(new System.Text.Json.Nodes.JsonObject()), new ApiEventHub(), new ApiTokens(), new AppApprovals(null),
            new FakeApprover(new FixtureBackend(new System.Text.Json.Nodes.JsonObject()), false));
        var server = new ApiWebSocketServer(host);
        server.Start();
        var cts = new CancellationTokenSource();
        return (server, cts, Task.Run(() => server.RunAsync(cts.Token)));
    }
}
