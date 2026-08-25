namespace DocumentListFunctions.Domain;

/// <summary>
/// Port of DocumentListSaga.MergeDocuments() — faithfully preserves the exact merge/dedupe/sort rules:
///   1. Concatenate AtWork first, then Mainframe (so AtWork entries appear first in each group).
///   2. Group by DocumentKey (case-insensitive).
///   3. Take group.First() — AtWork wins on duplicates because its entries are concatenated first.
///   4. Order by DocumentDate ascending.
/// </summary>
public static class DocumentMerger
{
    public static List<DocumentSummary> Merge(
        IEnumerable<DocumentSummary> atWorkDocuments,
        IEnumerable<DocumentSummary> mainframeDocuments)
    {
        return atWorkDocuments
            .Concat(mainframeDocuments)
            .GroupBy(doc => doc.DocumentKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(doc => doc.DocumentDate)
            .ToList();
    }
}
