using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using PollSurvey.Api.Contracts.Polls;
using Xunit;

namespace PollSurvey.IntegrationTests;

internal static class PollSignalRTestClient
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public static (HubConnection Connection, ChannelReader<JsonElement> Updates) Listen(PollApiFactory factory,
        string? origin = null, Func<CancellationToken, Task>? beforeSocketConnect = null,
        Action<WebSocket>? afterSocketConnect = null, string hubPath = "/hubs/polls", string? cookieHeader = null)
    {
        origin ??= PollApiFactory.Origin;
        var updates = Channel.CreateUnbounded<JsonElement>();
        var connection = new HubConnectionBuilder()
            .WithUrl($"{PollApiFactory.Origin}{hubPath}", HttpTransportType.WebSockets, options =>
            {
                options.Headers.Add("Origin", origin);
                if (!string.IsNullOrWhiteSpace(cookieHeader))
                {
                    options.Headers.Add("Cookie", cookieHeader);
                }
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.WebSocketFactory = async (context, token) =>
                {
                    if (beforeSocketConnect is not null)
                    {
                        await beforeSocketConnect(token);
                    }

                    // Uses the WebSocket protocol over TestServer's in-memory transport.
                    var client = factory.Server.CreateWebSocketClient();
                    client.ConfigureRequest = request =>
                    {
                        request.Headers.Origin = origin;
                        if (!string.IsNullOrWhiteSpace(cookieHeader))
                        {
                            request.Headers.Add("Cookie", cookieHeader);
                        }
                    };
                    var socket = await client.ConnectAsync(context.Uri, token);
                    afterSocketConnect?.Invoke(socket);
                    return socket;
                };
            })
            .WithAutomaticReconnect([TimeSpan.Zero])
            .Build();
        connection.On<JsonElement>("ResultsUpdated", update => updates.Writer.TryWrite(update));
        return (connection, updates.Reader);
    }

    public static async Task StartAndJoinAsync(HubConnection hub, string code)
    {
        await hub.StartAsync(CancellationToken);
        await hub.InvokeAsync("JoinPoll", code, CancellationToken);
    }

    public static Task<JsonElement> NextUpdateAsync(ChannelReader<JsonElement> updates) =>
        updates.ReadAsync(CancellationToken).AsTask().WaitAsync(Timeout, CancellationToken);

    public static async Task AssertNoUpdateAsync(ChannelReader<JsonElement> updates)
    {
        using var noUpdateWindow = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
        noUpdateWindow.CancelAfter(TimeSpan.FromMilliseconds(350));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => updates.ReadAsync(noUpdateWindow.Token).AsTask());
        CancellationToken.ThrowIfCancellationRequested();
    }

    public static PollResultsResponse ReadSnapshot(JsonElement update) =>
        Assert.IsType<PollResultsResponse>(update.Deserialize<PollResultsResponse>(JsonOptions));
}
