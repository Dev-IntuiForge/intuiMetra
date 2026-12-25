using DevExpress.DashboardCommon;
using IntuiMetra.Server.Explore;

namespace IntuiMetra.Server.Dashboards;

/// <summary>
/// The rule for a dashboard's own SQL (custom SQL queries), in place of DevExpress's, which only lets
/// through text whose first line starts with SELECT (Jeff 2026-12-21: "a bit annoying"): a leading
/// comment or a WITH query was refused. The same rule as Explore: one statement (<see cref="SqlText"/>),
/// and it must be a query: SELECT, WITH, VALUES or TABLE after any comments. Writing is impossible
/// regardless: the reporting login has no write rights and its connections are read-only
/// (<see cref="IntuiMetra.Server.Scope.ScopeService.Reporting"/>), and every row is under the data scope (M50).
/// </summary>
public static class DashboardSql
{
    private static readonly string[] Queries = ["SELECT", "WITH", "VALUES", "TABLE"];

    public static void Validate(ValidateDashboardCustomSqlQueryEventArgs e)
    {
        var problem = Check(e.CustomSqlQuery?.Sql);
        if (problem is null) DateRanges.Link(e.CustomSqlQuery);
        e.Valid = problem is null;
        if (problem is not null) e.ExceptionMessage = problem;
    }

    /// <summary>The designer's and viewer's event (DashboardConfigurator).</summary>
    public static void Validate(DevExpress.DashboardWeb.ValidateDashboardCustomSqlQueryWebEventArgs e)
    {
        var problem = Check(e.CustomSqlQuery?.Sql);
        if (problem is null) DateRanges.Link(e.CustomSqlQuery);
        e.Valid = problem is null;
        if (problem is not null) e.ExceptionMessage = problem;
    }

    /// <summary>Null when the SQL is one query; otherwise what's wrong.</summary>
    public static string? Check(string? sql)
    {
        if (SqlText.CheckSingle(sql, out var body) is { } bad)
            return bad.StartsWith("Explore runs one statement") ? "A dashboard's SQL must be one statement: remove the semicolon between statements." : bad;
        var first = FirstWord(body);
        return Queries.Contains(first, StringComparer.OrdinalIgnoreCase) || first == "("
            ? null
            : $"A dashboard's SQL must be a query (SELECT, WITH, VALUES or TABLE); this starts with {(first.Length == 0 ? "nothing" : first)}.";
    }

    /// <summary>The first word after spaces and comments (or "(").</summary>
    private static string FirstWord(string sql)
    {
        var i = 0;
        while (i < sql.Length)
        {
            if (char.IsWhiteSpace(sql[i])) { i++; continue; }
            if (sql[i] == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { while (i < sql.Length && sql[i] != '\n') i++; continue; }
            if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var depth = 1; i += 2;   // PostgreSQL block comments nest
                while (i < sql.Length && depth > 0)
                {
                    if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*') { depth++; i += 2; }
                    else if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/') { depth--; i += 2; }
                    else i++;
                }
                continue;
            }
            break;
        }
        if (i >= sql.Length) return "";
        if (sql[i] == '(') return "(";
        var start = i;
        while (i < sql.Length && (char.IsLetter(sql[i]) || sql[i] == '_')) i++;
        return sql[start..i].ToUpperInvariant();
    }
}
