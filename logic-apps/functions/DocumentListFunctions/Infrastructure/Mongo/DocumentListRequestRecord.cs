using DocumentListFunctions.Domain;

namespace DocumentListFunctions.Infrastructure.Mongo;

public sealed class DocumentListRequestRecord
{
    public string RequestId { get; set; } = string.Empty;
    public string PolicyNumber { get; set; } = string.Empty;
    /// <summary>Pending | Complete | TimedOut</summary>
    public string Status { get; set; } = "Pending";
    public List<DocumentSummary> Documents { get; set; } = [];
    public bool PartialResult { get; set; }
    /// <summary>Set to true once the Artemis MQ send has been initiated. Used to prevent duplicate sends (C1 dedup fix).</summary>
    public bool MqSendInitiated { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}
