using System.Text.Json;
using DocumentListFunctions.Domain;
using Microsoft.Data.SqlClient;

namespace DocumentListFunctions.Infrastructure.Accumulator;

/// <summary>
/// SQL Server–backed accumulator repository. Faithful port of AccumulatorRepository from
/// dotnet-prs-appraisal, updated for the DocumentSummary domain type used in this project.
/// The won-gate pattern (CompletedAt IS NULL conditional UPDATE) is preserved verbatim.
/// </summary>
public sealed class AccumulatorRepository : IAccumulatorRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _connectionString;

    public AccumulatorRepository(string connectionString)
    {
        _connectionString = !string.IsNullOrWhiteSpace(connectionString)
            ? connectionString
            : throw new ArgumentException("A SQL connection string is required.", nameof(connectionString));
    }

    public async Task EnsureCreatedAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF OBJECT_ID(N'dbo.mf_list_headers', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.mf_list_headers
                (
                    RequestId NVARCHAR(200) NOT NULL CONSTRAINT PK_mf_list_headers PRIMARY KEY,
                    TotalExpected INT NOT NULL,
                    CompletedAt DATETIME2 NULL,
                    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_mf_list_headers_CreatedAt DEFAULT SYSUTCDATETIME()
                );
            END;

            IF OBJECT_ID(N'dbo.mf_list_parts', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.mf_list_parts
                (
                    RequestId NVARCHAR(200) NOT NULL,
                    SequenceNumber INT NOT NULL,
                    DocumentJson NVARCHAR(MAX) NOT NULL,
                    CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_mf_list_parts_CreatedAt DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT PK_mf_list_parts PRIMARY KEY (RequestId, SequenceNumber)
                );
            END;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task CreateListPartAsync(
        string requestId,
        int sequenceNumber,
        int totalExpected,
        DocumentSummary document,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentNullException.ThrowIfNull(document);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE dbo.mf_list_headers
            SET TotalExpected = CASE WHEN TotalExpected < @totalExpected THEN @totalExpected ELSE TotalExpected END
            WHERE RequestId = @requestId;

            IF @@ROWCOUNT = 0
            BEGIN
                BEGIN TRY
                    INSERT INTO dbo.mf_list_headers (RequestId, TotalExpected, CompletedAt)
                    VALUES (@requestId, @totalExpected, NULL);
                END TRY
                BEGIN CATCH
                    IF ERROR_NUMBER() NOT IN (2601, 2627)
                        THROW;
                    UPDATE dbo.mf_list_headers
                    SET TotalExpected = CASE WHEN TotalExpected < @totalExpected THEN @totalExpected ELSE TotalExpected END
                    WHERE RequestId = @requestId;
                END CATCH
            END;

            UPDATE dbo.mf_list_parts
            SET DocumentJson = @documentJson
            WHERE RequestId = @requestId
              AND SequenceNumber = @sequenceNumber;

            IF @@ROWCOUNT = 0
            BEGIN
                BEGIN TRY
                    INSERT INTO dbo.mf_list_parts (RequestId, SequenceNumber, DocumentJson)
                    VALUES (@requestId, @sequenceNumber, @documentJson);
                END TRY
                BEGIN CATCH
                    IF ERROR_NUMBER() NOT IN (2601, 2627)
                        THROW;
                    UPDATE dbo.mf_list_parts
                    SET DocumentJson = @documentJson
                    WHERE RequestId = @requestId
                      AND SequenceNumber = @sequenceNumber;
                END CATCH
            END;
            """;
        command.Parameters.AddWithValue("@requestId", requestId);
        command.Parameters.AddWithValue("@sequenceNumber", sequenceNumber);
        command.Parameters.AddWithValue("@totalExpected", totalExpected);
        command.Parameters.AddWithValue("@documentJson", JsonSerializer.Serialize(document, JsonOptions));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<(bool won, List<DocumentSummary> documents)> TryCompleteListAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var totalExpected = await GetListTotalExpectedAsync(connection, requestId, cancellationToken).ConfigureAwait(false);
        if (totalExpected <= 0)
            return (false, []);

        var receivedCount = await GetListPartCountAsync(connection, requestId, cancellationToken).ConfigureAwait(false);
        if (receivedCount < totalExpected)
            return (false, []);

        // Won-gate: atomically claims completion. Exactly one concurrent caller gets ModifiedCount = 1.
        await using var completeCommand = connection.CreateCommand();
        completeCommand.CommandText = """
            UPDATE dbo.mf_list_headers
            SET CompletedAt = SYSUTCDATETIME()
            WHERE RequestId = @requestId
              AND CompletedAt IS NULL;
            """;
        completeCommand.Parameters.AddWithValue("@requestId", requestId);

        var won = await completeCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        if (!won)
            return (false, []);

        return (true, await GetListDocumentsAsync(connection, requestId, cancellationToken).ConfigureAwait(false));
    }

    public async Task<List<DocumentSummary>> GetListDocumentsAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GetListDocumentsAsync(connection, requestId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(int totalExpected, int receivedCount, bool isComplete)> GetListStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT h.TotalExpected,
                   (SELECT COUNT(*) FROM dbo.mf_list_parts p WHERE p.RequestId = h.RequestId) AS ReceivedCount,
                   CASE WHEN h.CompletedAt IS NOT NULL THEN 1 ELSE 0 END AS IsComplete
            FROM dbo.mf_list_headers h
            WHERE h.RequestId = @requestId;
            """;
        command.Parameters.AddWithValue("@requestId", requestId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return (0, 0, false);

        return (
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2) == 1);
    }

    private async Task<SqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static async Task<int> GetListTotalExpectedAsync(SqlConnection connection, string requestId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TOP (1) TotalExpected FROM dbo.mf_list_headers WHERE RequestId = @requestId;";
        command.Parameters.AddWithValue("@requestId", requestId);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is int n ? n : Convert.ToInt32(value ?? 0);
    }

    private static async Task<int> GetListPartCountAsync(SqlConnection connection, string requestId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.mf_list_parts WHERE RequestId = @requestId;";
        command.Parameters.AddWithValue("@requestId", requestId);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is int n ? n : Convert.ToInt32(value ?? 0);
    }

    private static async Task<List<DocumentSummary>> GetListDocumentsAsync(
        SqlConnection connection,
        string requestId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DocumentJson
            FROM dbo.mf_list_parts
            WHERE RequestId = @requestId
            ORDER BY SequenceNumber;
            """;
        command.Parameters.AddWithValue("@requestId", requestId);

        var documents = new List<DocumentSummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var doc = JsonSerializer.Deserialize<DocumentSummary>(reader.GetString(0), JsonOptions);
            if (doc is not null)
                documents.Add(doc);
        }

        return documents;
    }
}
