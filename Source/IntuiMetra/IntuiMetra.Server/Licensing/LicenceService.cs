using System.Collections.Concurrent;

namespace IntuiMetra.Server.Licensing;

/// <summary>
/// IntuiMetra's connection to the Licence Server (§8, M44). Every few minutes it checks the two
/// licences (validate: no seat) and keeps their status for the status bar's key icon, About and
/// the automation schedule. It holds the seats: a viewer (browser) or Central asks for one when it
/// opens and keeps it with a light heartbeat; the server keeps each seat alive at the Licence
/// Server and releases the ones whose page has gone quiet.
/// <para>Seat holders (ClientID) until sign-in exists: a viewer is its device token (a cookie),
/// Central is <c>Central:{Windows user}</c>, which Central tells the page. Both can be faked by
/// someone determined; sign-in and the admin port (M41) close that.</para>
/// </summary>
public sealed class LicenceService(LicenceServerClient ls, LicensingOptions options, ILogger<LicenceService> log) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);
    /// <summary>A page that hasn't sent a seat heartbeat for this long has closed.</summary>
    public static readonly TimeSpan SeatQuiet = TimeSpan.FromMinutes(3);
    /// <summary>How often the page sends its seat heartbeat.</summary>
    public static readonly TimeSpan PageBeat = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<Product, LicenceStatus> _status = new();
    private readonly ConcurrentDictionary<string, Seat> _seats = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _checking = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0);

    private sealed class Seat(Product product, string clientId, string licenceId, string device)
    {
        public string Device { get; } = device;
        public Product Product { get; } = product;
        public string ClientId { get; } = clientId;
        public string LicenceId { get; } = licenceId;
        public DateTime PageSeen { get; set; } = DateTime.Now;
        public DateTime ServerBeat { get; set; } = DateTime.Now;
        public int Interval { get; set; } = 300;
    }

    public sealed record SeatResult(bool Granted, bool Allowed, string Message, LicenceStatus Status);

    public LicensingOptions Options => options;

    public LicenceStatus Status(Product p) => _status.TryGetValue(p, out var s) ? s
        : new(p, LicenceState.NotChecked, null, "Not checked yet", null, null, false, null, DateTime.Now, null);

    public bool Usable(Product p) => Status(p).Usable(options.Grace);

    /// <summary>Straight after a start: it matters, and hasn't been checked.</summary>
    public bool Unknown(Product p) => options.Enforce && Status(p).State == LicenceState.NotChecked;

    /// <summary>Whether this product may be used: always in Report mode (the spike's default).</summary>
    public bool Allowed(Product p) => !options.Enforce || Usable(p);

    /// <summary>Whether a page on this device holds a seat (Enforce mode lets only those read dashboards).</summary>
    public bool DeviceHoldsSeat(string? device) => device is { Length: > 0 } && _seats.Values.Any(s => s.Device == device);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var lastCheck = DateTime.MinValue;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (DateTime.Now - lastCheck >= CheckEvery) { await CheckAsync(stop); lastCheck = DateTime.Now; }
                await KeepSeatsAsync(stop);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogWarning(ex, "Licence check failed"); }
            try { await _wake.WaitAsync(TimeSpan.FromSeconds(30), stop); } catch (OperationCanceledException) { break; }
        }
        // Closing down: give the seats back.
        foreach (var s in _seats.Values) await ls.ReleaseAsync(s.LicenceId, s.ClientId, CancellationToken.None);
    }

    /// <summary>Checks both licences now (after Apply licence, or when About opens on a stale status).</summary>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        await _checking.WaitAsync(ct);
        try
        {
            foreach (var p in new[] { Product.Viewer, Product.Central })
            {
                var before = Status(p);
                var now = await CheckOneAsync(p, before, ct);
                _status[p] = now;
                if (now.State != before.State)
                {
                    if (now.State is LicenceState.Valid) log.LogInformation("Event: {Product} licence {Id} is valid ({Message})", now.ProductName, now.LicenceId, now.Message);
                    else if (before.State != LicenceState.NotChecked || now.State != LicenceState.NotApplied)
                        log.LogWarning("Alert: {Product} licence is {State}: {Message}", now.ProductName, now.State, now.Message);
                }
            }
        }
        finally { _checking.Release(); }
    }

    private async Task<LicenceStatus> CheckOneAsync(Product p, LicenceStatus before, CancellationToken ct)
    {
        var now = DateTime.Now;
        var (reachable, id) = await ls.AllocatedAsync(LicenceStatus.ProviderType(p), ct);
        if (!reachable)
            return before with { State = LicenceState.Unreachable, Message = $"The Licence Server at {ls.App.GetLeftPart(UriPartial.Authority)} can't be reached", CheckedLocal = now };
        if (id is null)
            return new(p, LicenceState.NotApplied, null, $"No {(p == Product.Viewer ? "IntuiMetra User" : "IntuiMetra Central User")} licence has been applied", null, null, false, null, now, null);

        var r = await ls.ValidateAsync(id, ct);
        if (!r.Reachable)
            return before with { State = LicenceState.Unreachable, LicenceId = id, Message = r.Message, CheckedLocal = now };
        if (!r.Success || r.Document is not { } doc)
            return new(p, LicenceState.Invalid, id, r.Message, null, null, false, null, now, null);

        var seats = await ls.SeatsInUseAsync(id, ct);
        var custom = doc.PP5Json?.CustomParameters ?? new();
        var floating = custom.TryGetValue("LicenceType", out var lt) && lt.Equals("Floating", StringComparison.OrdinalIgnoreCase);
        DateTime? expires = doc.ExpiryState is "None" or "" ? null : doc.LicenseExpiryLocal.DateTime;
        return new(p, doc.ExpiryWarning ? LicenceState.Expiring : LicenceState.Valid, id,
            doc.ExpiryWarning ? doc.ExpiryMessage ?? "Expires soon" : "Licence valid",
            seats?.Quantity ?? doc.PP5Json?.QuantityOrdered, seats?.InUse, floating, expires, now, now);
    }

    /// <summary>
    /// A page asks for (or keeps) its seat. Granted: the page holds a seat. Allowed: the page may
    /// be used (in Report mode always; in Enforce mode only with a seat). While the Licence Server
    /// can't be reached, seats already held are kept (the grace period) but no new ones are given.
    /// </summary>
    public async Task<SeatResult> SeatAsync(Product p, string clientId, string device, CancellationToken ct = default)
    {
        var key = Key(p, clientId);
        var status = Status(p);
        if (status.State == LicenceState.NotChecked) { await CheckAsync(ct); status = Status(p); }

        if (_seats.TryGetValue(key, out var held))
        {
            held.PageSeen = DateTime.Now;
            return new(true, true, "Seat held", status);
        }
        if (status.LicenceId is null || status.State is LicenceState.NotApplied or LicenceState.Invalid)
            return new(false, !options.Enforce, status.Message, status);

        var r = await ls.AcquireAsync(status.LicenceId, clientId, ct);
        if (r.Success && r.Document is { } doc)
        {
            _seats[key] = new Seat(p, clientId, status.LicenceId, device) { Interval = doc.HeartbeatIntervalSeconds > 0 ? doc.HeartbeatIntervalSeconds : 300 };
            log.LogInformation("Seat: {Product} seat for {Client} granted", status.ProductName, clientId);
            await RecountAsync(p, ct);
            return new(true, true, "Seat granted", Status(p));
        }
        if (!r.Reachable)
            return new(false, !options.Enforce, r.Message, status);
        log.LogWarning("Seat: {Product} seat for {Client} refused: {Message}", status.ProductName, clientId, r.Message);
        return new(false, !options.Enforce, r.Message, status);
    }

    /// <summary>The page is closing: give its seat back now rather than after the quiet time.</summary>
    public async Task ReleaseAsync(Product p, string clientId, CancellationToken ct = default)
    {
        if (_seats.TryRemove(Key(p, clientId), out var s))
        {
            await ls.ReleaseAsync(s.LicenceId, s.ClientId, ct);
            log.LogInformation("Seat: {Product} seat for {Client} released", Status(p).ProductName, clientId);
            await RecountAsync(p, ct);
        }
    }

    /// <summary>Heartbeats seats whose page is still open; releases the quiet ones.</summary>
    private async Task KeepSeatsAsync(CancellationToken ct)
    {
        var now = DateTime.Now;
        foreach (var (key, s) in _seats)
        {
            // Every tab on a device shares the seat; it goes once all of them have gone quiet.
            if (now - s.PageSeen > SeatQuiet)
            {
                await ReleaseAsync(s.Product, s.ClientId, ct);
                continue;
            }
            // Beat at half the Licence Server's interval so one slow call never costs the seat.
            if (now - s.ServerBeat < TimeSpan.FromSeconds(s.Interval / 2.0)) continue;
            var r = await ls.HeartbeatAsync(s.LicenceId, s.ClientId, ct);
            if (r.Success) s.ServerBeat = now;
            else if (!r.Reachable && Status(s.Product).LastValidLocal is { } v && now - v > options.Grace)
            {
                _seats.TryRemove(key, out _);   // the grace period is over
                log.LogWarning("Seat: {Client}'s seat ended: the Licence Server has been unreachable longer than the grace period", s.ClientId);
            }
            else if (r.Reachable)
            {
                // The Licence Server dropped it (revoked, expired): forget it; the page asks again.
                _seats.TryRemove(key, out _);
                log.LogWarning("Seat: {Client}'s seat was dropped by the Licence Server: {Message}", s.ClientId, r.Message);
            }
        }
    }

    private async Task RecountAsync(Product p, CancellationToken ct)
    {
        var st = Status(p);
        if (st.LicenceId is null) return;
        if (await ls.SeatsInUseAsync(st.LicenceId, ct) is { } seats)
            _status[p] = st with { Quantity = seats.Quantity, InUse = seats.InUse };
    }

    /// <summary>
    /// Apply licence (Central only): activates the licence in the Licence Server (it stores the
    /// activation password; IntuiMetra never does), works out from SOLO which IntuiMetra licence
    /// it is, and records it for that product. Needs the Licence Server's admin key, which it
    /// gives only to its own PC.
    /// </summary>
    public async Task<(bool Ok, string Message, Product? Product)> ApplyAsync(string licenceId, string password, CancellationToken ct = default)
    {
        licenceId = licenceId.Trim();
        if (licenceId.Length == 0 || password.Length == 0) return (false, "Enter the licence ID and its activation password.", null);

        var act = await ls.ActivateAsync(licenceId, password, ct);
        if (!act.Success) return (false, act.Message, null);

        var v = await ls.ValidateAsync(licenceId, ct);
        if (!v.Success || v.Document is not { } doc) return (false, $"Activated, but the Licence Server won't validate it: {v.Message}", null);
        if (LicenceStatus.FromSolo(doc.ProductName, doc.ProductOptionName) is not { } p)
            return (false, $"Licence {licenceId} is {doc.ProductName} {doc.ProductOptionName}, not an IntuiMetra User or Central User licence.", null);

        var alloc = await ls.AllocateAsync(LicenceStatus.ProviderType(p), licenceId, ct);
        if (!alloc.Success) return (false, $"Activated, but couldn't record it for {p}: {alloc.Message}", p);

        log.LogInformation("Event: licence {Id} applied as {Product} ({Option})", licenceId, p, doc.ProductOptionName);
        await CheckAsync(ct);
        _wake.Release();
        return (true, $"Licence {licenceId} applied: {doc.ProductName} {doc.ProductOptionName}.", p);
    }

    private static string Key(Product p, string clientId) => $"{p}|{clientId}";
}
