using FluentAssertions;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Tests.Common;

/// <summary>When a confirmed document may go back to a draft (TASK-CORE-114, BC-BR-607, BC-BR-610).</summary>
public class DocumentUnconfirmTests
{
    private static readonly DateOnly OctoberEnd = new(2026, 10, 31);

    [Fact, Trait("Id", "BC-UT-607"), Trait("Rule", "BC-BR-607")]
    public void EnsureNoNextStage_RefusesANextDocument_WithItsTypeAndNumber()
    {
        DocumentConfirmStatus.EnsureNoNextStage(null);

        var act = () => DocumentConfirmStatus.EnsureNoNextStage(new NextDocument(NextDocumentType.Shipment, "SH2611000001"));

        var e = act.Should().Throw<DomainException>().Which;
        (e.Code, e.Args[0], e.Args[1]).Should().Be((DocumentConfirmStatus.NextStageCode, (object)"SHIPMENT", (object)"SH2611000001"));
    }

    [Theory, Trait("Id", "BC-UT-610"), Trait("Rule", "BC-BR-610")]
    [InlineData("CF", false, "2026-11-04", true, true)]
    [InlineData("CF", false, "2026-11-04", false, true)]
    [InlineData("DR", false, "2026-11-04", false, false)]
    [InlineData("CF", true, "2026-11-04", false, false)]
    [InlineData("CF", false, "2026-10-31", true, false)]
    public void CanUnconfirm_IsAConfirmedDocument_WithoutANextDocument_InAnOpenMonth(
        string confirmStatus, bool hasNext, string documentDt, bool octoberClosed, bool expected)
    {
        var next = hasNext ? new NextDocument(NextDocumentType.SalesInvoice, "DN2611000001") : null;

        DocumentConfirmStatus.CanUnconfirm(confirmStatus, next, DateOnly.Parse(documentDt, System.Globalization.CultureInfo.InvariantCulture), octoberClosed ? OctoberEnd : null)
            .Should().Be(expected);
    }
}
