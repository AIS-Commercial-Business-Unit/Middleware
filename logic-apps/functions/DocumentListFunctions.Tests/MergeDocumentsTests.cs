using DocumentListFunctions.Domain;
using FluentAssertions;
using NUnit.Framework;

namespace DocumentListFunctions.Tests;

/// <summary>
/// Unit tests for DocumentMerger.Merge — the port of DocumentListSaga.MergeDocuments().
/// Tests verify the three business rules:
///   1. AtWork entries precede Mainframe entries in each group (AtWork wins on duplicate DocumentKey).
///   2. Grouping by DocumentKey is case-insensitive.
///   3. Final list is sorted by DocumentDate ascending.
/// </summary>
[TestFixture]
public sealed class MergeDocumentsTests
{
    private static DocumentSummary Doc(string key, string source, string date, string id = "") => new()
    {
        DocumentId = string.IsNullOrEmpty(id) ? $"{source}-{key}" : id,
        DocumentKey = key,
        SourceSystem = source,
        DocumentType = "Appraisal",
        DocumentName = $"{source} {key}",
        DocumentDate = date,
        PolicyNumber = "POL-TEST",
        Status = "Available"
    };

    [Test]
    public void Merge_NoDocuments_ReturnsEmptyList()
    {
        var result = DocumentMerger.Merge([], []);
        result.Should().BeEmpty();
    }

    [Test]
    public void Merge_OnlyAtWork_ReturnsSortedByDate()
    {
        var atWork = new List<DocumentSummary>
        {
            Doc("KEY-B", "AtWork", "2024-02-01"),
            Doc("KEY-A", "AtWork", "2024-01-01")
        };

        var result = DocumentMerger.Merge(atWork, []);

        result.Should().HaveCount(2);
        result[0].DocumentKey.Should().Be("KEY-A");
        result[1].DocumentKey.Should().Be("KEY-B");
    }

    [Test]
    public void Merge_OnlyMainframe_ReturnsSortedByDate()
    {
        var mainframe = new List<DocumentSummary>
        {
            Doc("KEY-B", "Mainframe", "2024-03-01"),
            Doc("KEY-A", "Mainframe", "2024-01-15")
        };

        var result = DocumentMerger.Merge([], mainframe);

        result.Should().HaveCount(2);
        result[0].DocumentKey.Should().Be("KEY-A");
        result[1].DocumentKey.Should().Be("KEY-B");
    }

    [Test]
    public void Merge_NoDuplicates_ReturnsBothSourcesSortedByDate()
    {
        var atWork = new List<DocumentSummary>
        {
            Doc("AW-KEY", "AtWork", "2024-02-01")
        };
        var mainframe = new List<DocumentSummary>
        {
            Doc("MF-KEY", "Mainframe", "2024-01-01")
        };

        var result = DocumentMerger.Merge(atWork, mainframe);

        result.Should().HaveCount(2);
        result[0].DocumentKey.Should().Be("MF-KEY");
        result[1].DocumentKey.Should().Be("AW-KEY");
    }

    [Test]
    public void Merge_DuplicateDocumentKey_AtWorkWins()
    {
        // Same DocumentKey in both sources — AtWork entry should be kept.
        var atWork = new List<DocumentSummary>
        {
            Doc("SHARED-KEY", "AtWork", "2024-02-01", "AW-ID-1")
        };
        var mainframe = new List<DocumentSummary>
        {
            Doc("SHARED-KEY", "Mainframe", "2024-02-01", "MF-ID-1")
        };

        var result = DocumentMerger.Merge(atWork, mainframe);

        result.Should().HaveCount(1);
        result[0].SourceSystem.Should().Be("AtWork");
        result[0].DocumentId.Should().Be("AW-ID-1");
    }

    [Test]
    public void Merge_DuplicateKeyIsCaseInsensitive_AtWorkWins()
    {
        var atWork = new List<DocumentSummary> { Doc("doc_riskid_i_test001", "AtWork", "2024-01-01", "AW-1") };
        var mainframe = new List<DocumentSummary> { Doc("DOC_RISKID_I_TEST001", "Mainframe", "2024-01-01", "MF-1") };

        var result = DocumentMerger.Merge(atWork, mainframe);

        result.Should().HaveCount(1);
        result[0].SourceSystem.Should().Be("AtWork");
    }

    [Test]
    public void Merge_MultipleDuplicates_AtWorkWinsOnEachSharedKey()
    {
        var atWork = new List<DocumentSummary>
        {
            Doc("KEY-1", "AtWork", "2024-03-01", "AW-1"),
            Doc("KEY-2", "AtWork", "2024-01-01", "AW-2")
        };
        var mainframe = new List<DocumentSummary>
        {
            Doc("KEY-1", "Mainframe", "2024-03-01", "MF-1"),
            Doc("KEY-3", "Mainframe", "2024-02-01", "MF-3")
        };

        var result = DocumentMerger.Merge(atWork, mainframe);

        result.Should().HaveCount(3);
        result.Select(d => d.DocumentKey).Should().BeEquivalentTo(["KEY-1", "KEY-2", "KEY-3"]);

        var key1Entry = result.Single(d => d.DocumentKey == "KEY-1");
        key1Entry.SourceSystem.Should().Be("AtWork");
        key1Entry.DocumentId.Should().Be("AW-1");
    }

    [Test]
    public void Merge_ResultIsSortedByDocumentDateAscending()
    {
        var atWork = new List<DocumentSummary>
        {
            Doc("KEY-C", "AtWork", "2024-03-15"),
            Doc("KEY-A", "AtWork", "2024-01-01")
        };
        var mainframe = new List<DocumentSummary>
        {
            Doc("KEY-B", "Mainframe", "2024-02-20"),
            Doc("KEY-D", "Mainframe", "2023-12-01")
        };

        var result = DocumentMerger.Merge(atWork, mainframe);

        result.Select(d => d.DocumentDate).Should().BeInAscendingOrder();
        result[0].DocumentDate.Should().Be("2023-12-01");
        result[3].DocumentDate.Should().Be("2024-03-15");
    }

    [Test]
    public void Merge_EmptyAtWork_MainframeDocumentsReturnedSorted()
    {
        var mainframe = new List<DocumentSummary>
        {
            Doc("KEY-Z", "Mainframe", "2024-06-01"),
            Doc("KEY-A", "Mainframe", "2024-01-01")
        };

        var result = DocumentMerger.Merge([], mainframe);

        result[0].DocumentDate.Should().Be("2024-01-01");
        result[1].DocumentDate.Should().Be("2024-06-01");
    }

    [Test]
    public void Merge_EmptyMainframe_AtWorkDocumentsReturnedSorted()
    {
        var atWork = new List<DocumentSummary>
        {
            Doc("KEY-B", "AtWork", "2024-05-01"),
            Doc("KEY-A", "AtWork", "2024-02-01")
        };

        var result = DocumentMerger.Merge(atWork, []);

        result[0].DocumentDate.Should().Be("2024-02-01");
        result[1].DocumentDate.Should().Be("2024-05-01");
    }
}
