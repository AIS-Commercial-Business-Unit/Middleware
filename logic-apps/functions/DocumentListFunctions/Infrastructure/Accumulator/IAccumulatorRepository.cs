using DocumentListFunctions.Domain;

namespace DocumentListFunctions.Infrastructure.Accumulator;

public interface IAccumulatorRepository
{
    Task EnsureCreatedAsync(CancellationToken cancellationToken = default);

    Task CreateListPartAsync(
        string requestId,
        int sequenceNumber,
        int totalExpected,
        DocumentSummary document,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Won-gate: atomically marks the list as complete (CompletedAt IS NULL guard) and returns all parts.
    /// Returns (won: true, documents) for exactly one concurrent caller when all parts have arrived.
    /// All other callers (including duplicate/concurrent) receive (won: false, []).
    /// </summary>
    Task<(bool won, List<DocumentSummary> documents)> TryCompleteListAsync(
        string requestId,
        CancellationToken cancellationToken = default);

    /// <summary>Returns whatever parts have been stored for the request (used by the timeout path and status endpoint).</summary>
    Task<List<DocumentSummary>> GetListDocumentsAsync(
        string requestId,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the completion status: how many parts are expected vs. received, and whether the won-gate has fired.</summary>
    Task<(int totalExpected, int receivedCount, bool isComplete)> GetListStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default);
}
