using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Apache.NMS;
using Apache.NMS.ActiveMQ;
using DocumentListFunctions.Domain;
using DocumentListFunctions.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DocumentListFunctions.Infrastructure.Artemis;

/// <summary>
/// Adapted version of ArtemisListReplyListener from dotnet-prs-appraisal.
///
/// Key differences from the original:
///   - No NServiceBus dependency (no IMessageSession, no PublishOptions).
///   - Instead of publishing a MainframeAppraisalListPartReceivedEvent, each parsed reply part is
///     POSTed to the accumulator Function endpoint (POST /api/functions/mainframe/accumulator/part).
///   - Connection/reconnection/error-handling loop is identical to the original.
///   - Message parsing (ParseDocument) is identical to the original.
///
/// The original ArtemisListReplyListener in dotnet-prs-appraisal is NOT modified.
/// </summary>
public sealed partial class DocumentListArtemisReplyListener : BackgroundService
{
    private static readonly Regex SequenceRegex = SequenceLine();

    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<DocumentListArtemisReplyListener> _logger;

    public DocumentListArtemisReplyListener(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<DocumentListArtemisReplyListener> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            IConnection? connection = null;
            Apache.NMS.ISession? session = null;
            IMessageConsumer? consumer = null;

            try
            {
                var factory = new ConnectionFactory(GetBrokerUrl());
                connection = string.IsNullOrWhiteSpace(GetUser())
                    ? factory.CreateConnection()
                    : factory.CreateConnection(GetUser(), GetPassword());

                connection.Start();
                session = connection.CreateSession(AcknowledgementMode.AutoAcknowledge);
                consumer = session.CreateConsumer(session.GetQueue(GetReplyQueue()));

                _logger.LogInformation("Listening for Artemis list replies on {QueueName}.", GetReplyQueue());

                while (!stoppingToken.IsCancellationRequested)
                {
                    var message = consumer.Receive(TimeSpan.FromSeconds(1));
                    if (message is not ITextMessage textMessage)
                    {
                        await Task.Delay(100, stoppingToken).ConfigureAwait(false);
                        continue;
                    }

                    await ProcessMessageAsync(textMessage, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Artemis list reply listener failed. Retrying in 5 seconds.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
            finally
            {
                try { consumer?.Close(); } catch { }
                try { session?.Close(); } catch { }
                try { connection?.Close(); } catch { }
            }
        }
    }

    private async Task ProcessMessageAsync(ITextMessage message, CancellationToken cancellationToken)
    {
        var correlationId = message.NMSCorrelationID;
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            _logger.LogWarning("Skipping Artemis list reply without correlation id.");
            return;
        }

        var parsed = ParseDocument(message.Text);

        _logger.LogInformation(
            "EDA_FLOW MqListReply Mainframe -> MainframeListAggregator [EDA_IssuanceId={CorrelationId}, EDA_Event=EDA_FLOW, EDA_Stack=dotnet, EDA_Topic=APPRAISAL.LIST.REPLY, EDA_Direction=consumed]",
            correlationId);

        var body = new AccumulatorPartBody
        {
            RequestId = correlationId,
            SequenceNumber = parsed.Sequence,
            TotalExpected = parsed.Total,
            Document = new DocumentSummaryDto
            {
                DocumentId = parsed.Document.DocumentId,
                DocumentKey = parsed.Document.DocumentKey,
                SourceSystem = parsed.Document.SourceSystem,
                DocumentType = parsed.Document.DocumentType,
                DocumentName = parsed.Document.DocumentName,
                DocumentDate = parsed.Document.DocumentDate,
                PolicyNumber = parsed.Document.PolicyNumber,
                Status = parsed.Document.Status
            }
        };

        try
        {
            var client = _httpClientFactory.CreateClient("AccumulatorClient");
            var response = await client
                .PostAsJsonAsync("/api/functions/mainframe/accumulator/part", body, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to POST accumulator part for {CorrelationId} seq {Sequence}. Part may be lost.",
                correlationId, parsed.Sequence);
        }
    }

    private static (int Sequence, int Total, DocumentSummary Document) ParseDocument(string body)
    {
        var lines = body
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length == 0)
            throw new InvalidOperationException("Artemis list reply body was empty.");

        var match = SequenceRegex.Match(lines[0]);
        if (!match.Success)
            throw new InvalidOperationException($"Invalid list reply sequence header: '{lines[0]}'.");

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0) continue;
            values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        return (
            Sequence: int.Parse(match.Groups[1].Value),
            Total: int.Parse(match.Groups[2].Value),
            Document: new DocumentSummary
            {
                DocumentId = GetValue(values, "APPRAISAL_UID"),
                DocumentKey = GetValue(values, "DOCUMENTKEY"),
                SourceSystem = "Mainframe",
                DocumentType = GetValue(values, "DOCUMENTTYPE"),
                DocumentName = GetValue(values, "DOCUMENTNAME"),
                DocumentDate = GetValue(values, "APPRAISAL_DTE"),
                PolicyNumber = GetValue(values, "POLICY_QUOTE_NBR"),
                Status = "Available"
            });
    }

    private static string GetValue(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : string.Empty;

    private string GetBrokerUrl() => _configuration["Artemis:BrokerUrl"] ?? "activemq:tcp://activemq-artemis:61616";
    private string GetUser() => _configuration["Artemis:User"] ?? string.Empty;
    private string GetPassword() => _configuration["Artemis:Password"] ?? string.Empty;
    private string GetReplyQueue() => _configuration["Artemis:ListReplyQueue"] ?? "APPRAISAL.LIST.REPLY";

    [GeneratedRegex("^SEQUENCE=(\\d+) OF (\\d+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex SequenceLine();
}
