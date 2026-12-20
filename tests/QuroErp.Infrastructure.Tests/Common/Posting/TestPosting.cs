using System.Text.Json;
using Dapper;
using Npgsql;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Infrastructure.Tests.Common.Auth;

namespace QuroErp.Infrastructure.Tests.Common.Posting;

/// <summary>The Community posting event writer on the test schema, for services built by hand, and its rows (TASK-CORE-084).</summary>
internal static class TestPosting
{
    public static IPostingEventPublisher Publisher(this AuthSchemaFixture db, ICompanyContext? company = null) =>
        new OutboxPostingEventPublisher(db.Get<IOutboxEventRepository>(), db.Get<IPostingReferenceRepository>(), company ?? db.Company);

    public static ISalesInvoicePostingRepository SalesDocuments(this AuthSchemaFixture db) => db.Get<ISalesInvoicePostingRepository>();

    /// <summary>The events of a document in the order they were written.</summary>
    public static async Task<IReadOnlyList<OutboxRow>> OutboxAsync(this AuthSchemaFixture db, string docType, long docId)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<OutboxRow>("""
            SELECT id, company_id, event_type, doc_type, doc_id, doc_no, event_dt, payload::text AS payload, processed_at, created_by
            FROM sys_outbox_event
            WHERE doc_type = @DocType AND doc_id = @DocId
            ORDER BY id
            """, new { DocType = docType, DocId = docId })];
    }
}

/// <summary>A sys_outbox_event row; Json reads its payload.</summary>
internal sealed record OutboxRow(
    long Id, long CompanyId, string EventType, string DocType, long DocId, string DocNo, DateOnly EventDt, string Payload,
    DateTime? ProcessedAt, string CreatedBy)
{
    public JsonElement Json => JsonDocument.Parse(Payload).RootElement;

    public decimal? Decimal(string name) => Json.TryGetProperty(name, out var value) ? value.GetDecimal() : null;

    public IReadOnlyList<JsonElement> Array(string name) => [.. Json.GetProperty(name).EnumerateArray()];

    /// <summary>The payload lines of the given txItem codes (posting-events.md 5.1), in order.</summary>
    public IReadOnlyList<JsonElement> Lines(params string[] txItems) =>
        [.. Array("lines").Where(l => txItems.Contains(l.GetProperty("txItem").GetString()))];

    /// <summary>The sum of the movements' amounts (base currency cost).</summary>
    public decimal MovementAmount => Array("movements").Sum(m => m.GetProperty("amount").GetDecimal());

    /// <summary>The sum of the movements' quantities.</summary>
    public decimal MovementQty => Array("movements").Sum(m => m.GetProperty("qty").GetDecimal());
}

/// <summary>Reads the common fields of a payload line (posting-events.md 5.1).</summary>
internal static class PostingLineJson
{
    /// <summary>sourceDocType, sourceDocId, sourceDocNo and sourceLineId.</summary>
    public static (string? DocType, long? DocId, string? DocNo, long? LineId) Source(this JsonElement line) => (
        line.GetProperty("sourceDocType").GetString(),
        line.TryGetProperty("sourceDocId", out var id) ? id.GetInt64() : null,
        line.TryGetProperty("sourceDocNo", out var no) ? no.GetString() : null,
        line.GetProperty("sourceLineId").ValueKind == JsonValueKind.Null ? null : line.GetProperty("sourceLineId").GetInt64());

    public static decimal? Decimal(this JsonElement line, string name) => line.TryGetProperty(name, out var value) ? value.GetDecimal() : null;

    public static long? Long(this JsonElement line, string name) => line.TryGetProperty(name, out var value) ? value.GetInt64() : null;
}
