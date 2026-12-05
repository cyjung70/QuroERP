using FluentAssertions;
using QuroErp.Web.Components.Pages.Sd.Models;

namespace QuroErp.Web.Tests.Sd;

/// <summary>The Credit Memo apply screen's display rules (SD-UC-030, TASK-SD-038). The API checks and stores the real values.</summary>
public class CreditMemoApplyModelTests
{
    [Theory, Trait("Id", "SD-UC-030-T01"), Trait("Rule", "SD-BR-251")]
    [InlineData(0L, "OP", 44, false)]
    [InlineData(901L, "OP", 44, true)]
    [InlineData(901L, "PA", 20, true)]
    [InlineData(901L, "PA", 0, false)]
    [InlineData(901L, "CL", 5, true)]
    [InlineData(901L, "CL", 0, false)]
    [InlineData(901L, "VO", 44, false)]
    public void ApplyCreditOpens_ForASavedInvoiceThatCanTakeCredit(long id, string status, decimal balance, bool opens) =>
        CreditApplicationAccess.CanOpen(new SalesInvoiceHeader { Id = id, Status = status, BalAmt = balance }).Should().Be(opens);

    [Fact, Trait("Id", "SD-UT-258"), Trait("Rule", "SD-BR-258"), Trait("Rule", "SD-BR-256")]
    public void Totals_GiveBackTheDeletedLines_AndTakeOffTheNewAmounts()
    {
        var header = new CreditApplicationHeader { TotalAmt = 15m, BalAmt = 60m };
        CreditApplicationLine[] kept =
        [
            new() { Id = 1, CreditAmt = 20m, ClsAmt = 5m },
            new() { CreditAmt = 30m, ClsAmt = 12m },
            new() { CreditAmt = 8m, ClsAmt = 0m },
        ];

        // A saved line of 10 was marked for delete: 10 comes back, 12 comes off
        CreditApplicationTotals.Of(header, kept).Should().Be(new CreditApplicationTotals(17m, 58m));
        kept[1].Remaining().Should().Be(18m);
    }

    [Fact, Trait("Id", "SD-UT-255"), Trait("Rule", "SD-BR-255"), Trait("Rule", "SD-BR-253")]
    public void Request_SendsSavedLinesWithTheirId_AndOnlyCreditMemosWithAnAmount()
    {
        var updatedAt = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
        var header = new CreditApplicationHeader { Id = 901, ClsDt = new DateOnly(2026, 12, 5), UpdatedAt = updatedAt };

        var request = header.ToRequest(
        [
            new() { Id = 9601, CreditMemoId = 950, ClsAmt = 5m },
            new() { CreditMemoId = 951, ClsAmt = 12m },
            new() { CreditMemoId = 952, ClsAmt = 0m },
        ]);

        (request.ClsDt, request.UpdatedAt).Should().Be((new DateOnly(2026, 12, 5), (DateTimeOffset?)updatedAt));
        request.Lines.Select(l => (l.Id, l.CreditMemoId, l.ClsAmt)).Should().Equal(((long?)9601L, 950L, 5m), ((long?)null, 951L, 12m));
    }
}
