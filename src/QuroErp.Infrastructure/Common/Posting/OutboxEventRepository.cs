using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Posting;

/// <summary>sys_outbox_event (posting-events.md): rows are only added, in the caller's transaction.</summary>
internal sealed class OutboxEventRepository : IOutboxEventRepository
{
    /// <summary>The payload JSON: camelCase names, values a document does not have left out.</summary>
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private const string Insert = """
        INSERT INTO sys_outbox_event (company_id, event_type, doc_type, doc_id, doc_no, event_dt, payload, created_by)
        VALUES (@CompanyId, @EventType, @DocType, @DocId, @DocNo, @EventDt, @Payload::jsonb, @CreatedBy)
        RETURNING id
        """;

    public Task<long> InsertAsync(
        PostingEvent postingEvent, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(Insert, companyId, new
        {
            postingEvent.EventType,
            postingEvent.DocType,
            postingEvent.DocId,
            postingEvent.DocNo,
            postingEvent.EventDt,
            Payload = JsonSerializer.Serialize(postingEvent.Payload, Json),
            CreatedBy = user,
        }, transaction, cancellationToken));
}
