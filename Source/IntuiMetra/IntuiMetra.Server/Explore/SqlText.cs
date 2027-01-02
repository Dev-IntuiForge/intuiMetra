namespace IntuiMetra.Server.Explore;

/// <summary>
/// Checks Explore's SQL before it reaches PostgreSQL (M48): one statement only. A semicolon
/// outside quotes and comments would start a second statement (Npgsql splits on it), so it's
/// refused rather than left to a syntax error. One trailing semicolon is allowed and dropped.
/// </summary>
public static class SqlText
{
    /// <summary>Null if the SQL is one statement, with <paramref name="body"/> the SQL without a
    /// trailing semicolon; otherwise what's wrong. Offsets in <paramref name="body"/> match the input.</summary>
    public static string? CheckSingle(string? sql, out string body) => Scan(sql, out body, null);

    /// <summary>Where the SQL uses these parameters, as @Name (any case), outside text, quoted names and comments.</summary>
    public static IReadOnlyList<(string Name, int At, int Length)> Parameters(string sql, IReadOnlyList<string> names)
    {
        var found = new List<(string, int, int)>();
        Scan(sql, out _, i =>
        {
            if (sql[i] != '@' || i > 0 && (IsWordChar(sql[i - 1]) || sql[i - 1] == '@')) return;
            var end = i + 1;
            while (end < sql.Length && IsWordChar(sql[end])) end++;
            if (names.FirstOrDefault(n => sql.AsSpan(i + 1, end - i - 1).Equals(n, StringComparison.OrdinalIgnoreCase)) is { } name) found.Add((name, i, end - i));
        });
        return found;
    }

    private static string? Scan(string? sql, out string body, Action<int>? plain)
    {
        body = "";
        if (string.IsNullOrWhiteSpace(sql)) return "There's no SQL to run.";
        var semicolons = new List<int>();
        var significant = new bool[sql.Length];   // characters outside comments
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';
            if (c == '-' && next == '-')
            {
                while (i < sql.Length && sql[i] != '\n') i++;
                continue;
            }
            if (c == '/' && next == '*')
            {
                var depth = 1;   // PostgreSQL block comments nest
                i += 2;
                while (i < sql.Length && depth > 0)
                {
                    if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*') { depth++; i += 2; }
                    else if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/') { depth--; i += 2; }
                    else i++;
                }
                if (depth > 0) return "A /* comment */ isn't closed.";
                continue;
            }
            if (c == '\'')
            {
                // E'...' strings allow backslash escapes; '' is a quote in any string.
                var escapes = i > 0 && (sql[i - 1] == 'E' || sql[i - 1] == 'e') && (i < 2 || !IsWordChar(sql[i - 2]));
                var start = i;
                i++;
                while (true)
                {
                    if (i >= sql.Length) return $"A quoted string starting at character {start + 1} isn't closed.";
                    if (escapes && sql[i] == '\\') { i += 2; continue; }
                    if (sql[i] == '\'')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '\'') { i += 2; continue; }
                        break;
                    }
                    i++;
                }
                Mark(significant, start, i);
                i++;
                continue;
            }
            if (c == '"')
            {
                var start = i;
                var end = sql.IndexOf('"', i + 1);
                while (end >= 0 && end + 1 < sql.Length && sql[end + 1] == '"') end = sql.IndexOf('"', end + 2);
                if (end < 0) return $"A quoted name starting at character {start + 1} isn't closed.";
                Mark(significant, start, end);
                i = end + 1;
                continue;
            }
            if (c == '$' && (i == 0 || !IsWordChar(sql[i - 1])))
            {
                // Dollar quoting: $$...$$ or $tag$...$tag$ ($1 is a parameter, not a quote).
                var close = sql.IndexOf('$', i + 1);
                var tag = close > i ? sql[i..(close + 1)] : null;
                if (tag is not null && tag[1..^1].All(ch => char.IsLetterOrDigit(ch) || ch == '_') && (tag.Length == 2 || !char.IsDigit(tag[1])))
                {
                    var end = sql.IndexOf(tag, close + 1, StringComparison.Ordinal);
                    if (end < 0) return $"A {tag} quoted string isn't closed.";
                    Mark(significant, i, end + tag.Length - 1);
                    i = end + tag.Length;
                    continue;
                }
            }
            plain?.Invoke(i);
            if (c == ';') semicolons.Add(i);
            significant[i] = !char.IsWhiteSpace(c);
            i++;
        }

        var cut = sql.Length;
        if (semicolons.Count > 0)
        {
            var last = semicolons[^1];
            var onlyTrailing = !Enumerable.Range(last + 1, sql.Length - last - 1).Any(k => significant[k]);
            if (semicolons.Count > 1 || !onlyTrailing)
                return semicolons.Count > 1 ? "Only one statement runs at a time: remove the semicolons between statements, or select one statement and run that."
                    : "Only one statement runs at a time: remove the semicolon between statements, or select one statement and run that.";
            cut = last;
        }
        if (!significant.Take(cut).Any(b => b)) return "There's no SQL to run.";
        body = sql[..cut];
        return null;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static void Mark(bool[] significant, int from, int to)
    {
        for (var k = from; k <= to && k < significant.Length; k++) significant[k] = true;
    }
}
