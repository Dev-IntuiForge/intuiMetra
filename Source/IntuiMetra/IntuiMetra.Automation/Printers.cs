using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace IntuiMetra.Automation;

/// <summary>A printer as this Windows user sees it. Remote: it belongs to the computer someone is connected from by
/// remote desktop. Asks: it opens a window for a file name, so nobody being there would leave it waiting for good.</summary>
public sealed record PcPrinter(string Name, bool Default, bool Remote, bool Asks, bool Offline, string[] Trays, string[] Papers);

/// <summary>The printers of this PC (M66), from Windows itself: .NET doesn't say which are remote, or ask for a file.</summary>
internal static partial class Printers
{
    private const int Local = 2, Connections = 4, OfflineAttribute = 0x400, RemoteAttribute = 0x8000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Info2
    {
        public string? Server, Name, Share, Port, Driver, Comment, Location;
        public IntPtr DevMode;
        public string? SepFile, Processor, DataType, Parameters;
        public IntPtr Security;
        public int Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, Jobs, AveragePpm;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrintersW(int flags, string? name, int level, IntPtr buffer, int size, out int needed, out int returned);

    /// <summary>Slow with network printers, so never on the window's own thread. Details: trays and papers too.</summary>
    public static List<PcPrinter> All(bool details)
    {
        var list = new List<PcPrinter>();
        EnumPrintersW(Local | Connections, null, 2, IntPtr.Zero, 0, out var size, out _);
        if (size == 0) return list;
        var usual = new PrinterSettings().PrinterName;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!EnumPrintersW(Local | Connections, null, 2, buffer, size, out _, out var count)) throw new System.ComponentModel.Win32Exception();
            for (var i = 0; i < count; i++)
            {
                var p = Marshal.PtrToStructure<Info2>(buffer + i * Marshal.SizeOf<Info2>());
                if (p.Name is not { Length: > 0 } name) continue;
                string[] trays = [], papers = [];
                if (details)
                    try
                    {
                        var s = new PrinterSettings { PrinterName = name };
                        trays = s.PaperSources.Cast<PaperSource>().Select(x => x.SourceName.Trim()).Where(x => x.Length > 0).Distinct().ToArray();
                        papers = s.PaperSizes.Cast<PaperSize>().Select(x => x.PaperName.Trim()).Where(x => x.Length > 0).Distinct().ToArray();
                    }
                    catch (Exception ex) { Log.Write($"{name}'s trays and papers couldn't be read: {ex.Message}"); }
                list.Add(new PcPrinter(name, name == usual, (p.Attributes & RemoteAttribute) != 0 || RemotePort().IsMatch(p.Port ?? "") || Redirected().IsMatch(name),
                    AskingPort().IsMatch(p.Port ?? "") || AskingName().IsMatch(name), (p.Attributes & OfflineAttribute) != 0, trays, papers));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return list.OrderBy(p => p.Remote).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The printer to use. Name: none = this PC's default printer.</summary>
    public static PcPrinter Find(int number, string? name, bool mayAsk) => Pick(All(false), number, name, mayAsk);

    private static PcPrinter Pick(List<PcPrinter> all, int number, string? name, bool mayAsk)
    {
        PcPrinter p;
        if (name is null)
        {
            p = all.FirstOrDefault(x => x.Default) ?? throw new PrintProblem($"This PC has no default printer. Choose Printer {number} in Options, Printers.");
            // Whoever happens to be connected mustn't get the site's reports on their own printer.
            if (p.Remote) throw new PrintProblem($"This PC's default printer is now {p.Name}, which belongs to a computer connected to it by remote desktop. Choose Printer {number} in Options, Printers.");
        }
        else
            // Windows gives a remote printer another number each time someone connects.
            p = all.FirstOrDefault(x => Same(x.Name, name)) ?? all.FirstOrDefault(x => x.Remote && Redirected().IsMatch(name) && Same(Redirected().Replace(x.Name, ""), Redirected().Replace(name, "")))
                ?? throw new PrintProblem($"{name} isn't on this PC now, for the Windows user {Environment.UserName}.");
        if (p.Asks && !mayAsk) throw new PrintProblem($"{p.Name} asks for a file name each time, so it can't print by itself. Choose another for Printer {number} in Options, Printers.");
        if (p.Offline) throw new PrintProblem($"{p.Name} is offline.");
        return p;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\s*\((redirected|umgeleitet|redirigido|redirigée?) \d+\)$", RegexOptions.IgnoreCase)] private static partial Regex Redirected();
    [GeneratedRegex(@"^TS\d+", RegexOptions.IgnoreCase)] private static partial Regex RemotePort();
    [GeneratedRegex(@"^(PORTPROMPT:|FILE:|XPSPort:|SHRFAX:|NUL:)", RegexOptions.IgnoreCase)] private static partial Regex AskingPort();
    [GeneratedRegex(@"^(Microsoft Print to PDF|Microsoft XPS|OneNote|Send to OneNote|Fax\b)", RegexOptions.IgnoreCase)] private static partial Regex AskingName();
}

/// <summary>Why something couldn't be printed, in words for the person who planned it. Nothing of that file was printed.</summary>
internal sealed class PrintProblem(string message) : Exception(message);
