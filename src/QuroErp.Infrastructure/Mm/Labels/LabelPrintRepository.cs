using System.Data;
using Dapper;
using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Application.Mm.Labels;

namespace QuroErp.Infrastructure.Mm.Labels;

/// <summary>Print rows of the signed-in company (TASK-CORE-098).</summary>
internal sealed class LabelPrintRepository : ILabelPrintRepository
{
    // MM-BR-919: one row per printed label
    private const string Insert = """
        INSERT INTO mm_label_print (company_id, label_type, ref_id, copies, output_kind, printer_name, printed_by, created_by, updated_by)
        VALUES (@CompanyId, @LabelType, @RefId, @Copies, @OutputKind, @PrinterName, @PrintedBy, @PrintedBy, @PrintedBy)
        """;

    public Task AddAsync(
        IReadOnlyList<LabelPrintRow> rows, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(Insert, companyId, rows, transaction, cancellationToken));
}
