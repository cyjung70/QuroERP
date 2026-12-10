namespace QuroErp.Domain.Mm.Reports;

/// <summary>
/// A vendor of the vendor center (MM-BR-977). CurrencyCode is the vendor's currency, null for the base currency (BC-BR-415).
/// </summary>
public sealed record VendorCenterVendor(long VendorId, string VName, string? CurrencyCode);

/// <summary>
/// A supplier invoice or Debit Memo (Type DM, negative) of a vendor with its current balance (MM-BR-755). Status VO is void.
/// </summary>
public sealed record VendorCenterInvoice(long VendorId, string Type, string Status, string CurrencyCode, decimal BalAmt)
{
    public const string VoidStatus = "VO";

    public bool IsVoid => Status == VoidStatus;
}

/// <summary>A vendor's amount due in one document currency (MM-BR-977, MM-BR-981).</summary>
public sealed record VendorCenterRow(long VendorId, string VName, string CurrencyCode, decimal AmtDue);

/// <summary>Vendor center (MM-UC-026): every vendor of the conditions with its current amount due (MM-BR-977, MM-BR-971).</summary>
public static class VendorCenterReport
{
    /// <summary>
    /// MM-BR-977: a row per vendor and document currency with the sum of the current balances (bal_amt) of its supplier invoices,
    /// Debit Memos included and void ones left out (MM-BR-971), by vendor name then currency. A vendor whose balances are 0 in
    /// every currency still shows, with one row of 0 in its own currency (the base currency without one).
    /// </summary>
    public static IReadOnlyList<VendorCenterRow> Rows(
        IEnumerable<VendorCenterVendor> vendors, IEnumerable<VendorCenterInvoice> invoices, string baseCurrencyCode)
    {
        var byVendor = invoices.Where(i => !i.IsVoid).ToLookup(i => i.VendorId);
        var rows = new List<VendorCenterRow>();
        foreach (var vendor in vendors.OrderBy(v => v.VName, StringComparer.Ordinal).ThenBy(v => v.VendorId))
        {
            var due = byVendor[vendor.VendorId]
                .GroupBy(i => i.CurrencyCode, StringComparer.Ordinal)
                .Select(g => (CurrencyCode: g.Key, AmtDue: g.Sum(i => i.BalAmt)))
                .Where(c => c.AmtDue != 0)
                .OrderBy(c => c.CurrencyCode, StringComparer.Ordinal)
                .ToList();
            if (due.Count == 0)
            {
                var currency = string.IsNullOrWhiteSpace(vendor.CurrencyCode) ? baseCurrencyCode : vendor.CurrencyCode;
                rows.Add(new(vendor.VendorId, vendor.VName, currency, 0m));
                continue;
            }
            rows.AddRange(due.Select(c => new VendorCenterRow(vendor.VendorId, vendor.VName, c.CurrencyCode, c.AmtDue)));
        }
        return rows;
    }
}
