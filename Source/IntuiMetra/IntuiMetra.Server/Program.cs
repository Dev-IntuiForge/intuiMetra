// IntuiMetra Server — spike (design note M2–M4, M33).
// One Kestrel process, two ports (M41, §7.2): the main port serves the viewer to browsers; the
// admin port serves IntuiMetra Central and the automation runner (designer, Explore, management
// API), behind a client certificate and the admin key. Both dashboard endpoints use the same
// backend: Custom View storage in metra.custom_view and the single `IntuiMetra` connection.
// Licences come from the Licence Server (M44).
using DevExpress.AspNetCore;
using DevExpress.DashboardAspNetCore;
using IntuiMetra.Server;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Storage;

var options = new WebApplicationOptions { Args = args };
#if DEBUG
// A development build started by double-clicking has no environment and runs in its build folder: it
// would trust the installer's CA rather than this PC's (Central refused) and have no wwwroot.
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")))
    Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
if (!Directory.Exists("wwwroot"))
{
    var project = new DirectoryInfo(AppContext.BaseDirectory);
    while (project is not null && !File.Exists(Path.Combine(project.FullName, "IntuiMetra.Server.csproj"))) project = project.Parent;
    if (project is not null) options = new WebApplicationOptions { Args = args, ContentRootPath = project.FullName };
}
#endif
var builder = WebApplication.CreateBuilder(options);

// HTTPS only, on the IntuiForge certificate (§7.1). No HTTP listener, no IIS.
var port     = builder.Configuration.GetValue("IntuiMetra:Port", 7055);
var certPath = builder.Configuration["IntuiMetra:CertPath"] ?? ServerCertificate.DefaultCertPath;
var keyPath  = builder.Configuration["IntuiMetra:KeyPath"]  ?? ServerCertificate.DefaultKeyPath;
var cert     = ServerCertificate.Load(certPath, keyPath);
// The admin port needs a client certificate issued for IntuiMetra Central (M41).
using var startupLog = LoggerFactory.Create(b => b.AddConsole());
var adminPort = new IntuiMetra.Server.Auth.AdminPort(builder.Configuration, startupLog.CreateLogger("IntuiMetra.Server.Auth.AdminPort"));
builder.Services.AddSingleton(adminPort);
builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenAnyIP(port, l => l.UseHttps(cert));
    k.ListenAnyIP(adminPort.Port, l => l.UseHttps(new Microsoft.AspNetCore.Server.Kestrel.Https.HttpsConnectionAdapterOptions
    {
        ServerCertificate = cert,
        ClientCertificateMode = Microsoft.AspNetCore.Server.Kestrel.Https.ClientCertificateMode.RequireCertificate,
        CheckCertificateRevocation = false,
        ClientCertificateValidation = (c, _, _) => adminPort.Validate(c),
    }));
});

builder.Services.AddDevExpressControls();
builder.Services.AddControllersWithViews();
// The viewer shell answers both / and /view/{code} (M33: a stable URL per Custom View).
builder.Services.AddRazorPages(o => o.Conventions.AddPageRoute("/Index", "view/{code}"));

builder.Services.AddSingleton<ServerSettings>(sp => ServerSettings.From(builder.Configuration));
builder.Services.AddSingleton<CustomViewStore>();
// Appearance (M38): themes found in wwwroot/lib, the site's theme and custom CSS.
builder.Services.AddSingleton<IntuiMetra.Server.Appearance.ThemeCatalog>();
builder.Services.AddSingleton<IntuiMetra.Server.Appearance.AppearanceStore>();
// Automatic refresh (M36): data versions in the cache key, change notifications, viewer events.
builder.Services.AddSingleton<IntuiMetra.Server.Refresh.DataVersions>();
builder.Services.AddSingleton<IntuiMetra.Server.Refresh.RefreshHub>();
builder.Services.AddHostedService<IntuiMetra.Server.Refresh.DataChangeListener>();
// Automation (M40): jobs, runners and runs; the watch records missed runs and offline runners.
builder.Services.AddSingleton<IntuiMetra.Server.Automation.AutomationStore>();
builder.Services.AddHostedService<IntuiMetra.Server.Automation.AutomationWatch>();
// Licences (M44): the Licence Server connection, the two licences' status and the seats.
builder.Services.AddSingleton(IntuiMetra.Server.Licensing.LicensingOptions.From(builder.Configuration));
builder.Services.AddSingleton<IntuiMetra.Server.Licensing.LicenceServerClient>();
builder.Services.AddSingleton<IntuiMetra.Server.Licensing.LicenceService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<IntuiMetra.Server.Licensing.LicenceService>());
// Sign-in (M45): the IntuiMetra cookie; the public PC session needs none.
builder.Services.AddSingleton<IntuiMetra.Server.Auth.UserStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Auth.UserAdmin>();
// Explore (M48): SQL run read-only, Explore Custom Views, and the site's report.ud_* views.
builder.Services.AddSingleton<IntuiMetra.Server.Explore.ExploreService>();
// The field picker (M54): canned queries, their fields and default captions.
builder.Services.AddSingleton<IntuiMetra.Server.Picker.PickerService>();
builder.Services.AddSingleton<IntuiMetra.Server.Packages.PackageService>();
builder.Services.AddSingleton<IntuiMetra.Server.Scope.ScopeService>();
builder.Services.AddSingleton<IntuiMetra.Server.Auth.SessionStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Dashboards.DashboardDataCheck>();
builder.Services.AddHostedService<IntuiMetra.Server.Packages.PackageDropFolder>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddAuthentication(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "im_auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.ExpireTimeSpan = TimeSpan.FromHours(12);
        o.SlidingExpiration = true;
        o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    });
builder.Services.AddScoped<DesignerConfigurator>();
builder.Services.AddScoped<ViewerConfigurator>();

// DevExpress may not read local files or web addresses as data (no Excel, JSON or
// file-based sources): dashboards get data only through the IntuiMetra connection.
DevExpress.Security.Resources.AccessSettings.DataResources.TrySetRules(
    DevExpress.Security.Resources.DirectoryAccessRule.Deny(),
    DevExpress.Security.Resources.UrlAccessRule.Deny());

// The date condition Add element puts in its queries (M59).
InPeriodFunction.Register();

var app = builder.Build();

app.UseAuthentication();
// Main port: the viewer only. Admin port: the admin key on every request; Central's pages need a
// signed-in designer (M41, M9, M48). Before static files, so the admin port serves nothing without the key.
IntuiMetra.Server.Auth.PortGate.Use(app);
app.UseDevExpressControls();
app.UseStaticFiles();
app.UseRouting();
IntuiMetra.Server.Auth.SessionApi.Map(app);
IntuiMetra.Server.Auth.UserAdminApi.Map(app);
IntuiMetra.Server.Explore.ExploreApi.Map(app);
IntuiMetra.Server.Picker.PickerApi.Map(app);
IntuiMetra.Server.Packages.PackageApi.Map(app);
IntuiMetra.Server.Licensing.LicenceApi.Map(app);

// Designer endpoint (Central, on the admin port only, §7.2).
app.MapDashboardRoute("api/designer", "DesignerDashboard");
// Viewer endpoint (browsers): restricted controller, read-only storage.
app.MapDashboardRoute("api/viewer", "ViewerDashboard");

app.MapRazorPages();
app.MapControllers();
ManagementApi.Map(app);
IntuiMetra.Server.Refresh.RefreshHub.Map(app);
IntuiMetra.Server.Appearance.AppearanceApi.Map(app);
AboutApi.Map(app);
DateRanges.Map(app);
IntuiMetra.Server.Automation.AutomationApi.Map(app);

app.Run();
