namespace IntuiMetra.Central;

/// <summary>The IntuiMetra icon (from IntuiForge\Images), for every window's title bar and taskbar.</summary>
internal static class AppIcon
{
    private static Icon? _icon;

    public static Icon? Value => _icon ??= Load();

    private static Icon? Load()
    {
        using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("IntuiMetra.Central.intuimetra.ico");
        return s is null ? null : new Icon(s);
    }
}
