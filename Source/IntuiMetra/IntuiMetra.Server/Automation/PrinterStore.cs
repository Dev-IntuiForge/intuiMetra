using IntuiMetra.Server.Storage;
using Npgsql;

namespace IntuiMetra.Server.Automation;

/// <summary>What a user's Printer 1, 2 or 3 is. No tray or paper: as the printer is set up.</summary>
public sealed record UserPrinter(int Number, string? Printer, string? Tray, string? Paper);

/// <summary>A printer on the server's PC, as the tray app sees it. Remote: it belongs to the computer someone is
/// connected from, so it goes when they disconnect. Asks: it opens a window for a file name, so it can't print by itself.</summary>
public sealed record PcPrinter(string Name, bool Default, bool Remote, bool Asks, string[]? Trays, string[]? Papers);

/// <summary>The tray app that was last heard from (M65, M66). Kept in memory: it says it again every 30 seconds.</summary>
public sealed class TrayApp
{
    private readonly object _gate = new();
    private (string? User, DateTime At, PcPrinter[] Printers) _last = (null, DateTime.MinValue, []);

    public void Heard(string? user, PcPrinter[]? printers) { lock (_gate) _last = (user, DateTime.Now, printers ?? _last.Printers); }
    public (string? User, bool Running, PcPrinter[] Printers) Now { get { lock (_gate) return (_last.User, DateTime.Now - _last.At < TimeSpan.FromMinutes(2), _last.Printers); } }
}

/// <summary>Each user's Printer 1 to 3 (§5.1a, M66). A Custom View's tasks say only Printer 1, and a run uses the
/// printers of the user it runs as.</summary>
public sealed class PrinterStore(ServerSettings settings)
{
    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    public static int Number(string? name) => Array.FindIndex(TaskList.Printers, p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase)) + 1;

    public List<UserPrinter> Of(string userId)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT number, printer, tray, paper FROM metra.user_printer WHERE user_id = @u ORDER BY number", c);
        cmd.Parameters.AddWithValue("u", userId);
        using var r = cmd.ExecuteReader();
        var list = new List<UserPrinter>();
        while (r.Read()) list.Add(new UserPrinter(r.GetInt16(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
        return list;
    }

    public void Save(string userId, IReadOnlyList<UserPrinter> printers, string? by)
    {
        static string? Text(string? s, int most) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= most ? s.Trim() : throw new InvalidOperationException("That name is too long.");
        var set = printers.Where(p => !string.IsNullOrWhiteSpace(p.Printer)).ToList();
        if (set.Any(p => p.Number is < 1 or > 3) || set.Select(p => p.Number).Distinct().Count() != set.Count) throw new InvalidOperationException("There are three printers: 1, 2 and 3.");
        using var c = Open();
        using var t = c.BeginTransaction();
        using (var cmd = new NpgsqlCommand("DELETE FROM metra.user_printer WHERE user_id = @u", c, t))
        {
            cmd.Parameters.AddWithValue("u", userId);
            cmd.ExecuteNonQuery();
        }
        foreach (var p in set)
        {
            using var cmd = new NpgsqlCommand("INSERT INTO metra.user_printer (user_id, number, printer, tray, paper, modified_by) VALUES (@u, @n, @p, @t, @s, @b)", c, t);
            cmd.Parameters.AddWithValue("u", userId);
            cmd.Parameters.AddWithValue("n", (short)p.Number);
            cmd.Parameters.AddWithValue("p", Text(p.Printer, 260)!);
            cmd.Parameters.AddWithValue("t", (object?)Text(p.Tray, 100) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("s", (object?)Text(p.Paper, 100) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("b", (object?)by ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        t.Commit();
    }

    /// <summary>Why a task can't print for this user, or null. Printer 1 always means something: the PC's default printer.</summary>
    public string? NotReady(TaskItem t, AppUserName user)
    {
        var numbers = t.Steps!.Where(s => s.Kind == "printer").Select(s => Number(s.To)).Where(n => n > 1).ToList();
        if (numbers.Count == 0) return null;
        var has = Of(user.Id).Select(p => p.Number).ToHashSet();
        return numbers.FirstOrDefault(n => !has.Contains(n)) is var none and not 0 ? $"Printer {none} hasn't been chosen for {user.Name}: do that in Options, Printers." : null;
    }
}

public sealed record AppUserName(string Id, string Name);
