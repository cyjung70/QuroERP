using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.UnplannedReceipts;

namespace QuroErp.Domain.Tests.Mm.UnplannedReceipts;

/// <summary>Unplanned receipt line files (MM-UC-024, MM-BR-209~211).</summary>
public class UnplannedReceiptLineFileTests
{
    [Fact, Trait("Id", "MM-UT-209"), Trait("Id", "MM-UC-024-T01")]
    public void Parse_ReadsItemQtyAndAmount_SkipsBlankRows_UpperCasesTheCode()
    {
        const string text = "﻿bolt,2,10.50\r\n\r\n NUT , 1.5 , 0 \n";

        var (rows, errors) = UnplannedReceiptLineFile.Parse(text, text.Length);

        rows.Should().Equal(new UnplannedReceiptFileRow(1, "BOLT", 2m, 10.50m), new UnplannedReceiptFileRow(3, "NUT", 1.5m, 0m));
        errors.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UT-209"), Trait("Id", "MM-UC-024-T02")]
    public void Parse_ListsRowsWithTwoColumnsOrFourOrNoCode()
    {
        const string text = "BOLT,2\nBOLT,1,1,1\n,1,1\n";

        var (rows, errors) = UnplannedReceiptLineFile.Parse(text, text.Length);

        rows.Should().BeEmpty();
        errors.Should().Equal(
            new UnplannedReceiptFileError(1, null, "BOLT,2", "FORMAT"), new UnplannedReceiptFileError(2, null, "BOLT,1,1,1", "FORMAT"),
            new UnplannedReceiptFileError(3, "itemCd", "", "FORMAT"));
    }

    [Theory, Trait("Id", "MM-UT-201"), Trait("Id", "MM-UC-024-T02")]
    [InlineData("BOLT,x,1", "x")]
    [InlineData("BOLT,0,1", "0")]
    [InlineData("BOLT,-1,1", "-1")]
    [InlineData("BOLT,,1", "")]
    [InlineData("BOLT, 1e3 ,1", "1e3")]
    public void Parse_QtyNotAboveZero_IsAQtyRow_OnTheQtyColumn(string row, string value)
    {
        var (rows, errors) = UnplannedReceiptLineFile.Parse(row, row.Length);

        rows.Should().BeEmpty();
        errors.Should().Equal(new UnplannedReceiptFileError(1, "urQty", value, "QTY"));
    }

    [Theory, Trait("Id", "MM-UT-203"), Trait("Id", "MM-UC-024-T02")]
    [InlineData("BOLT,1,-5")]
    [InlineData("BOLT,1,abc")]
    [InlineData("BOLT,1,")]
    [InlineData("BOLT,1,1,000")]
    public void Parse_AmountBelowZeroOrNotANumber_IsAnAmountOrFormatRow(string row)
    {
        var (rows, errors) = UnplannedReceiptLineFile.Parse(row, row.Length);

        rows.Should().BeEmpty();
        errors.Should().Equal(row.Count(c => c == ',') == 2
            ? new UnplannedReceiptFileError(1, "urAmt", row.Split(',')[2], "AMOUNT")
            : new UnplannedReceiptFileError(1, null, row, "FORMAT"));
    }

    [Fact, Trait("Id", "MM-UT-203")]
    public void Parse_ZeroAmount_IsAFreeReceipt()
    {
        UnplannedReceiptLineFile.Parse("BOLT,3,0", 8).Rows.Should().Equal(new UnplannedReceiptFileRow(1, "BOLT", 3m, 0m));
    }

    [Fact, Trait("Id", "MM-UT-209")]
    public void Parse_OverOneMegabyteOrAThousandLines_IsMmE209()
    {
        var big = () => UnplannedReceiptLineFile.Parse("BOLT,1,1", UnplannedReceiptLineFile.MaxBytes + 1);
        var many = () => UnplannedReceiptLineFile.Parse(string.Join("\n", Enumerable.Repeat("BOLT,1,1", 1001)), 9009);

        big.Should().Throw<DomainException>().Which.Code.Should().Be("MM-E-209");
        many.Should().Throw<DomainException>().Which.Code.Should().Be("MM-E-209");
        UnplannedReceiptLineFile.Parse(string.Join("\n", Enumerable.Repeat("BOLT,1,1", 1000)), 9000).Rows.Should().HaveCount(1000);
    }

    [Theory, Trait("Id", "MM-UT-202"), Trait("Id", "MM-UT-210"), Trait("Id", "MM-UC-024-T03")]
    [InlineData(null, null, true, "NOT_FOUND")]
    [InlineData("INVENTORY", "N", false, "NOT_IN_USE")]
    [InlineData("SERVICE", "Y", false, "NOT_STOCK")]
    [InlineData("INVENTORY", "Y", false, null)]
    [InlineData("SET", "Y", false, null)]
    [InlineData("KIT", "Y", false, null)]
    [InlineData(null, null, false, null)]
    public void ItemReason_BlocksMissingNotInUseAndServiceItems(string? type, string? validFlag, bool missing, string? reason)
    {
        UnplannedReceiptLineFile.ItemReason(missing ? null : new UnplannedReceiptFileItem(type, validFlag)).Should().Be(reason);
    }
}
