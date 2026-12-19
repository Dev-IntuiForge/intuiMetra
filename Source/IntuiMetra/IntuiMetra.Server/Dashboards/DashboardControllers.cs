using DevExpress.DashboardAspNetCore;
using Microsoft.AspNetCore.DataProtection;

namespace IntuiMetra.Server.Dashboards;

/// <summary>Designer endpoint, for IntuiMetra Central only.</summary>
public sealed class DesignerDashboardController(DesignerConfigurator configurator, IDataProtectionProvider? dataProtection = null)
    : DashboardController(configurator, dataProtection);

/// <summary>Viewer endpoint for browsers: DevExpress's restricted controller, so design calls are refused.</summary>
public sealed class ViewerDashboardController(ViewerConfigurator configurator, IDataProtectionProvider? dataProtection = null)
    : RestrictedDashboardController(configurator, dataProtection);
