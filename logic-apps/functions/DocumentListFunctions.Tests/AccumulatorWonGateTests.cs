using DocumentListFunctions.Domain;
using DocumentListFunctions.Infrastructure.Accumulator;
using FluentAssertions;
using NUnit.Framework;

namespace DocumentListFunctions.Tests;

/// <summary>
/// Unit tests for the accumulator won-gate semantics.
/// Uses an InMemoryAccumulatorRepository that implements the same conditional-update semantics as the
/// SQL Server version (CompletedAt IS NULL guard) using a lock + flag.
///
/// Tests verify:
///   1. Parts are stored idempotently (duplicate sequence numbers update in place).
///   2. TryCompleteListAsync returns (false, []) until all parts have arrived.
///   3. Exactly one concurrent caller wins (receives won=true) when count reaches totalExpected.
///   4. Subsequent calls to TryCompleteListAsync return (false, []) after the gate has fired.
///   5. GetListDocumentsAsync returns whatever parts are available (timeout path).
/// </summary>
[TestFixture]
public sealed class AccumulatorWonGateTests
{
    private IAccumulatorRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _repository = new InMemoryAccumulatorRepository();
    }

    private static DocumentSummary Doc(string key) => new()
    {
        DocumentId = $"ID-{key}",
        DocumentKey = key,
        SourceSystem = "Mainframe",
        DocumentType = "Appraisal",
        DocumentName = $"Document {key}",
        DocumentDate = "2024-01-01",
        PolicyNumber = "POL-TEST",
        Status = "Available"
    };

    [Test]
    public async Task TryCompleteListAsync_NotAllPartsArrived_ReturnsFalse()
    {
        const string requestId = "req-001";

        await _repository.CreateListPartAsync(requestId, 1, 3, Doc("KEY-1"));

        var (won, docs) = await _repository.TryCompleteListAsync(requestId);

        won.Should().BeFalse();
        docs.Should().BeEmpty();
    }

    [Test]
    public async Task TryCompleteListAsync_AllPartsArrived_ReturnsWonTrue()
    {
        const string requestId = "req-002";

        await _repository.CreateListPartAsync(requestId, 1, 2, Doc("KEY-A"));
        await _repository.CreateListPartAsync(requestId, 2, 2, Doc("KEY-B"));

        var (won, docs) = await _repository.TryCompleteListAsync(requestId);

        won.Should().BeTrue();
        docs.Should().HaveCount(2);
    }

    [Test]
    public async Task TryCompleteListAsync_CalledAgainAfterWin_ReturnsFalse()
    {
        const string requestId = "req-003";

        await _repository.CreateListPartAsync(requestId, 1, 1, Doc("KEY-1"));
        var (firstWon, _) = await _repository.TryCompleteListAsync(requestId);
        var (secondWon, _) = await _repository.TryCompleteListAsync(requestId);

        firstWon.Should().BeTrue();
        secondWon.Should().BeFalse("the gate can only be won once");
    }

    [Test]
    public async Task TryCompleteListAsync_ConcurrentCalls_ExactlyOneWins()
    {
        const string requestId = "req-004";
        const int totalParts = 5;

        for (var i = 1; i <= totalParts; i++)
            await _repository.CreateListPartAsync(requestId, i, totalParts, Doc($"KEY-{i}"));

        // Simulate 10 concurrent TryComplete calls (all parts are already in).
        var tasks = Enumerable.Range(0, 10)
            .Select(_ => _repository.TryCompleteListAsync(requestId))
            .ToList();

        var results = await Task.WhenAll(tasks);

        var winners = results.Where(r => r.won).ToList();
        winners.Should().HaveCount(1, "exactly one caller should win the gate");
        winners[0].documents.Should().HaveCount(totalParts);
    }

    [Test]
    public async Task CreateListPartAsync_DuplicateSequenceNumber_IsIdempotent()
    {
        const string requestId = "req-005";

        var doc1 = Doc("KEY-1");
        var doc1Updated = Doc("KEY-1-updated");
        doc1Updated.DocumentId = "ID-KEY-1-updated";

        await _repository.CreateListPartAsync(requestId, 1, 2, doc1);
        await _repository.CreateListPartAsync(requestId, 1, 2, doc1Updated); // re-delivery of same sequence
        await _repository.CreateListPartAsync(requestId, 2, 2, Doc("KEY-2"));

        var (won, docs) = await _repository.TryCompleteListAsync(requestId);

        won.Should().BeTrue();
        docs.Should().HaveCount(2, "duplicate sequence should not create a new row");
        docs[0].DocumentId.Should().Be("ID-KEY-1-updated", "duplicate upsert should overwrite");
    }

    [Test]
    public async Task GetListDocumentsAsync_BeforeCompletion_ReturnsAvailableParts()
    {
        const string requestId = "req-006";

        await _repository.CreateListPartAsync(requestId, 1, 3, Doc("KEY-1"));
        await _repository.CreateListPartAsync(requestId, 2, 3, Doc("KEY-2"));
        // part 3 not yet arrived

        var docs = await _repository.GetListDocumentsAsync(requestId);

        docs.Should().HaveCount(2, "returns whatever parts have arrived, timeout path does not require completion");
    }

    [Test]
    public async Task GetListStatusAsync_ReflectsReceivedAndExpected()
    {
        const string requestId = "req-007";

        await _repository.CreateListPartAsync(requestId, 1, 4, Doc("KEY-1"));
        await _repository.CreateListPartAsync(requestId, 2, 4, Doc("KEY-2"));

        var (totalExpected, receivedCount, isComplete) = await _repository.GetListStatusAsync(requestId);

        totalExpected.Should().Be(4);
        receivedCount.Should().Be(2);
        isComplete.Should().BeFalse();
    }

    [Test]
    public async Task GetListStatusAsync_AfterWin_IsCompleteTrue()
    {
        const string requestId = "req-008";

        await _repository.CreateListPartAsync(requestId, 1, 1, Doc("KEY-1"));
        await _repository.TryCompleteListAsync(requestId);

        var (_, _, isComplete) = await _repository.GetListStatusAsync(requestId);

        isComplete.Should().BeTrue();
    }
}

/// <summary>
/// In-memory accumulator repository that faithfully models the SQL won-gate semantics:
/// CompletedAt IS NULL check is represented by a volatile bool with interlocked compare-and-set.
/// Parts are stored in a dictionary keyed by (requestId, sequenceNumber) — upsert semantics.
/// </summary>
internal sealed class InMemoryAccumulatorRepository : IAccumulatorRepository
{
    private readonly object _lock = new();

    private readonly Dictionary<string, (int totalExpected, bool completed)> _headers = new();
    private readonly Dictionary<(string requestId, int sequenceNumber), DocumentSummary> _parts = new();

    public Task EnsureCreatedAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task CreateListPartAsync(
        string requestId,
        int sequenceNumber,
        int totalExpected,
        DocumentSummary document,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (!_headers.TryGetValue(requestId, out var header))
                _headers[requestId] = (totalExpected, false);
            else if (totalExpected > header.totalExpected)
                _headers[requestId] = (totalExpected, header.completed);

            _parts[(requestId, sequenceNumber)] = document;
        }

        return Task.CompletedTask;
    }

    public Task<(bool won, List<DocumentSummary> documents)> TryCompleteListAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (!_headers.TryGetValue(requestId, out var header))
                return Task.FromResult((false, new List<DocumentSummary>()));

            var received = _parts.Keys.Count(k => k.requestId == requestId);
            if (received < header.totalExpected)
                return Task.FromResult((false, new List<DocumentSummary>()));

            if (header.completed)
                return Task.FromResult((false, new List<DocumentSummary>()));

            // Won-gate: mark complete atomically within the lock.
            _headers[requestId] = (header.totalExpected, true);

            var docs = _parts
                .Where(kvp => kvp.Key.requestId == requestId)
                .OrderBy(kvp => kvp.Key.sequenceNumber)
                .Select(kvp => kvp.Value)
                .ToList();

            return Task.FromResult((true, docs));
        }
    }

    public Task<List<DocumentSummary>> GetListDocumentsAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var docs = _parts
                .Where(kvp => kvp.Key.requestId == requestId)
                .OrderBy(kvp => kvp.Key.sequenceNumber)
                .Select(kvp => kvp.Value)
                .ToList();

            return Task.FromResult(docs);
        }
    }

    public Task<(int totalExpected, int receivedCount, bool isComplete)> GetListStatusAsync(
        string requestId,
        CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (!_headers.TryGetValue(requestId, out var header))
                return Task.FromResult((0, 0, false));

            var received = _parts.Keys.Count(k => k.requestId == requestId);
            return Task.FromResult((header.totalExpected, received, header.completed));
        }
    }
}
