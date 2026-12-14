using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Application.Bc.CustomerNames;

/// <summary>
/// The customer name change (BC-UC-016, SD-BR-310~313): a rename when no customer has the new name, a merge into the customer that
/// has it otherwise. The preview shows the same mode and counts without changing anything.
/// </summary>
public sealed class CustomerNameChangeService(ICustomerRepository customers, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    /// <summary>What <see cref="ChangeAsync"/> would do (SD-BR-313). Nothing is changed.</summary>
    /// <exception cref="DomainException">SD-E-310; SD-E-314 for a name over 100 characters.</exception>
    public async Task<CustomerNameChangePreviewDto> PreviewAsync(long customerId, string? newName, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var (name, targetId) = await PlanAsync(customerId, newName, forUpdate: false, tx, cancellationToken);
        var counts = await customers.CountDocumentsAsync(customerId, companyContext.CompanyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new CustomerNameChangePreviewDto(CustomerNameChange.ModeOf(targetId), name, targetId, ToDto(counts));
    }

    /// <summary>
    /// Renames the customer (SD-BR-311) or merges it into the customer that has the new name (SD-BR-312), in one transaction.
    /// The counts are the documents that follow the renamed customer, or the documents moved to the target customer.
    /// </summary>
    /// <exception cref="DomainException">SD-E-310; SD-E-314 for a name over 100 characters.</exception>
    /// <exception cref="ConcurrencyException">The mode or the target customer is not the one the user confirmed (SD-BR-313).</exception>
    public async Task<CustomerNameChangeResultDto> ChangeAsync(
        ChangeCustomerNameRequest request, string userId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var (name, targetId) = await PlanAsync(request.CustomerId, request.NewName, forUpdate: true, tx, cancellationToken);
        if (!CustomerNameChange.IsAsConfirmed(targetId, request.ExpectedMode, request.ExpectedTargetCustomerId))
        {
            throw new ConcurrencyException();
        }
        CustomerDocumentCounts counts;
        if (targetId is { } toId)
        {
            counts = await customers.MergeAsync(request.CustomerId, toId, userId, companyId, tx, cancellationToken);
        }
        else
        {
            if (!await customers.RenameAsync(request.CustomerId, name, userId, companyId, tx, cancellationToken))
            {
                throw new DomainException(CustomerNameChange.InvalidCode, CustomerNameChange.CustomerIdField);
            }
            counts = await customers.CountDocumentsAsync(request.CustomerId, companyId, tx, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
        return new CustomerNameChangeResultDto(CustomerNameChange.ModeOf(targetId), ToDto(counts));
    }

    // SD-BR-310 on the stored customer, then the customer that already has the new name (SD-BR-311, SD-BR-312). A change locks both.
    private async Task<(string Name, long? TargetId)> PlanAsync(
        long customerId, string? newName, bool forUpdate, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var source = await customers.FindAsync(customerId, forUpdate, companyId, transaction, cancellationToken);
        var name = CustomerNameChange.NewName(source?.CName, newName);
        var targetId = await customers.FindIdByNameAsync(name, companyId, transaction, cancellationToken);
        if (targetId == customerId)
        {
            throw new DomainException(CustomerNameChange.InvalidCode, CustomerNameChange.NewNameField);
        }
        if (forUpdate && targetId is { } toId)
        {
            await customers.FindAsync(toId, forUpdate: true, companyId, transaction, cancellationToken);
            // Another user may have renamed or deleted the target while this transaction waited for its lock
            if (await customers.FindIdByNameAsync(name, companyId, transaction, cancellationToken) != targetId)
            {
                throw new ConcurrencyException();
            }
        }
        return (name, targetId);
    }

    private static CustomerNameChangeCountsDto ToDto(CustomerDocumentCounts c) =>
        new(c.SalesOrders, c.Shipments, c.Invoices, c.Receipts, c.OpeningBalances);
}
