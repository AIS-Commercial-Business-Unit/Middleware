using DocumentListFunctions.Domain;

namespace DocumentListFunctions.Infrastructure.Mongo;

public interface IDocumentListRequestRepository
{
    Task CreateAsync(string requestId, string policyNumber, CancellationToken cancellationToken = default);
    Task<DocumentListRequestRecord?> FindAsync(string requestId, CancellationToken cancellationToken = default);
    Task CompleteAsync(string requestId, List<DocumentSummary> documents, bool partialResult, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically sets MqSendInitiated = true for a request that currently has it false.
    /// Returns true if this caller won (was the one to set it), false if it was already set.
    /// Used for C1 dedup: prevents duplicate Artemis MQ sends if the orchestrator retries.
    /// </summary>
    Task<bool> TrySetMqSendInitiatedAsync(string requestId, CancellationToken cancellationToken = default);
}
