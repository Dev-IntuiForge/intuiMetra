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

    public static void Map(WebApplication app) => app.MapGet("/api/events", async (HttpContext ctx, RefreshHub hub) =>
    {
        ctx.Response.Headers.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(50) { FullMode = BoundedChannelFullMode.DropOldest });
        hub._clients[id] = channel;
        try
        {
            await ctx.Response.WriteAsync("retry: 5000\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            while (!ctx.RequestAborted.IsCancellationRequested)
            {
                // A comment every 25 s keeps proxies from closing a quiet stream.
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
                wait.CancelAfter(TimeSpan.FromSeconds(25));
                string text;
                try { text = await channel.Reader.ReadAsync(wait.Token); }
                catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
                {
                    await ctx.Response.WriteAsync(": keep-alive\n\n", ctx.RequestAborted);
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                    continue;
                }
                await ctx.Response.WriteAsync($"event: changed\ndata: {text}\n\n", ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            }
        }
        catch (OperationCanceledException) { }
        finally { hub._clients.TryRemove(id, out _); }
    });
}
