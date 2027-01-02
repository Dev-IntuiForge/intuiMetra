// IntuiMetra Server — spike (design note M2–M4, M33).
// One Kestrel process, two ports (M41, §7.2): the main port serves the viewer to browsers; the
// admin port serves IntuiMetra Central and the automation tray app (designer, Explore, management
// API), behind a client certificate and the admin key. Both dashboard endpoints use the same
// backend: Custom View storage in metra.custom_view and the single `IntuiMetra` connection.
// Licences come from the Licence Server (M44).
// It runs as a Windows service (M61, §7.4), so it starts with the PC and needs nobody signed in.
using DevExpress.AspNetCore;
using DevExpress.DashboardAspNetCore;
using IntuiMetra.Server;
using IntuiMetra.Server.Dashboards;
using IntuiMetra.Server.Hosting;
using IntuiMetra.Server.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Hosting.WindowsServices;

// Installed, its files are beside the program, wherever it's started from (a service starts in System32).
var isService = WindowsServiceHelpers.IsWindowsService();
var installed = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"));
var options = new WebApplicationOptions { Args = args, ContentRootPath = isService || installed ? AppContext.BaseDirectory : null };
#if DEBUG
// A development build started by double-clicking has no environment and runs in its build folder: it
// would trust the installer's CA rather than this PC's (Central refused) and have no wwwroot.
if (!isService && !installed && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")))
    Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
if (!isService && !installed && !Directory.Exists("wwwroot"))
{
    var project = new DirectoryInfo(AppContext.BaseDirectory);
    while (project is not null && !File.Exists(Path.Combine(project.FullName, "IntuiMetra.Server.csproj"))) project = project.Parent;
    if (project is not null) options = new WebApplicationOptions { Args = args, ContentRootPath = project.FullName };
}
#endif
// A service has no console: its log is a file, including why it couldn't start.
var fileLog = isService ? new FileLog(LocalFiles.LogFolder) : null;
AppDomain.CurrentDomain.UnhandledException += (_, e) => fileLog?.Write(LogLevel.Critical, "Program", "IntuiMetra Server stopped", e.ExceptionObject as Exception);

var builder = WebApplication.CreateBuilder(options);
if (builder.Configuration["IntuiMetra:LogFolder"] is { } logFolder) fileLog = new FileLog(Environment.ExpandEnvironmentVariables(logFolder));
if (fileLog is not null) builder.Logging.AddProvider(fileLog);
builder.Services.AddWindowsService(o => o.ServiceName = "IntuiMetra");

// This PC's settings (ports, database host, folders), which an update doesn't replace as it does
// appsettings.json. Environment variables and the command line still win.
if (!builder.Environment.IsDevelopment())
{
    var sources = ((IConfigurationBuilder)builder.Configuration).Sources;
    var before = sources.OfType<EnvironmentVariablesConfigurationSource>().LastOrDefault(s => string.IsNullOrEmpty(s.Prefix));
    var file = new JsonConfigurationSource { Path = LocalFiles.Folder + @"\server.json", Optional = true };
    file.ResolveFileProvider();
    sources.Insert(before is null ? sources.Count : sources.IndexOf(before), file);
}

if (args.Contains(DatabasePasswords.SaveCommand)) return DatabasePasswords.Save(ServerSettings.From(builder.Configuration), builder.Configuration);


// HTTPS only, on the IntuiForge certificate (§7.1). No HTTP listener, no IIS.
var port     = builder.Configuration.GetValue("IntuiMetra:Port", 7055);
var certPath = builder.Configuration["IntuiMetra:CertPath"] ?? ServerCertificate.DefaultCertPath;
var keyPath  = builder.Configuration["IntuiMetra:KeyPath"]  ?? ServerCertificate.DefaultKeyPath;
var cert     = ServerCertificate.Load(certPath, keyPath);
// The admin port needs a client certificate issued for IntuiMetra Central (M41).
using var startupLog = LoggerFactory.Create(b => { b.AddConsole(); if (fileLog is not null) b.AddProvider(fileLog); });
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

builder.Services.AddSingleton<ServerSettings>(DatabasePasswords.Apply(ServerSettings.From(builder.Configuration), builder.Configuration, startupLog.CreateLogger("IntuiMetra.Server.Hosting.DatabasePasswords")));
builder.Services.AddSingleton<CustomViewStore>();
builder.Services.AddSingleton<Captions>();
builder.Services.AddSingleton<IntuiMetra.Server.Translations.TranslationStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Translations.Words>();
// Appearance (M38): themes found in wwwroot/lib, the site's theme and custom CSS.
builder.Services.AddSingleton<IntuiMetra.Server.Appearance.ThemeCatalog>();
builder.Services.AddSingleton<IntuiMetra.Server.Appearance.AppearanceStore>();
// Automatic refresh (M36): data versions in the cache key, change notifications, viewer events.
builder.Services.AddSingleton<IntuiMetra.Server.Refresh.DataVersions>();
builder.Services.AddSingleton<IntuiMetra.Server.Refresh.RefreshHub>();
builder.Services.AddHostedService<IntuiMetra.Server.Refresh.DataChangeListener>();
// Task lists (M60): the site's named email lists, FTP sites and folders; the tasks are in the views.
builder.Services.AddDataProtection();
builder.Services.AddSingleton<IntuiMetra.Server.Automation.DestinationStore>();
// Running them (M62): one at a time, on this server, logged in metra.task_run and metra.event_log.
builder.Services.AddSingleton<IntuiMetra.Server.Automation.MailServerStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Automation.Sending>();
builder.Services.AddSingleton<IntuiMetra.Server.Automation.RunStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Automation.SentRows>();
// Printing (M66): done by the tray app, on each user's own Printer 1 to 3.
builder.Services.AddSingleton<IntuiMetra.Server.Automation.PrinterStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Automation.TrayApp>();
builder.Services.AddSingleton<IntuiMetra.Server.Automation.TaskRunner>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<IntuiMetra.Server.Automation.TaskRunner>());
// The schedule (M65): starts them at their times, with nobody signed in.
builder.Services.AddSingleton<IntuiMetra.Server.Automation.ScheduleStore>();
builder.Services.AddHostedService<IntuiMetra.Server.Automation.Scheduler>();
builder.Services.AddHostedService<IntuiMetra.Server.Automation.AlertRelay>();
// Licences (M44): the Licence Server connection, the two licences' status and the seats.
builder.Services.AddSingleton(IntuiMetra.Server.Licensing.LicensingOptions.From(builder.Configuration));
builder.Services.AddSingleton<IntuiMetra.Server.Licensing.LicenceServerClient>();
builder.Services.AddSingleton<IntuiMetra.Server.Licensing.LicenceService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<IntuiMetra.Server.Licensing.LicenceService>());
// Sign-in (M45): the IntuiMetra cookie; the public PC session needs none.
builder.Services.AddSingleton<IntuiMetra.Server.Auth.UserStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Auth.UserAdmin>();
// Data Sets (M48, M68): SQL run read-only, Data Sets, and the site's report.ud_* views.
builder.Services.AddSingleton<IntuiMetra.Server.Explore.ExploreService>();
builder.Services.AddSingleton<IntuiMetra.Server.Explore.DataSets>();
builder.Services.AddSingleton<IntuiMetra.Server.Explore.FlatViews>();
// The field picker (M54): canned queries, their fields and default captions.
builder.Services.AddSingleton<IntuiMetra.Server.Picker.PickerService>();
builder.Services.AddSingleton<IntuiMetra.Server.Packages.PackageService>();
builder.Services.AddSingleton<IntuiMetra.Server.Scope.ScopeService>();
builder.Services.AddSingleton<IntuiMetra.Server.Auth.SessionStore>();
builder.Services.AddSingleton<IntuiMetra.Server.Dashboards.DashboardDataCheck>();
builder.Services.AddHostedService<IntuiMetra.Server.Packages.PackageDropFolder>();
builder.Services.AddHttpContextAccessor();
// The keys sign-in cookies are made with: kept for the PC, not in a user's profile, so people stay signed
// in when the service restarts or is updated. In development ASP.NET keeps them in the profile, as before.
if (!builder.Environment.IsDevelopment())
    builder.Services.AddDataProtection().SetApplicationName("IntuiMetra")
        .PersistKeysToFileSystem(LocalFiles.PrivateFolder(Environment.ExpandEnvironmentVariables(builder.Configuration["IntuiMetra:KeysFolder"] ?? LocalFiles.Folder + @"\Keys")))
        .ProtectKeysWithDpapi(protectToLocalMachine: true);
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

DatabaseDown.Use(app);
app.UseAuthentication();
// Main port: the viewer only. Admin port: the admin key on every request; Central's pages need a
// signed-in designer (M41, M9, M48). Before static files, so the admin port serves nothing without the key.
IntuiMetra.Server.Auth.PortGate.Use(app);
app.UseDevExpressControls();
app.UseStaticFiles();
IntuiMetra.Server.Translations.Words.Use(app);
app.UseRouting();
IntuiMetra.Server.Auth.SessionApi.Map(app);
IntuiMetra.Server.Auth.UserAdminApi.Map(app);
IntuiMetra.Server.Explore.ExploreApi.Map(app);
IntuiMetra.Server.Picker.PickerApi.Map(app);
IntuiMetra.Server.Translations.TranslationApi.Map(app);
IntuiMetra.Server.Translations.Words.Map(app);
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
IntuiMetra.Server.Automation.TaskApi.Map(app);

app.Run();
return 0;
