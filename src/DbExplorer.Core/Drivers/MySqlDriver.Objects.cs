using System.Data.Common;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Drivers;

public sealed partial class MySqlDriver
{
    public bool HasRoutines => true;

    internal const string RoutinesQuery =
        "SELECT ROUTINE_NAME, ROUTINE_TYPE, DTD_IDENTIFIER FROM information_schema.ROUTINES " +
        "WHERE ROUTINE_SCHEMA = DATABASE() AND ROUTINE_TYPE IN ('PROCEDURE', 'FUNCTION') ORDER BY ROUTINE_NAME, ROUTINE_TYPE";

    // Every parameter in one query; ORDINAL_POSITION 0 is a function's return value (already read from ROUTINES).
    internal const string RoutineParametersQuery =
        "SELECT SPECIFIC_NAME, ROUTINE_TYPE, PARAMETER_MODE, PARAMETER_NAME, DTD_IDENTIFIER FROM information_schema.PARAMETERS " +
        "WHERE SPECIFIC_SCHEMA = DATABASE() AND ORDINAL_POSITION > 0 ORDER BY SPECIFIC_NAME, ROUTINE_TYPE, ORDINAL_POSITION";

    public async Task<IReadOnlyList<RoutineInfo>> LoadRoutinesAsync(DbConnection c, CancellationToken ct)
    {
        var routines = await DriverQueries.ReadAsync(c, RoutinesQuery,
            r => (Name: Text(r, 0)!, Procedure: Text(r, 1) == "PROCEDURE", Returns: Text(r, 2)), ct);
        var parameters = await DriverQueries.ReadAsync(c, RoutineParametersQuery,
            r => (Routine: Text(r, 0)!, Procedure: Text(r, 1) == "PROCEDURE", Mode: Text(r, 2), Name: Text(r, 3), Type: Text(r, 4)), ct);
        var byRoutine = parameters.ToLookup(p => (p.Routine, p.Procedure));
        return routines.Select(x => new RoutineInfo(new TableRef(null, x.Name),
            x.Procedure ? RoutineKind.Procedure : RoutineKind.Function,
            // A function's parameters are all IN: the mode is shown for procedures only.
            Parameters: string.Join(", ", byRoutine[(x.Name, x.Procedure)].Select(p =>
                (x.Procedure && p.Mode is { } mode ? mode + " " : "") + p.Name + " " + p.Type)),
            ReturnType: x.Procedure ? null : x.Returns)).ToList();
    }

    public Task<string> LoadViewDefinitionAsync(DbConnection c, TableRef view, CancellationToken ct) =>
        ShowCreateAsync(c, "VIEW", view, "Create View", ct);

    public Task<string> LoadRoutineDefinitionAsync(DbConnection c, RoutineInfo routine, CancellationToken ct) =>
        routine.Kind == RoutineKind.Procedure
            ? ShowCreateAsync(c, "PROCEDURE", routine.Ref, "Create Procedure", ct)
            : ShowCreateAsync(c, "FUNCTION", routine.Ref, "Create Function", ct);

    // SHOW takes no parameters: the name is quoted by the driver.
    private async Task<string> ShowCreateAsync(DbConnection c, string what, TableRef name, string column, CancellationToken ct)
    {
        List<string?> rows;
        try
        {
            rows = await DriverQueries.ReadAsync(c, $"SHOW CREATE {what} {QuoteTable(name)}",
                r => Text(r, r.GetOrdinal(column)), ct);
        }
        catch (DbException e) when (!ct.IsCancellationRequested)
        {
            throw new DefinitionUnavailableException($"The definition of {name} cannot be read: {e.Message}");
        }
        // NULL: the routine exists but the user has no right on its body.
        return rows.FirstOrDefault() ?? throw new DefinitionUnavailableException(
            $"No permission to read the definition of {name} (SHOW_ROUTINE, or being its definer, is required).");
    }
}
