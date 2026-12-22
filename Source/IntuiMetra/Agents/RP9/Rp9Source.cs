using System.Globalization;
using Oracle.ManagedDataAccess.Client;

namespace IntuiMetra.Agent.RP9;

/// <summary>Reads RP9's CMS schema. Every session runs in one read-only transaction, so the agent
/// can't write to Retail Pro whatever the login allows, and all entities are read as at one moment.</summary>
internal sealed class Rp9Source : IDisposable
{
    private readonly OracleConnection _connection;

    public Rp9Source(string connectionString)
    {
        _connection = new OracleConnection(connectionString);
        _connection.Open();
        Execute("ALTER SESSION SET CURRENT_SCHEMA = CMS");
        Execute("SET TRANSACTION READ ONLY");
    }

    private void Execute(string sql)
    {
        using var command = new OracleCommand(sql, _connection);
        command.ExecuteNonQuery();
    }

    /// <summary>Rows as dictionaries keyed by lower-case column alias. NULLs are left out as null.</summary>
    public IEnumerable<Dictionary<string, object?>> Read(string sql, params (string Name, object Value)[] parameters)
    {
        using var command = new OracleCommand(sql, _connection) { BindByName = true, FetchSize = 4 << 20 };
        foreach (var (name, value) in parameters) command.Parameters.Add(name, value);
        using var reader = command.ExecuteReader();
        reader.SuppressGetDecimalInvalidCastException = true;   // more digits than a .NET decimal holds
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>(reader.FieldCount);
            for (var i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i).ToLowerInvariant()] = reader.IsDBNull(i) ? null : reader.GetValue(i) switch
                {
                    DateTime d => d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                    decimal n => Normalise(n),
                    string s => s.TrimEnd(),
                    var other => other,
                };
            yield return row;
        }
    }

    /// <summary>1.50 and 1.5 are the same value: one spelling keeps the loader's change detection quiet.</summary>
    private static object Normalise(decimal n) => n / 1.000000000000000000000000000000000m;

    public void Dispose() => _connection.Dispose();
}
