using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.UnplannedReceipts;

namespace QuroErp.Domain.Tests.Mm.UnplannedReceipts;

/// <summary>Unplanned receipt line files (unplanned-receipt.md MM-BR-209, MM-BR-210).</summary>
public class UnplannedReceiptLineFileTests
{
    [Fact, Trait("Id", "MM-UT-209"), Trait("Rule", "MM-BR-209")]
    public void Parse_ReadsItemQtyAndAmount_SkipsBlankLines_AndUpperCasesTheCode()
    {
        var (rows, errors) = UnplannedReceiptLineFile.Parse("﻿bolt-1, 2 ,10.50\r\n\r\nNUT,1.5,0\n", 30);

        errors.Should().BeEmpty();
        rows.Should().Equal(new UnplannedReceiptFileRow(1, "BOLT-1", 2m, 10.5m), new UnplannedReceiptFileRow(3, "NUT", 1.5m, 0m));
    }

    [Fact, Trait("Id", "MM-UT-209"), Trait("Id", "MM-UT-210"), Trait("Rule", "MM-BR-209"), Trait("Rule", "MM-BR-210")]
    public void Parse_WrongColumnsQtyOrAmount_AreErrorRows()
    {
        var (rows, errors) = UnplannedReceiptLineFile.Parse("A,1\nB,0,1\nC,x,1\nD,1,-1\nE,1,y\n,1,1\nF,1,1", 40);

        rows.Should().Equal(new UnplannedReceiptFileRow(7, "F", 1m, 1m));
        errors.Select(e => (e.LineNo, e.Reason)).Should().Equal(
            (1, UnplannedReceiptLineFile.FormatReason), (2, UnplannedReceiptLineFile.QtyReason), (3, UnplannedReceiptLineFile.QtyReason),
            (4, UnplannedReceiptLineFile.AmountReason), (5, UnplannedReceiptLineFile.AmountReason), (6, UnplannedReceiptLineFile.FormatReason));
        errors[0].Value.Should().Be("A,1");
    }

    [Fact, Trait("Id", "MM-UT-209"), Trait("Rule", "MM-BR-209")]
    public void Parse_OverOneMegabyteOrAThousandLines_IsMmE209()
    {
        var big = () => UnplannedReceiptLineFile.Parse("A,1,1", UnplannedReceiptLineFile.MaxBytes + 1);
        var many = () => UnplannedReceiptLineFile.Parse(string.Join('\n', Enumerable.Repeat("A,1,1", 1001)), 6006);

        big.Should().Throw<DomainException>().Which.Code.Should().Be(UnplannedReceiptLineFile.FileCode);
        many.Should().Throw<DomainException>().Which.Args.Should().Equal(UnplannedReceiptLineFile.MaxBytes, UnplannedReceiptLineFile.MaxLines);
        UnplannedReceiptLineFile.Parse(string.Join('\n', Enumerable.Repeat("A,1,1", 1000)) + "\n\n", 6002).Rows.Should().HaveCount(1000);
    }
}
