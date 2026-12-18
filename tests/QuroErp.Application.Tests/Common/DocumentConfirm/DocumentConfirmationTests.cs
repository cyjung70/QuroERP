using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Contracts.Common;
using QuroErp.Domain.Common;
using QuroErp.Validation;

namespace QuroErp.Application.Tests.Common.DocumentConfirm;

/// <summary>The bulk confirmation shared by the four documents (TASK-CORE-113, BC-BR-605·606).</summary>
public class DocumentConfirmationTests
{
    private static readonly DateTimeOffset Version = new(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);

    [Fact, Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_Above200Items_IsBcE605_AndConfirmsNothing()
    {
        var confirmed = new List<long>();
        var request = new ConfirmDocumentsRequest([.. Enumerable.Range(1, 201).Select(i => new ConfirmDocumentItem(i, Version))]);

        var act = () => DocumentConfirmation.ConfirmManyAsync(request, (item, _) => Confirm(confirmed, item));

        var error = (await act.Should().ThrowAsync<BadRequestException>()).Which;
        (error.Code, error.Args.Single()).Should().Be((DocumentConfirmStatus.BatchLimitCode, (object)200));
        confirmed.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_200Items_AreAllConfirmed()
    {
        var confirmed = new List<long>();
        var request = new ConfirmDocumentsRequest([.. Enumerable.Range(1, 200).Select(i => new ConfirmDocumentItem(i, Version))]);

        var response = await DocumentConfirmation.ConfirmManyAsync(request, (item, _) => Confirm(confirmed, item));

        response.Results.Should().HaveCount(200).And.OnlyContain(r => r.Ok);
        confirmed.Should().HaveCount(200);
    }

    [Fact, Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_TurnsEachFailureIntoItsResult_AndGoesOnWithTheNextItem()
    {
        var request = new ConfirmDocumentsRequest(
            [new(1, Version), new(2, Version), new(3, Version), new(4, Version), new(5, Version), new(6, Version)]);
        var answers = new List<bool?>();

        var response = await DocumentConfirmation.ConfirmManyAsync(request, (item, answer) =>
        {
            answers.Add(answer);
            return item.Id switch
            {
                1 => Task.CompletedTask,
                2 => throw new ConflictException(DocumentConfirmStatus.AlreadyConfirmedCode, "SH2612000002"),
                3 => throw new ConfirmationRequiredException("SD-W-309", "confirmCreditLimit", 500m, 600m),
                4 => throw new FieldErrorsException(Required()),
                5 => throw new ConcurrencyException(),
                _ => throw new DomainException("MM-E-002", "2026-11"),
            };
        });

        response.Results.Select(r => (r.Id, r.Ok, r.Code)).Should().Equal(
            (1, true, null), (2, false, "BC-E-601"), (3, false, "SD-W-309"), (4, false, "Validation.Required"), (5, false, "Common-E-004"),
            (6, false, "MM-E-002"));
        response.Results[1].Args.Should().Equal("SH2612000002");
        response.Results[2].Warnings!.Select(w => (w.Code, string.Join(",", w.Args))).Should().Equal(("SD-W-309", "500,600"));
        response.Results[3].Errors!.Select(e => (e.Row, e.Column, e.Reason)).Should().Equal((1, "shipQty", "Validation.Required"));
        answers.Should().OnlyContain(a => a == null, "without confirmWarnings a warning is returned, not answered");
    }

    [Fact, Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_WithConfirmWarnings_AnswersEveryWarningYes()
    {
        var answers = new List<bool?>();

        await DocumentConfirmation.ConfirmManyAsync(
            new ConfirmDocumentsRequest([new(1, Version), new(2, Version)], ConfirmWarnings: true),
            (_, answer) =>
            {
                answers.Add(answer);
                return Task.CompletedTask;
            });

        answers.Should().Equal(true, true);
    }

    [Fact, Trait("Id", "BC-UT-605"), Trait("Rule", "BC-BR-605")]
    public void EnsureDraft_RefusesAConfirmedDocument()
    {
        var act = () => DocumentConfirmation.EnsureDraft(DocumentConfirmStatus.Confirmed, "GR2612000001");

        act.Should().Throw<ConflictException>().Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
        DocumentConfirmation.EnsureDraft(DocumentConfirmStatus.Draft, "GR2612000001");
    }

    private static ValidationResult Required()
    {
        var result = new ValidationResult();
        result.Add(1, "shipQty", "Validation.Required");
        return result;
    }

    private static Task Confirm(List<long> confirmed, ConfirmDocumentItem item)
    {
        confirmed.Add(item.Id);
        return Task.CompletedTask;
    }
}
