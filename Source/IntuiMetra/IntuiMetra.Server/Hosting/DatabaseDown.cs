using Npgsql;

namespace IntuiMetra.Server.Hosting;

/// <summary>
/// While PostgreSQL can't be reached (it may start after the server when the PC does), a page says so and
/// tries again by itself, and an API call answers 503 rather than a bare error.
/// </summary>
public static class DatabaseDown
{
    private static string? _connection;

    /// <summary>Can't connect, or it's starting up or shutting down; not a fault in a query, nor a slow one.</summary>
    public static bool Is(Exception? ex) => ex switch
    {
        PostgresException p => p.SqlState is "57P03" or "57P01" or "57P02",
        NpgsqlException n => n.InnerException is System.Net.Sockets.SocketException or IOException || (n.InnerException is TimeoutException && !Answers()),
        _ => ex?.InnerException is { } inner && Is(inner),
    };

    // Npgsql reports a query that took too long as it does a connection that did: see whether it answers.
    private static bool Answers()
    {
        if (_connection is null) return false;
        try
        {
            using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_connection) { Timeout = 3, Pooling = false }.ConnectionString);
            c.Open();
            return true;
        }
        catch (NpgsqlException) { return false; }
    }

    public static void Use(WebApplication app)
    {
        _connection = app.Services.GetRequiredService<ServerSettings>().MetadataConnection;
        app.Use(Handle);

        async Task Handle(HttpContext http, RequestDelegate next)
        {
            try { await next(http); }
            catch (Exception ex) when (Is(ex) && !http.Response.HasStarted)
            {
                app.Logger.LogWarning("The database can't be reached: {Path}: {Reason}", http.Request.Path, ex.Message);
                http.Response.Clear();
                http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                http.Response.Headers.RetryAfter = "10";
                if (http.Request.Headers.Accept.ToString().Contains("text/html"))
                {
                    http.Response.ContentType = "text/html; charset=utf-8";
                    await http.Response.WriteAsync("""
                        <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta http-equiv="refresh" content="10"><title>IntuiMetra</title>
                        <style>body{margin:0;min-height:100vh;display:grid;place-content:center;text-align:center;padding:16px;background:#12294a;color:#fff;font:16px/1.5 'Segoe UI',sans-serif}h1{font-size:22px;margin:0 0 8px}p{margin:0;color:#c9d6e8}</style></head>
                        <body><main><h1>Waiting for the database</h1><p>IntuiMetra can’t reach it yet. This page tries again every 10 seconds.</p></main></body></html>
                        """);
                }
                else await http.Response.WriteAsJsonAsync(new { error = "IntuiMetra can’t reach its database. Try again shortly." });
            }
        }
    }
}
