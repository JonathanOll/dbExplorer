using System.Data.Common;
using System.Globalization;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Drivers;

/// <summary>
/// How the parameters of a statement reach the provider (<see cref="IDbDriver.BindParameters"/>): as real command
/// parameters, never pasted into the text. Some engines need the text rewritten to a form their provider binds.
/// </summary>
public static class ParameterBinding
{
    /// <summary>One named parameter per name, the text unchanged (SQL Server: <c>@name</c>).</summary>
    public static string Named(DbCommand command, string sql, IReadOnlyList<ScriptParameter> parameters, IReadOnlyList<object> values)
    {
        for (var i = 0; i < parameters.Count; i++) Add(command, parameters[i].Name, values[i]);
        return sql;
    }

    /// <summary>
    /// SQLite: names keep their sigil (<c>:a</c> and <c>@a</c> are two parameters); an anonymous <c>?</c> is written
    /// <c>?N</c> with the number SQLite gives it, so it binds by name like the others.
    /// </summary>
    public static string Sqlite(DbCommand command, string sql, IReadOnlyList<ScriptParameter> parameters, IReadOnlyList<object> values)
    {
        var text = ScriptParameters.Rewrite(sql, parameters, p => p.Name.StartsWith('?') ? p.Name : null);
        return Named(command, text, parameters, values);
    }

    /// <summary>
    /// PostgreSQL text with every parameter as <c>$n</c>: a <c>$n</c> keeps its number, a <c>:name</c> takes the next free
    /// one (in order of appearance, the same number for each of its occurrences). <c>Order[k]</c> is the index in
    /// <paramref name="parameters"/> of <c>$(k+1)</c>, or -1 when the text skips that number.
    /// </summary>
    public static (string Sql, IReadOnlyList<int> Order) ToPostgresPositional(string sql, IReadOnlyList<ScriptParameter> parameters)
    {
        var numbers = new int[parameters.Count];
        var max = parameters.Where(p => p.Number is not null).Select(p => p.Number!.Value).DefaultIfEmpty(0).Max();
        for (var i = 0; i < parameters.Count; i++) numbers[i] = parameters[i].Number ?? ++max;
        var order = Enumerable.Repeat(-1, max).ToArray();
        for (var i = 0; i < parameters.Count; i++) order[numbers[i] - 1] = i;
        var index = parameters.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i);
        var text = ScriptParameters.Rewrite(sql, parameters,
            p => p.Number is null ? "$" + numbers[index[p]].ToString(CultureInfo.InvariantCulture) : null);
        return (text, order);
    }

    /// <summary>
    /// MySQL / MariaDB: every occurrence becomes an anonymous <c>?</c> with its own positional parameter (MySqlConnector has
    /// no <c>:name</c>, and an <c>@name</c> there would clash with the user variables).
    /// </summary>
    public static string MySql(DbCommand command, string sql, IReadOnlyList<ScriptParameter> parameters, IReadOnlyList<object> values)
    {
        var occurrences = parameters
            .SelectMany((p, i) => p.Occurrences.Select(o => (o.Start, Index: i)))
            .OrderBy(o => o.Start);
        foreach (var o in occurrences) Add(command, null, values[o.Index]);
        return ScriptParameters.Rewrite(sql, parameters, p => p.Name.StartsWith('?') ? null : "?");
    }

    /// <summary>Adds one parameter; a null name makes it positional.</summary>
    public static DbParameter Add(DbCommand command, string? name, object value)
    {
        var p = command.CreateParameter();
        if (name is not null) p.ParameterName = name;
        p.Value = value;
        command.Parameters.Add(p);
        return p;
    }
}
