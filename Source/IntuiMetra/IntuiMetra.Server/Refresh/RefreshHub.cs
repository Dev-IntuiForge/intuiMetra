using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace IntuiMetra.Server.Refresh;

/// <summary>
/// Open viewers listening for data changes, one server-sent-events stream per browser (M36).
/// Each message names the Custom Views whose data changed; a viewer acts only on the view it
/// shows, and only if that view is set to refresh when its data changes.
/// </summary>
public sealed class RefreshHub(ILogger<RefreshHub> log)
{
    private readonly ConcurrentDictionary<Guid, Channel<string>> _clients = new();

    public int Count => _clients.Count;

    public void Publish(IReadOnlyList<string> views, DateTime asAt)
    {
        var json = JsonSerializer.Serialize(new { views, asAt = asAt.ToString("yyyy-MM-ddTHH:mm:ss") });
        foreach (var c in _clients.Values) c.Writer.TryWrite(json);
        log.LogInformation("Data changed for {Views}; told {Count} viewer(s)", string.Join(", ", views), _clients.Count);
    }

    public static void Map(WebApplication app) => app.MapGet("/api/events", async (HttpContext ctx, RefreshHub hub, IHostApplicationLifetime server) =>
    {
        ctx.Response.Headers.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        // The stream never ends by itself: open viewers would hold up the server's stop for 30 seconds. They try again every 5.
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, server.ApplicationStopping);
        var end = ending.Token;
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(50) { FullMode = BoundedChannelFullMode.DropOldest });
        hub._clients[id] = channel;
        try
        {
            await ctx.Response.WriteAsync("retry: 5000\n\n", end);
            await ctx.Response.Body.FlushAsync(end);
            while (!end.IsCancellationRequested)
            {
                // A comment every 25 s keeps proxies from closing a quiet stream.
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(end);
                wait.CancelAfter(TimeSpan.FromSeconds(25));
                string text;
                try { text = await channel.Reader.ReadAsync(wait.Token); }
                catch (OperationCanceledException) when (!end.IsCancellationRequested)
                {
                    await ctx.Response.WriteAsync(": keep-alive\n\n", end);
                    await ctx.Response.Body.FlushAsync(end);
                    continue;
                }
                await ctx.Response.WriteAsync($"event: changed\ndata: {text}\n\n", end);
                await ctx.Response.Body.FlushAsync(end);
            }
        }
        catch (OperationCanceledException) { }
        finally { hub._clients.TryRemove(id, out _); }
    });
}
