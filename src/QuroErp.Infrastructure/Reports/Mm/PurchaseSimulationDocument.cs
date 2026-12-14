using System.Globalization;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseSimulations;
using QuroErp.Contracts.Mm.PurchaseSimulations;

namespace QuroErp.Infrastructure.Reports.Mm;

/// <summary>Purchase simulation source list as one XLSX sheet, the grid columns in screen order (MM-BR-509).</summary>
public sealed class PurchaseSimulationDocument(IExcelWriter excel) : IPurchaseSimulationDocument
{
    /// <summary>Resource keys of the quantity columns after the item code, in grid order.</summary>
    public static IReadOnlyList<string> QtyKeys { get; } =
    [
        "Print.PurchaseSimulation.M2Qty", "Print.PurchaseSimulation.M1Qty", "Print.PurchaseSimulation.M0Qty",
        "Print.PurchaseSimulation.SalesTotalQty", "Print.PurchaseSimulation.OpenSoQty", "Print.PurchaseSimulation.OpenPoQty",
        "Print.PurchaseSimulation.RopQty", "Print.PurchaseSimulation.OffsetRopQty", "Print.PurchaseSimulation.OnhandQty",
        "Print.PurchaseSimulation.DiffQty", "Print.PurchaseSimulation.EstimatedPoQty",
    ];

    public byte[] Excel(IReadOnlyList<PurchaseSimulationSourceDto> rows, int qtyDecimals, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        ExcelColumn[] columns =
        [
            new(T("Print.PurchaseSimulation.ItemCd")), new(T("Print.PurchaseSimulation.ItemName")),
            .. QtyKeys.Select(k => new ExcelColumn(T(k), qtyDecimals)),
        ];
        var lines = rows
            .Select(r => (IReadOnlyList<object?>)
                [r.ItemCd, r.ItemName, r.M2Qty, r.M1Qty, r.M0Qty, r.SalesTotalQty, r.OpenSoQty, r.OpenPoQty, r.RopQty, r.OffsetRopQty, r.OnhandQty,
                 r.DiffQty, r.EstimatedPoQty])
            .ToList();
        return excel.Write(new ExcelSheet(T("Print.PurchaseSimulation.Title"), [], columns, lines));
    }
}
