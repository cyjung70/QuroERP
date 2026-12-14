using Microsoft.AspNetCore.Mvc;
using QuroErp.Contracts.Common;

namespace QuroErp.Api.Common;

/// <summary>
/// The answer of a list API's <c>.xlsx</c> route (screen-templates.md 2 "엑셀"): the sheet of <c>IListExcel</c> as a download named
/// after the list.
/// </summary>
public static class ListExcelResults
{
    /// <param name="controller">The list controller.</param>
    /// <param name="content">The sheet of every row of the search conditions.</param>
    /// <param name="name">File name without the extension, e.g. <c>sales-orders</c>.</param>
    public static FileContentResult ListXlsx(this ControllerBase controller, byte[] content, string name) =>
        controller.File(content, ListExport.XlsxContentType, name + ListExport.XlsxSuffix);
}
