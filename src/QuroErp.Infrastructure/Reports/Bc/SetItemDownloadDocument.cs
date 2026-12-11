using System.Globalization;
using QuroErp.Application.Bc.SetItems;
using QuroErp.Application.Common.Printing;

namespace QuroErp.Infrastructure.Reports.Bc;

/// <summary>Set item download as one XLSX sheet: the set code condition, then every row of the conditions (SD-BR-510).</summary>
public sealed class SetItemDownloadDocument(IExcelWriter excel) : ISetItemDownloadDocument
{
    public byte[] Excel(SetItemDownloadPrint print, CultureInfo culture)
    {
        string T(string key) => PrintText.Get(key, culture);
        ExcelField[] fields = [new(T("Print.SetItemDownload.ItemCdCondition"), print.ItemCd)];
        ExcelColumn[] columns =
        [
            new(T("Print.SetItemDownload.SetItemCd")), new(T("Print.SetItemDownload.Seq")), new(T("Print.SetItemDownload.ItemCd")),
            new(T("Print.SetItemDownload.ItemName")), new(T("Print.SetItemDownload.Unit")), new(T("Print.SetItemDownload.Qty"), print.QtyDecimals),
        ];
        var rows = print.Rows
            .Select(r => (IReadOnlyList<object?>)[r.SetItemCd, r.Seq, r.ItemCd, r.ItemName, r.Unit, r.Qty])
            .ToList();
        return excel.Write(new ExcelSheet(T("Print.SetItemDownload.Title"), fields, columns, rows));
    }
}
