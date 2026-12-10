using System.Text;
using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Vendors;

namespace QuroErp.Domain.Tests.Mm.Vendors;

/// <summary>The vendor upload file and its row checks (MM-UC-028).</summary>
public class VendorUploadTests
{
    private static byte[] Csv(string text) => Encoding.UTF8.GetBytes(text);

    private static DomainException FileError(string text) => FileError(Csv(text));

    private static DomainException FileError(byte[] content)
    {
        var e = FluentActions.Invoking(() => VendorUpload.Parse(content)).Should().Throw<DomainException>().Which;
        e.Code.Should().Be("MM-E-860");
        return e;
    }

    private static VendorUploadRow Row(params (string Column, string Value)[] cells) =>
        new(1, cells.ToDictionary(c => c.Column, c => c.Value));

    [Fact, Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    public void Parse_HeaderInAnyOrderAndCase_SkipsBlankLinesAndReadsQuotedCells()
    {
        var bom = Encoding.UTF8.Preamble.ToArray();
        var text = "zipcode, PHONE1 ,vname,Remarks\r\n90001,555,\"Acme, Inc.\",\"Say \"\"hi\"\"\r\nnext line\"\r\n\r\n,,,\r\n2,556,Beta,";

        var rows = VendorUpload.Parse([.. bom, .. Csv(text)]);

        rows.Should().HaveCount(2);
        rows[0].Row.Should().Be(1);
        (rows[0].ValueOf("VName"), rows[0].ValueOf("Phone1"), rows[0].ValueOf("ZipCode")).Should().Be(("Acme, Inc.", "555", "90001"));
        rows[0].ValueOf("Remarks").Should().Be("Say \"hi\"\r\nnext line");
        (rows[1].Row, rows[1].ValueOf("VName"), rows[1].ValueOf("Remarks")).Should().Be((2, "Beta", ""));
        rows[1].ValueOf("Email").Should().BeNull("the file has no such column");
    }

    [Theory, Trait("Id", "MM-UC-028-T01"), Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    [InlineData("VName,Phone1\nAcme,555", "MissingColumn", "ZipCode")]
    [InlineData("VName,Phone1,ZipCode,Fax\nAcme,555,1,2", "UnknownColumn", "Fax")]
    [InlineData("VName,Phone1,ZipCode,vname\nAcme,555,1,B", "DuplicateColumn", "VName")]
    [InlineData("VName,Phone1,ZipCode\nAcme,555", "ColumnCount", 2)]
    [InlineData("VName,Phone1,ZipCode\nAc\"me,555,1", "BadQuote", 2)]
    [InlineData("VName,Phone1,ZipCode\n\"Acme,555,1", "BadQuote", 2)]
    public void Parse_AWrongHeaderOrRow_RejectsMmE860(string text, string problem, object arg)
    {
        var e = FileError(text);

        e.Args.Should().Equal(problem, arg);
    }

    [Theory, Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    [InlineData("")]
    [InlineData("\r\n\r\n")]
    [InlineData("VName,Phone1,ZipCode\r\n\r\n")]
    public void Parse_NoHeaderOrNoRow_RejectsMmE860Empty(string text) =>
        FileError(text).Args.Should().Equal("Empty");

    [Fact, Trait("Id", "MM-UC-028-T01"), Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    public void Parse_OverTheSizeOrRowLimit_OrNotUtf8_RejectsMmE860()
    {
        var tooLarge = new byte[VendorUpload.MaxBytes + 1];
        var tooManyRows = "VName,Phone1,ZipCode\n" + string.Concat(Enumerable.Range(1, VendorUpload.MaxRows + 1).Select(i => $"V{i},1,1\n"));
        var atTheLimit = "VName,Phone1,ZipCode\n" + string.Concat(Enumerable.Range(1, VendorUpload.MaxRows).Select(i => $"V{i},1,1\n"));

        FileError(tooLarge).Args.Should().Equal("TooLarge", VendorUpload.MaxBytes);
        FileError(tooManyRows).Args.Should().Equal("TooManyRows", VendorUpload.MaxRows);
        FileError([.. Csv("VName,Phone1,ZipCode\n"), 0xC3, 0x28, .. Csv(",1,1")]).Args.Should().Equal("NotUtf8");
        VendorUpload.Parse(Csv(atTheLimit)).Should().HaveCount(VendorUpload.MaxRows);
    }

    [Fact, Trait("Id", "MM-UT-860"), Trait("Rule", "MM-BR-860")]
    public void Template_IsTheHeaderOfEveryVendorColumn_AndReadsAsAFileWithoutRows()
    {
        var template = VendorUpload.Template();

        Encoding.UTF8.GetString(template).TrimStart('﻿').Should().Be(string.Join(',', VendorUpload.Columns) + "\r\n");
        VendorUpload.Columns.Should().Contain(VendorUpload.RequiredColumns).And.OnlyHaveUniqueItems();
        FileError(template).Args.Should().Equal("Empty");
    }

    [Fact, Trait("Id", "MM-UT-861"), Trait("Rule", "MM-BR-861")]
    public void Check_AppliesTheNewVendorDefaultsAndNormalization()
    {
        var (vendor, error) = VendorUpload.Check(
            Row(("VName", " acme "), ("Phone1", "555"), ("ZipCode", "90001"), ("Addr1", "1 Main St"), ("TaxCodeId", " 7 ")), krCompany: false);

        error.Should().BeNull();
        vendor!.VName.Should().Be("ACME");
        (vendor.Fields.Terms, vendor.Fields.ValidFlag, vendor.Fields.Country).Should().Be(("NET_30", "Y", "USA"));
        (vendor.Fields.ShipAddr1, vendor.Fields.ShipZipCode, vendor.Fields.VendorPrice).Should().Be(("1 Main St", "90001", "ACME"));
        vendor.Fields.TaxCodeId.Should().Be(7);
    }

    [Theory, Trait("Id", "MM-UT-861"), Trait("Rule", "MM-BR-861")]
    [InlineData("VName", " ", "MM-E-851")]
    [InlineData("Phone1", "", "MM-E-851")]
    [InlineData("ShipAddr1", "Dock 1", "MM-E-853")]
    [InlineData("TaxCodeId", "VAT10", "BC-E-523")]
    public void Check_ARowTheVendorScreenWouldReject_IsAnErrorOnItsColumn(string column, string value, string reason)
    {
        var cells = new Dictionary<string, string> { ["VName"] = "Acme", ["Phone1"] = "555", ["ZipCode"] = "1", [column] = value };
        var row = new VendorUploadRow(3, cells);

        var (vendor, error) = VendorUpload.Check(row, krCompany: false);

        vendor.Should().BeNull();
        error!.Row.Should().Be(3);
        error.Reason.Should().Be(reason);
        error.Column.Should().Be(reason == "MM-E-853" ? "ShipZipCode" : column);
    }

    [Fact, Trait("Id", "MM-UT-859"), Trait("Rule", "MM-BR-859")]
    public void Check_TextOverItsLength_IsMmE859OnThatColumn()
    {
        var longName = new string('A', 101);

        var (_, name) = VendorUpload.Check(Row(("VName", longName), ("Phone1", "555"), ("ZipCode", "1")), krCompany: false);
        var (_, email) = VendorUpload.Check(Row(("VName", "Acme"), ("Phone1", "555"), ("ZipCode", "1"), ("Email", "not-mail")), krCompany: false);

        (name!.Reason, name.Column, name.Value).Should().Be(("MM-E-859", "VName", longName));
        name.Args.Should().Equal("VName", 100);
        (email!.Reason, email.Column, email.Value).Should().Be(("MM-E-859", "Email", "not-mail"));
    }

    [Fact, Trait("Id", "MM-UT-872"), Trait("Rule", "MM-BR-872")]
    public void Check_InAKrCompany_UsesTheKrColumnsAndChecks()
    {
        var baseCells = new[] { ("VName", "Acme"), ("Phone1", "555"), ("ZipCode", "1") };

        var (_, noType) = VendorUpload.Check(Row(baseCells), krCompany: true);
        var (_, noCeo) = VendorUpload.Check(
            Row([.. baseCells, ("TaxPartyType", "business"), ("BusinessRegNo", "220-81-62517")]), krCompany: true);
        var (vendor, _) = VendorUpload.Check(
            Row([.. baseCells, ("TaxPartyType", "business"), ("BusinessRegNo", "220-81-62517"), ("CeoName", "Kim")]), krCompany: true);
        var (us, usError) = VendorUpload.Check(Row(baseCells), krCompany: false);

        (noType!.Reason, noType.Column).Should().Be(("MM-E-872", "TaxPartyType"));
        (noCeo!.Reason, noCeo.Column).Should().Be(("BC-E-522", "CeoName"));
        (vendor!.Fields.TaxPartyType, vendor.Fields.BusinessRegNo).Should().Be(("BUSINESS", "2208162517"));
        us.Should().NotBeNull("no KR checks elsewhere");
        usError.Should().BeNull();
    }

    [Fact, Trait("Id", "MM-UC-028-T03"), Trait("Id", "MM-UT-861"), Trait("Rule", "MM-BR-861")]
    public void FindDuplicateNames_FlagsEveryLaterRowWithANameAnEarlierRowHas()
    {
        VendorUploadRow Named(int row, string name) => new(row, new Dictionary<string, string> { ["VName"] = name });

        var errors = VendorUpload.FindDuplicateNames([Named(1, "Acme"), Named(2, " ACME "), Named(3, "Beta"), Named(4, ""), Named(5, "acme")]);

        errors.Select(e => (e.Row, e.Column, e.Reason)).Should().Equal((2, "VName", "MM-E-852"), (5, "VName", "MM-E-852"));
        errors[0].Value.Should().Be(" ACME ");
        errors[0].Args.Should().Equal("ACME");
    }
}
