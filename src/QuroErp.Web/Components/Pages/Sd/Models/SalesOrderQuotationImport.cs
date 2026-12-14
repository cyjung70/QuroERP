using QuroErp.Contracts.Sd.SalesOrders;

namespace QuroErp.Web.Components.Pages.Sd.Models;

/// <summary>
/// A quotation line in the sales order's "Import quotation" dialog (SD-BR-657, SD-BR-658). Available is the remaining qty less what
/// unsaved lines of the order already took from it; Qty is what this import takes, Available by default.
/// </summary>
public sealed class QuotationImportRow
{
    public required OpenQuotationLineDto Line { get; init; }

    /// <summary>What the order can still take: the remaining qty less the unsaved order lines linked to the quotation line.</summary>
    public decimal Available { get; init; }

    public bool Picked { get; set; }

    public decimal? Qty { get; set; }

    /// <summary>A picked row takes more than 0 and at most what is available (SD-BR-657, SD-E-657 on the server).</summary>
    public bool IsValid => !Picked || (Qty is { } qty && qty > 0 && qty <= Available);

    /// <summary>
    /// The rows of the open quotation lines with quantity left once the unsaved lines of the order are counted. Saved order lines are
    /// already in the converted qty (SD-BR-658).
    /// </summary>
    public static IReadOnlyList<QuotationImportRow> Rows(IEnumerable<OpenQuotationLineDto> open, IEnumerable<SalesOrderLine> orderLines)
    {
        var taken = orderLines
            .Where(l => l.Id == 0 && l.QuotationLineId is not null)
            .GroupBy(l => l.QuotationLineId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.SoQty ?? 0m));
        return [.. open
            .Select(l => new QuotationImportRow { Line = l, Available = l.RemainingQty - taken.GetValueOrDefault(l.QuotationLineId) })
            .Where(r => r.Available > 0)
            .Select(r =>
            {
                r.Qty = r.Available;
                return r;
            })];
    }

    /// <summary>
    /// The new order line of a picked row: the quotation line's item, price, discount code and rate and tax code as they are
    /// (SD-BR-657), linked by QuotationLineId.
    /// </summary>
    public SalesOrderLine ToOrderLine(IReadOnlyDictionary<long, string> taxCodes) => new()
    {
        ItemId = Line.ItemId,
        ItemCd = Line.ItemCd,
        ItemName = Line.ItemName,
        Unit = Line.Unit,
        SoQty = Qty,
        SoPrc = Line.Prc,
        DcCd = Line.DcCd,
        DcRate = Line.DcRate,
        TaxCodeId = Line.TaxCodeId,
        TaxCode = taxCodes.GetValueOrDefault(Line.TaxCodeId),
        QuotationLineId = Line.QuotationLineId,
    };
}
