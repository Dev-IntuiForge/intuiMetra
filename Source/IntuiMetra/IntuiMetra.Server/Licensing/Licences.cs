namespace IntuiMetra.Server.Licensing;

/// <summary>The two IntuiMetra licences (§8.1, M32): one SOLO product, IntuiMetra, with a
/// <c>User</c> option (viewer seats) and a <c>Central User</c> option (Central seats).</summary>
public enum Product { Viewer, Central }

public enum LicenceState
{
    /// <summary>Not looked at yet (the server has just started).</summary>
    NotChecked,
    /// <summary>No licence has been applied for this product.</summary>
    NotApplied,
    Valid,
    /// <summary>Valid, but the Licence Server warns it expires soon.</summary>
    Expiring,
    /// <summary>The Licence Server refused it: expired or not found.</summary>
    Invalid,
    /// <summary>The Licence Server can't be reached; the last good result counts for the grace period.</summary>
    Unreachable,
}

/// <summary>A product's licence as last checked.</summary>
public sealed record LicenceStatus(Product Product, LicenceState State, string? LicenceId, string Message,
    int? Quantity, int? InUse, bool Floating, DateTime? ExpiresLocal, DateTime CheckedLocal, DateTime? LastValidLocal)
{
    public string ProductName => Product == Product.Viewer ? "IntuiMetra" : "IntuiMetra Central";
    public string Option => Product == Product.Viewer ? "User" : "Central User";

    /// <summary>Usable now: valid, expiring, or unreachable within the grace period.</summary>
    public bool Usable(TimeSpan grace) => State is LicenceState.Valid or LicenceState.Expiring
        || (State == LicenceState.Unreachable && LastValidLocal is { } v && DateTime.Now - v < grace);

    public static string ProviderType(Product p) => p == Product.Viewer ? "Viewer" : "Central";

    /// <summary>Which product a licence is, from its SOLO product and option names.</summary>
    public static Product? FromSolo(string productName, string optionName) =>
        !string.Equals(productName?.Trim(), "IntuiMetra", StringComparison.OrdinalIgnoreCase) ? null
        : string.Equals(optionName?.Trim(), "Central User", StringComparison.OrdinalIgnoreCase) ? Product.Central
        : string.Equals(optionName?.Trim(), "User", StringComparison.OrdinalIgnoreCase) ? Product.Viewer
        : null;
}

/// <summary>Licensing settings (IntuiMetra:Licensing).</summary>
public sealed record LicensingOptions(bool Enforce, TimeSpan Grace)
{
    public static LicensingOptions From(IConfiguration c) => new(
        string.Equals(c["IntuiMetra:Licensing:Mode"], "Enforce", StringComparison.OrdinalIgnoreCase),
        TimeSpan.FromHours(c.GetValue("IntuiMetra:Licensing:GraceHours", 24)));
}
