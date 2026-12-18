using System.Data;
using Dapper;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.DocumentConfirm;

/// <summary>
/// The confirm status of sd_sales_order, sd_shipment, mm_goods_receipt and mm_supplier_invoice (Schema 0451, document-state.md 1).
/// The table name comes from a fixed list, never from a request.
/// </summary>
internal sealed class DocumentConfirmRepository : IDocumentConfirmRepository
{
    // BC-BR-605: DR → CF with the last confirmation; only a draft of the company changes
    private const string MarkConfirmed = """
        UPDATE {0}
        SET confirm_status = 'CF', confirmed_at = now(), confirmed_by = @User, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND confirm_status = 'DR'
        """;

    private const string SelectBusinessPlace = "SELECT business_place_id FROM {0} WHERE company_id = @CompanyId AND id = @Id";

    public async Task<bool> MarkConfirmedAsync(
        ConfirmableDocument document, long id, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Sql(MarkConfirmed, document), companyId, new { Id = id, User = user }, transaction, cancellationToken)) == 1;

    public Task<long?> FindBusinessPlaceIdAsync(
        ConfirmableDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long?>(CompanySql.Command(
            Sql(SelectBusinessPlace, document), companyId, new { Id = id }, transaction, cancellationToken));

    private static string Sql(string format, ConfirmableDocument document) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Table(document));

    private static string Table(ConfirmableDocument document) => document switch
    {
        ConfirmableDocument.SalesOrder => "sd_sales_order",
        ConfirmableDocument.Shipment => "sd_shipment",
        ConfirmableDocument.GoodsReceipt => "mm_goods_receipt",
        ConfirmableDocument.SupplierInvoice => "mm_supplier_invoice",
        _ => throw new ArgumentOutOfRangeException(nameof(document), document, null),
    };
}
