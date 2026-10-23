using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiTools;

namespace OetLearner.Api.Services.AiAssistant.Tools;

/// <summary>
/// Read-only database query tool (admin only).
/// CRITICAL: Only allows SELECT statements. Rejects all DDL/DML.
/// Wraps execution in a transaction that is always rolled back for safety.
/// Returns results as JSON array (max 100 rows).
/// </summary>
public sealed class QueryDatabaseTool : IAiToolExecutor
{
    public string Code => "query_database";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "sql":{"type":"string","minLength":1,"maxLength":2000}
      },
      "required":["sql"],
      "additionalProperties":false
    }
    """;

    private static int MaxRows => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftToolQueryMaxRows.Value;
    private static int TimeoutSeconds => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftToolQueryTimeoutSeconds.Value;

    /// <summary>
    /// SQL keywords that indicate mutation/DDL. These are blocked unconditionally.
    /// </summary>
    private static readonly string[] ForbiddenKeywords =
    {
        "INSERT", "UPDATE", "DELETE", "DROP", "ALTER", "TRUNCATE", "CREATE",
        "EXEC", "EXECUTE", "GRANT", "REVOKE", "MERGE", "CALL", "INTO"
    };

    private readonly LearnerDbContext _db;
    private readonly ILogger<QueryDatabaseTool> _logger;

    public QueryDatabaseTool(LearnerDbContext db, ILogger<QueryDatabaseTool> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        var sql = args.GetProperty("sql").GetString()!.Trim();
        // A trailing terminator belongs to one statement. Remove exactly one
        // before wrapping the SELECT as a subquery; chained statements still fail.
        if (sql.EndsWith(';')) sql = sql[..^1].TrimEnd();

        // Validate: must start with SELECT (case-insensitive)
        if (!sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            return new AiToolExecutionResult(
                AiToolOutcome.RbacDenied, null, "not_select",
                "Only SELECT statements are allowed.");
        }

        // Validate: check for forbidden keywords anywhere in the query
        var upperSql = sql.ToUpperInvariant();
        foreach (var keyword in ForbiddenKeywords)
        {
            // Use word-boundary matching to avoid false positives like "UPDATED_AT"
            if (Regex.IsMatch(upperSql, $@"\b{keyword}\b"))
            {
                return new AiToolExecutionResult(
                    AiToolOutcome.RbacDenied, null, "forbidden_keyword",
                    $"SQL contains forbidden keyword: {keyword}. Only read-only SELECT statements are allowed.");
            }
        }

        // Reject multiple statements (semicolons outside strings suggest chaining)
        var withoutStrings = Regex.Replace(sql, @"'[^']*'", ""); // strip string literals
        if (withoutStrings.Contains(';'))
        {
            return new AiToolExecutionResult(
                AiToolOutcome.RbacDenied, null, "multiple_statements",
                "Multiple SQL statements are not allowed.");
        }

        // The connection MUST be closed here even on the success path (owner directive 2026-10-09).
        //
        // `GetDbConnection()` returns the SAME connection EF uses, and EF tracks its own opened
        // count. A manual OpenAsync here does not increment that count, so if we opened without
        // closing, EF still believed the connection was closed and tried to open it again on the
        // next SaveChangesAsync in the same turn - producing "Connection already open" for every
        // remaining tool call and query in that turn. Symptom seen in production 2026-10-09.
        //
        // CodebaseRetriever does this correctly in both of its raw paths; this tool did not, which
        // is why the leak was invisible until the admin chatbot used query_database.
        var connection = _db.Database.GetDbConnection();
        var openedHere = false;
        try
        {
            if (connection.State != System.Data.ConnectionState.Open)
            {
                await connection.OpenAsync(ct);
                openedHere = true;
            }

            // Use a transaction that we will ALWAYS roll back
            await using var transaction = await connection.BeginTransactionAsync(ct);
            try
            {
                // Belt-and-suspenders on top of the keyword blocklist above: this makes
                // Postgres itself reject anything with side effects (including
                // nextval()/setval() sequence advances, which are NOT undone by the
                // rollback below) instead of relying on enumerating dangerous functions.
                await using (var readOnlyGuard = connection.CreateCommand())
                {
                    readOnlyGuard.Transaction = transaction;
                    readOnlyGuard.CommandText = "SET TRANSACTION READ ONLY";
                    await readOnlyGuard.ExecuteNonQueryAsync(ct);
                }

                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"SELECT * FROM ({sql}) AS __q LIMIT {MaxRows}";
                command.CommandTimeout = TimeoutSeconds;

                await using var reader = await command.ExecuteReaderAsync(ct);

                var results = new List<Dictionary<string, object?>>();
                var columnNames = new List<string>();

                for (var i = 0; i < reader.FieldCount; i++)
                {
                    columnNames.Add(reader.GetName(i));
                }

                while (await reader.ReadAsync(ct) && results.Count < MaxRows)
                {
                    var row = new Dictionary<string, object?>();
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        row[columnNames[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    }
                    results.Add(row);
                }

                return new AiToolExecutionResult(
                    AiToolOutcome.Success,
                    ToJson(new
                    {
                        rowCount = results.Count,
                        columns = columnNames,
                        rows = results,
                        truncated = results.Count >= MaxRows
                    }));
            }
            finally
            {
                // ALWAYS roll back — this tool is read-only by design
                await transaction.RollbackAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            return new AiToolExecutionResult(
                AiToolOutcome.ProviderError, null, "timeout",
                "Query execution timed out.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "QueryDatabaseTool execution error for SQL: {Sql}", sql[..Math.Min(sql.Length, 100)]);
            return new AiToolExecutionResult(
                AiToolOutcome.ProviderError, null, "execution_error",
                $"Query failed: {ex.Message}");
        }
        finally
        {
            // Only close what we opened. If the connection was already open when we arrived (the
            // request-scoped context owns it), closing it here would break the rest of the turn.
            if (openedHere && connection.State == System.Data.ConnectionState.Open)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static JsonElement ToJson(object payload) =>
        JsonDocument.Parse(JsonSerializer.Serialize(payload)).RootElement.Clone();
}
