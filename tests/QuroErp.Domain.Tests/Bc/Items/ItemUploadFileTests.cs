using System.Text;
using FluentAssertions;
using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Tests.Bc.Items;

/// <summary>Item upload files (BC-UC-025, MM-BR-825~828).</summary>
public class ItemUploadFileTests
{
    private const string Heading = "ItemCd,ItemName,ItemType,Unit,ItemClass";

    private static string File(params string[] rows) => string.Join("\r\n", [Heading, .. rows]) + "\r\n";

    private static DomainException FileError(string text) =>
        FluentActions.Invoking(() => ItemUploadFile.Check(text)).Should().Throw<DomainException>().Which;

    [Fact, Trait("Id", "MM-UT-826")]
    public void Template_IsTheHeadingOfEveryColumn_AndReadsAsAnEmptyFile()
    {
        ItemUploadFile.Template.Should().StartWith(Heading + ",").And.EndWith("\r\n");
        ItemUploadFile.Template.TrimEnd().Split(',').Should().Equal(ItemUploadFile.Columns);
        ItemUploadFile.Columns.Should().NotContain(["MvgCost", "OnhandQty", "StkVal", "ItemGroupCd"]);

        var check = ItemUploadFile.Check(ItemUploadFile.Template);

        check.RowCount.Should().Be(0);
        check.Errors.Should().BeEmpty();
    }

    [Theory, Trait("Id", "MM-UT-826"), Trait("Id", "BC-UC-025-T01")]
    [InlineData("ItemCd,ItemName,ItemType,Unit", "ItemClass")]
    [InlineData("ItemCd,ItemName,ItemType,Unit,ItemClass,OnhandQty", "OnhandQty")]
    [InlineData("ItemCd,ItemName,ItemType,Unit,ItemClass,itemname", "ItemName")]
    public void Check_MissingUnknownOrRepeatedColumn_IsAFileErrorMmE826(string heading, string column)
    {
        var error = FileError(heading + "\r\nB1,BOLT,,,PART\r\n");

        error.Code.Should().Be(ItemUploadFile.FileCode);
        error.Args.Should().Equal(column);
    }

    [Theory, Trait("Id", "MM-UT-826"), Trait("Id", "BC-UC-025-T01")]
    [InlineData("")]
    [InlineData(" , ,")]
    public void Check_NoHeading_IsAFileErrorOnTheFirstRequiredColumn(string text)
    {
        FileError(text).Args.Should().Equal("ItemCd");
    }

    [Fact, Trait("Id", "MM-UT-826"), Trait("Id", "BC-UC-025-T01")]
    public void Check_MoreThan5000Rows_IsAFileError_5000IsRead()
    {
        var rows = Enumerable.Range(1, ItemUploadFile.MaxRows).Select(i => $"B{i},BOLT,,,PART").ToArray();

        ItemUploadFile.Check(File(rows)).RowCount.Should().Be(ItemUploadFile.MaxRows);
        FileError(File([.. rows, "B0,BOLT,,,PART"])).Args.Should().Equal(ItemUploadFile.MaxRows);
    }

    [Fact, Trait("Id", "MM-UT-826"), Trait("Id", "BC-UC-025-T01")]
    public void Decode_OverTwoMegabytesOrNotUtf8_IsAFileError_ABomIsSkipped()
    {
        FluentActions.Invoking(() => ItemUploadFile.Decode(new byte[ItemUploadFile.MaxBytes + 1]))
            .Should().Throw<DomainException>().Which.Code.Should().Be(ItemUploadFile.FileCode);
        FluentActions.Invoking(() => ItemUploadFile.Decode([0x41, 0xFF, 0x42]))
            .Should().Throw<DomainException>().Which.Code.Should().Be(ItemUploadFile.FileCode);

        ItemUploadFile.Decode([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("품목")]).Should().Be("품목");
    }

    [Fact, Trait("Id", "MM-UT-826")]
    public void Check_HeadingIsCaseInsensitiveInAnyOrder_BlankLinesAreIgnored_QuotedValuesKeepCommas()
    {
        var text = "itemclass,UNIT,itemName,ITEMCD,ItemType,Memo1\n\n\"PART\",PCS,\"BOLT, \"\"HEX\"\"\",B1,,\"a\nb\"\n ,,,,,\nPART,,NUT,B2,,\n";

        var check = ItemUploadFile.Check(text);

        check.RowCount.Should().Be(2);
        check.Errors.Should().BeEmpty();
        check.Rows.Select(r => (r.Row, r.Item.ItemCd, r.Item.Fields.ItemName, r.Item.Fields.Unit, r.Item.Fields.Memo1)).Should().Equal(
            (2, "B1", "BOLT, \"HEX\"", "PCS", "a\nb"),
            (5, "B2", "NUT", "EA", null));
    }

    [Fact, Trait("Id", "MM-UT-826")]
    public void Check_UnclosedQuote_IsAFileError()
    {
        FileError(File("B1,\"BOLT,,,PART")).Code.Should().Be(ItemUploadFile.FileCode);
    }

    [Fact, Trait("Id", "MM-UT-827")]
    public void Check_RowsGetTheItemScreenDefaults()
    {
        var item = ItemUploadFile.Check(File(" B1 ,BOLT,,,PART")).Rows.Single().Item;

        item.ItemCd.Should().Be("B1");
        item.Fields.Should().BeEquivalentTo(new
        {
            ItemType = Item.DefaultItemType,
            Unit = Item.DefaultUnit,
            ValidFlag = Item.ValidFlagYes,
            UsdPrc = Item.DefaultUsdPrc,
            Taxable = true,
            VatKind = Item.VatTaxable,
            LotManaged = false,
        });
        item.MvgCost.Should().Be(Item.DefaultUsdPrc);
        item.OnhandQty.Should().Be(0);
        item.ItemGroupCd.Should().Be("B1");
    }

    [Fact, Trait("Id", "MM-UT-827")]
    public void Check_EachRowGetsItsFirstItemScreenErrorWithColumnAndValue()
    {
        var text = "ItemCd,ItemName,ItemType,Unit,ItemClass,UsdPrc,Taxable,VatKind,LotManaged\r\n"
            + "b1,BOLT,,,PART,,,,\r\n"
            + "B2,,,,PART,,,,\r\n"
            + "B3,BOLT,,,PART,-1,,,\r\n"
            + "B4,BOLT,,,PART,abc,,,\r\n"
            + "B5,BOLT,,,PART,,yes,,\r\n"
            + "B6,BOLT,,,PART,,,ZERO,\r\n"
            + "B7,BOLT,KIT,,PART,,,,true\r\n"
            + "B8,BOLT,,,PART\r\n"
            + "B9,BOLT,,,PART,1.5,false,EXEMPT,true\r\n";

        var check = ItemUploadFile.Check(text);

        check.RowCount.Should().Be(9);
        check.Errors.Should().Equal(
            new ItemUploadError(1, "ItemCd", "b1", Item.InvalidCodeCode),
            new ItemUploadError(2, "ItemName", "", Item.RequiredCode),
            new ItemUploadError(3, "UsdPrc", "-1", Item.NegativeCode),
            new ItemUploadError(4, "UsdPrc", "abc", ItemUploadFile.FileCode),
            new ItemUploadError(5, "Taxable", "yes", ItemUploadFile.FileCode),
            new ItemUploadError(6, "VatKind", "ZERO", Item.InvalidVatKindCode),
            new ItemUploadError(7, "LotManaged", "true", "MM-E-351"),
            new ItemUploadError(8, null, "B8,BOLT,,,PART", ItemUploadFile.FileCode));
        check.Rows.Single().Item.Fields.Should().BeEquivalentTo(new { UsdPrc = 1.5m, Taxable = false, VatKind = "EXEMPT", LotManaged = true });
    }

    [Fact, Trait("Id", "MM-UT-825")]
    public void Check_TextLengthsAreTheItemScreenLimits()
    {
        var text = "ItemCd,ItemName,ItemType,Unit,ItemClass,Memo1\r\n"
            + $"B1,{new string('N', 100)},,,PART,{new string('M', 50)}\r\n"
            + $"B2,{new string('N', 101)},,,PART,\r\n"
            + $"B3,BOLT,,,PART,{new string('M', 51)}\r\n"
            + "ABCDEFGHIJ123456789,BOLT,,,PART,\r\n";

        var check = ItemUploadFile.Check(text);

        check.Rows.Select(r => r.Item.ItemCd).Should().Equal("B1");
        check.Errors.Select(e => (e.Row, e.Column, e.Reason)).Should().Equal(
            (2, "ItemName", Item.TooLongCode),
            (3, "Memo1", Item.TooLongCode),
            (4, "ItemCd", Item.InvalidCodeCode));
    }

    [Fact, Trait("Id", "MM-UT-827"), Trait("Id", "BC-UC-025-T03")]
    public void FindDuplicates_LaterRowsWithAnEarlierCodeOrBarcode_AreErrors()
    {
        var text = "ItemCd,ItemName,ItemType,Unit,ItemClass,UpcCode\r\n"
            + "B1,BOLT,,,PART,100\r\nB2,NUT,,,PART,100\r\nB1,BOLT 2,,,PART,\r\nB3,WASHER,,,PART,200\r\n";

        var errors = ItemUploadFile.FindDuplicates(ItemUploadFile.Check(text).Rows);

        errors.Should().Equal(
            new ItemUploadError(2, "UpcCode", "100", ItemBarcode.DuplicateCode),
            new ItemUploadError(3, "ItemCd", "B1", Item.InvalidCodeCode));
    }
}
