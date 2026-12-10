using System.Data;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Application.Sd.Customers;

/// <summary>
/// A bc_customer row with the sum of its invoice and Credit Memo balances (SD-BR-308) and the code of its tax code. Values the
/// legacy data left empty are null.
/// </summary>
public sealed record CustomerRow(
    long Id,
    string CName,
    CustomerFields Fields,
    decimal BalAmt,
    string? TaxCode,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset UpdatedAt,
    string UpdatedBy);

/// <summary>List conditions as given by the caller; the repository escapes LIKE wildcards.</summary>
public sealed record CustomerSearch(string? CName, string? ValidFlag, int Offset, int Limit);

/// <summary>A stored exemption certificate of a customer (sd_customer_tax_exemption).</summary>
public sealed record CustomerTaxExemptionRow(long Id, TaxExemptionCertificate Certificate, DateTimeOffset UpdatedAt);

/// <summary>
/// A customer's sales orders, shipments, invoices and Credit Memos, receipts and opening balances (SD-BR-313). Void documents count.
/// </summary>
public sealed record CustomerDocumentCounts(int SalesOrders, int Shipments, int Invoices, int Receipts, int OpeningBalances);

public interface ICustomerRepository
{
    /// <param name="forUpdate">Lock the customer row until the transaction ends.</param>
    Task<CustomerRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Matching customers in name order, and the number of all matches.</summary>
    Task<(IReadOnlyList<CustomerRow> Items, int Total)> SearchAsync(CustomerSearch search, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>A customer with exactly this (normalized) name exists (SD-BR-302).</summary>
    Task<bool> NameExistsAsync(string cName, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The given (normalized) names that customers of the company already have (SD-BR-302, SD-BR-316).</summary>
    Task<IReadOnlyList<string>> FindExistingNamesAsync(
        IReadOnlyCollection<string> cNames, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Names of other customers with this business number, in name order (BC-BR-522).</summary>
    /// <param name="exceptId">The customer being saved; null for a new one.</param>
    Task<IReadOnlyList<string>> FindNamesByBusinessRegNoAsync(
        string businessRegNo, long? exceptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new id.</returns>
    Task<long> InsertAsync(Customer customer, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Saves the editable values only when updated_at still equals expectedUpdatedAt. The name is not changed.</summary>
    /// <returns>False when updated_at changed or the row is gone.</returns>
    Task<bool> UpdateAsync(
        Customer customer, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The customer has a sales order, shipment, invoice or Credit Memo, receipt or opening balance (SD-BR-307).</summary>
    Task<bool> HasDocumentsAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The id of the customer with exactly this (normalized) name, or null (SD-BR-311, SD-BR-312).</summary>
    Task<long?> FindIdByNameAsync(string cName, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The customer's documents by kind (SD-BR-313).</summary>
    Task<CustomerDocumentCounts> CountDocumentsAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Changes only the customer's name (SD-BR-311); the price level stays.</summary>
    /// <returns>False when the row is gone.</returns>
    Task<bool> RenameAsync(long id, string cName, string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Moves the customer's sales orders, shipments, invoices and Credit Memos, receipts and opening balances to the target customer
    /// and sets the customer not in use (SD-BR-312). The caller runs it in one transaction.
    /// </summary>
    /// <returns>The moved rows by kind.</returns>
    Task<CustomerDocumentCounts> MergeAsync(
        long fromId, long toId, string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the customer and its exemption certificates.</summary>
    /// <returns>False when updated_at changed or the row is gone.</returns>
    Task<bool> DeleteAsync(long id, DateTimeOffset expectedUpdatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The customer's exemption certificates in state and certificate number order.</summary>
    Task<IReadOnlyList<CustomerTaxExemptionRow>> FindExemptionsAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task InsertExemptionAsync(
        long customerId, TaxExemptionCertificate certificate, string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>False when updated_at changed or the row is gone.</returns>
    Task<bool> UpdateExemptionAsync(
        long id, TaxExemptionCertificate certificate, DateTimeOffset expectedUpdatedAt, string userId, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <returns>False when updated_at changed or the row is gone.</returns>
    Task<bool> DeleteExemptionAsync(long id, DateTimeOffset expectedUpdatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
