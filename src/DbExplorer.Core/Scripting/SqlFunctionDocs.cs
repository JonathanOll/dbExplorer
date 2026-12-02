using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>Short signatures of the common functions, for the detail pane of the completion list. Engine-specific forms win.</summary>
public static class SqlFunctionDocs
{
    private static readonly Dictionary<string, string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        ["COUNT"] = "COUNT(* | expression)\nNumber of rows, or of non-null values.",
        ["SUM"] = "SUM(expression)\nTotal of the non-null values.",
        ["AVG"] = "AVG(expression)\nAverage of the non-null values.",
        ["MIN"] = "MIN(expression)\nSmallest value.",
        ["MAX"] = "MAX(expression)\nLargest value.",
        ["COALESCE"] = "COALESCE(value, value, …)\nThe first argument that is not NULL.",
        ["NULLIF"] = "NULLIF(a, b)\nNULL when a = b, else a.",
        ["CAST"] = "CAST(expression AS type)\nConverts a value to another type.",
        ["UPPER"] = "UPPER(text)\nUpper-case copy of the text.",
        ["LOWER"] = "LOWER(text)\nLower-case copy of the text.",
        ["SUBSTRING"] = "SUBSTRING(text, start, length)\nPart of a text; start counts from 1.",
        ["TRIM"] = "TRIM(text)\nThe text without leading and trailing spaces.",
        ["REPLACE"] = "REPLACE(text, from, to)\nReplaces every occurrence of from.",
        ["ROUND"] = "ROUND(number, digits)\nRounds to the given number of decimals.",
        ["ABS"] = "ABS(number)\nAbsolute value.",
        ["ROW_NUMBER"] = "ROW_NUMBER() OVER (PARTITION BY … ORDER BY …)\nRow number within the window, from 1.",
        ["RANK"] = "RANK() OVER (ORDER BY …)\nRank with gaps after ties.",
        ["DENSE_RANK"] = "DENSE_RANK() OVER (ORDER BY …)\nRank without gaps after ties.",
        ["LAG"] = "LAG(expression, offset, default) OVER (ORDER BY …)\nValue of an earlier row of the window.",
        ["LEAD"] = "LEAD(expression, offset, default) OVER (ORDER BY …)\nValue of a later row of the window.",
        ["CONCAT"] = "CONCAT(text, text, …)\nJoins texts; NULL counts as empty.",
        ["LEFT"] = "LEFT(text, n)\nThe first n characters.",
        ["RIGHT"] = "RIGHT(text, n)\nThe last n characters.",
        ["FLOOR"] = "FLOOR(number)\nLargest integer not above the number.",
        ["LENGTH"] = "LENGTH(text)\nNumber of characters.",
        ["IFNULL"] = "IFNULL(value, fallback)\nfallback when value is NULL.",
        ["GROUP_CONCAT"] = "GROUP_CONCAT(expression, separator)\nJoins the values of a group.",
        ["JSON_EXTRACT"] = "JSON_EXTRACT(json, path)\nValue at a JSON path ('$.a.b').",
    };

    private static readonly Dictionary<string, string> Postgres = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SUBSTRING"] = "SUBSTRING(text FROM start FOR length)\nPart of a text; start counts from 1.",
        ["NOW"] = "NOW() → timestamptz\nStart time of the current transaction.",
        ["DATE_TRUNC"] = "DATE_TRUNC('unit', timestamp)\nTruncates to year, month, day, hour…",
        ["EXTRACT"] = "EXTRACT(field FROM timestamp)\nA part of a date or time (year, month, epoch…).",
        ["TO_CHAR"] = "TO_CHAR(value, 'format')\nFormats a date or number as text.",
        ["TO_DATE"] = "TO_DATE(text, 'format')\nParses a date.",
        ["TO_TIMESTAMP"] = "TO_TIMESTAMP(text, 'format')\nParses a timestamp.",
        ["STRING_AGG"] = "STRING_AGG(expression, separator ORDER BY …)\nJoins the values of a group.",
        ["ARRAY_AGG"] = "ARRAY_AGG(expression ORDER BY …)\nCollects the values of a group into an array.",
        ["GENERATE_SERIES"] = "GENERATE_SERIES(start, stop, step)\nA set of values from start to stop.",
        ["POSITION"] = "POSITION(substring IN text)\nWhere the substring starts, 0 when absent.",
        ["AGE"] = "AGE(timestamp, timestamp)\nThe interval between two timestamps.",
        ["GREATEST"] = "GREATEST(value, value, …)\nLargest argument.",
        ["LEAST"] = "LEAST(value, value, …)\nSmallest argument.",
        ["UNNEST"] = "UNNEST(array)\nOne row per array element.",
        ["SPLIT_PART"] = "SPLIT_PART(text, delimiter, n)\nThe n-th field of a delimited text.",
        ["GEN_RANDOM_UUID"] = "GEN_RANDOM_UUID() → uuid\nA random version 4 UUID.",
        ["JSONB_BUILD_OBJECT"] = "JSONB_BUILD_OBJECT(key, value, …)\nBuilds a jsonb object.",
    };

    private static readonly Dictionary<string, string> SqlServer = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GETDATE"] = "GETDATE() → datetime\nCurrent local date and time.",
        ["GETUTCDATE"] = "GETUTCDATE() → datetime\nCurrent UTC date and time.",
        ["SYSDATETIME"] = "SYSDATETIME() → datetime2\nCurrent date and time, precise.",
        ["DATEADD"] = "DATEADD(part, number, date)\nAdds an interval (day, month, hour…).",
        ["DATEDIFF"] = "DATEDIFF(part, start, end)\nBoundaries of part crossed between two dates.",
        ["DATEPART"] = "DATEPART(part, date) → int\nA part of a date.",
        ["DATENAME"] = "DATENAME(part, date) → nvarchar\nThe name of a part of a date.",
        ["EOMONTH"] = "EOMONTH(date, months)\nLast day of the month.",
        ["FORMAT"] = "FORMAT(value, 'format', culture)\nFormats a date or number as text.",
        ["ISNULL"] = "ISNULL(value, replacement)\nreplacement when value is NULL.",
        ["IIF"] = "IIF(condition, then, else)\nShort CASE expression.",
        ["LEN"] = "LEN(text) → int\nNumber of characters, trailing spaces excluded.",
        ["CHARINDEX"] = "CHARINDEX(find, text, start)\nWhere find starts in text, 0 when absent.",
        ["STRING_AGG"] = "STRING_AGG(expression, separator) WITHIN GROUP (ORDER BY …)\nJoins the values of a group.",
        ["STRING_SPLIT"] = "STRING_SPLIT(text, separator)\nOne row per piece (column value).",
        ["CONVERT"] = "CONVERT(type, expression, style)\nConverts a value, with an optional style.",
        ["TRY_CAST"] = "TRY_CAST(expression AS type)\nCAST that gives NULL instead of failing.",
        ["TRY_CONVERT"] = "TRY_CONVERT(type, expression, style)\nCONVERT that gives NULL instead of failing.",
        ["NEWID"] = "NEWID() → uniqueidentifier\nA new random GUID.",
        ["SCOPE_IDENTITY"] = "SCOPE_IDENTITY()\nLast identity value inserted in this scope.",
        ["OBJECT_ID"] = "OBJECT_ID('schema.name', 'type')\nId of an object, NULL when absent.",
        ["STUFF"] = "STUFF(text, start, length, insert)\nReplaces part of a text.",
        ["CEILING"] = "CEILING(number)\nSmallest integer not below the number.",
        ["JSON_VALUE"] = "JSON_VALUE(json, path)\nScalar at a JSON path ('$.a.b').",
        ["OPENJSON"] = "OPENJSON(json, path)\nRows from a JSON array or object.",
    };

    private static readonly Dictionary<string, string> Sqlite = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DATE"] = "DATE(time, modifier, …)\nThe date as YYYY-MM-DD.",
        ["TIME"] = "TIME(time, modifier, …)\nThe time as HH:MM:SS.",
        ["DATETIME"] = "DATETIME(time, modifier, …)\nYYYY-MM-DD HH:MM:SS ('now', '+1 day'…).",
        ["STRFTIME"] = "STRFTIME('format', time, modifier, …)\nFormats a date ('%Y-%m-%d').",
        ["JULIANDAY"] = "JULIANDAY(time, modifier, …)\nJulian day number.",
        ["SUBSTR"] = "SUBSTR(text, start, length)\nPart of a text; start counts from 1.",
        ["INSTR"] = "INSTR(text, find)\nWhere find starts in text, 0 when absent.",
        ["TYPEOF"] = "TYPEOF(value)\nnull, integer, real, text or blob.",
        ["IIF"] = "IIF(condition, then, else)\nShort CASE expression.",
        ["PRINTF"] = "PRINTF('format', value, …)\nFormats values as text.",
        ["TOTAL"] = "TOTAL(expression) → real\nSum that gives 0.0 for no rows.",
        ["LAST_INSERT_ROWID"] = "LAST_INSERT_ROWID()\nRowid of the last insert on this connection.",
    };

    private static readonly Dictionary<string, string> MySql = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NOW"] = "NOW() → datetime\nCurrent date and time.",
        ["DATE_FORMAT"] = "DATE_FORMAT(date, 'format')\nFormats a date ('%Y-%m-%d').",
        ["DATE_ADD"] = "DATE_ADD(date, INTERVAL n unit)\nAdds an interval.",
        ["DATE_SUB"] = "DATE_SUB(date, INTERVAL n unit)\nSubtracts an interval.",
        ["DATEDIFF"] = "DATEDIFF(a, b) → int\nDays from b to a.",
        ["TIMESTAMPDIFF"] = "TIMESTAMPDIFF(unit, start, end)\nDifference in the given unit.",
        ["IF"] = "IF(condition, then, else)\nShort CASE expression.",
        ["GROUP_CONCAT"] = "GROUP_CONCAT(expression ORDER BY … SEPARATOR ',')\nJoins the values of a group.",
        ["CONCAT_WS"] = "CONCAT_WS(separator, text, …)\nJoins texts with a separator.",
        ["LAST_INSERT_ID"] = "LAST_INSERT_ID()\nLast AUTO_INCREMENT value of this connection.",
    };

    /// <summary>The signature and a one-line summary, or null for a function without notes.</summary>
    public static string? Describe(string name, DbKind kind)
    {
        var own = kind switch { DbKind.Postgres => Postgres, DbKind.SqlServer => SqlServer, DbKind.MySql => MySql, DbKind.Sqlite => Sqlite, _ => throw DbKinds.NotRelational(kind) };
        return own.GetValueOrDefault(name) ?? Common.GetValueOrDefault(name);
    }
}
