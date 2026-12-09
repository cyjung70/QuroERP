using System.Text;
using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Domain.Tests.Sd.Customers;

/// <summary>Customer files (SD-UC-048, SD-BR-314~317, SD-BR-334).</summary>
public class CustomerUploadFileTests
{
    private const string Header = "cName,shipName,phone1,rep,zipCode";

    [Fact, Trait("Id", "SD-UT-315")]
    public void Template_IsTheHeaderLineOnly_WithTheRequiredColumns()
    {
        var text = Encoding.UTF8.GetString(CustomerUploadFile.Template()).TrimStart('﻿');

        text.Should().EndWith("\r\n").And.NotContain("\n\r");
        var columns = text.TrimEnd().Split(',');
        columns.Should().Equal(CustomerUploadFile.TemplateColumns);
        columns.Should().Contain(CustomerUploadFile.RequiredColumns);
        CustomerUploadFile.Parse(CustomerUploadFile.Template()).Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-315")]
    public void Parse_ReadsColumnsInAnyCaseAndOrder_QuotedCells_AndSkipsBlankLines()
    {
        var rows = CustomerUploadFile.Parse(Bytes(
            "﻿ZIPCODE, Rep ,phone1,cname,addr1\r\n90001,KIM,555-0100,Acme,\"1 Main St, Suite \"\"A\"\"\"\r\n\r\n,,,,\n"
            + "90002,KIM,555-0101,\"Multi\nLine\",x"));

        rows.Should().HaveCount(2);
        rows[0].RowNo.Should().Be(2);
        rows[0].Cell(CustomerUploadFile.CName).Should().Be("Acme");
        rows[0].Cell(CustomerUploadFile.Addr1).Should().Be("1 Main St, Suite \"A\"");
        rows[0].Cell(CustomerUploadFile.ShipName).Should().BeNull();
        (rows[1].RowNo, rows[1].Cell(CustomerUploadFile.CName)).Should().Be((5, "Multi\nLine"));
    }

    [Theory, Trait("Id", "SD-UT-315"), Trait("Id", "SD-UC-048-T01")]
    [InlineData("cName,phone1,rep", CustomerUploadFile.MissingColumnProblem, "zipCode")]
    [InlineData("cName,phone1,rep,zipCode,nickname", CustomerUploadFile.UnknownColumnProblem, "nickname")]
    [InlineData("cName,phone1,rep,zipCode,PHONE1", CustomerUploadFile.DuplicateColumnProblem, "phone1")]
    [InlineData("cName,phone1,rep,zipCode,taxCode,taxCodeId", CustomerUploadFile.DuplicateColumnProblem, "taxCodeId")]
    [InlineData("\r\n \r\n", CustomerUploadFile.EmptyProblem, "")]
    [InlineData("cName,phone1,rep,zipCode\nA,\"1,KIM,1", CustomerUploadFile.FormatProblem, "2")]
    [InlineData("cName,phone1,rep,zipCode\n\"A\"x,1,KIM,1", CustomerUploadFile.FormatProblem, "2")]
    public void Parse_WrongColumnsOrForm_IsAFileError(string text, string problem, string detail)
    {
        var act = () => CustomerUploadFile.Parse(Bytes(text));

        act.Should().Throw<DomainException>().Which.Should().Match<DomainException>(
            e => e.Code == CustomerUploadFile.FileCode && Equals(e.Args[0], problem) && Equals(e.Args[1], detail));
    }

    [Fact, Trait("Id", "SD-UT-315"), Trait("Id", "SD-UC-048-T01")]
    public void Parse_FileOver2MbOr5000Rows_OrNotUtf8_IsAFileError()
    {
        var big = new byte[CustomerUploadFile.MaxBytes + 1];
        var many = Header + "\n" + string.Concat(Enumerable.Range(0, CustomerUploadFile.MaxRows + 1).Select(i => $"C{i},S,1,KIM,1\n"));
        var atLimit = Header + "\n" + string.Concat(Enumerable.Range(0, CustomerUploadFile.MaxRows).Select(i => $"C{i},S,1,KIM,1\n"));

        ProblemOf(() => CustomerUploadFile.Parse(big)).Should().Be(CustomerUploadFile.SizeProblem);
        ProblemOf(() => CustomerUploadFile.Parse(Bytes(many))).Should().Be(CustomerUploadFile.RowsProblem);
        ProblemOf(() => CustomerUploadFile.Parse([.. Bytes(Header + "\n"), 0xC3, 0x28])).Should().Be(CustomerUploadFile.EncodingProblem);
        CustomerUploadFile.Parse(Bytes(atLimit)).Should().HaveCount(CustomerUploadFile.MaxRows);
    }

    [Fact, Trait("Id", "SD-UT-316"), Trait("Id", "SD-UT-334")]
    public void Read_GivesTheCustomerValues_WithTheTaxAndBusinessColumns()
    {
        var row = Single(
            "cName,phone1,rep,zipCode,creditLimit,startDt,currencyCode,taxCode,taxPartyType,businessRegNo,ceoName",
            "Acme,555,KIM,04524,1500.50,2026-12-01,usd,vat10,BUSINESS,123-45-67891,Hong");

        var (values, errors) = CustomerUploadFile.Read(row);

        errors.Should().BeEmpty();
        values!.CName.Should().Be("Acme");
        values.TaxCode.Should().Be("VAT10");
        (values.Fields.CreditLimit, values.Fields.StartDt, values.Fields.CurrencyCode, values.Fields.BusinessRegNo)
            .Should().Be(((decimal?)1500.50m, (DateOnly?)new DateOnly(2026, 12, 1), "usd", "123-45-67891"));
    }

    [Fact, Trait("Id", "SD-UT-315")]
    public void Read_NumbersDatesAndExtraCellsNotInTheRightForm_AreWrongRows()
    {
        var row = Single("cName,phone1,rep,zipCode,creditLimit,startDt,taxCodeId", "A,1,KIM,1,1;000,12/01/2026,x,extra");

        var (values, errors) = CustomerUploadFile.Read(row);

        values.Should().BeNull();
        errors.Select(e => (e.RowNo, e.Column, e.Reason, e.Args[0])).Should().Equal(
            (2, "", CustomerUploadFile.FileCode, CustomerUploadFile.CellCountProblem),
            (2, "creditLimit", CustomerUploadFile.FileCode, CustomerUploadFile.ValueProblem),
            (2, "startDt", CustomerUploadFile.FileCode, CustomerUploadFile.ValueProblem),
            (2, "taxCodeId", CustomerUploadFile.FileCode, CustomerUploadFile.ValueProblem));
    }

    [Fact, Trait("Id", "SD-UT-314"), Trait("Id", "SD-UT-316")]
    public void ErrorOf_PointsAtTheColumnOfTheRefusedCheck()
    {
        var row = Single(Header + ",email,taxCode", "Acme,S,555,KIM,,bad,NOPE");

        Error(row, () => Create(row)).Should().Be(("zipCode", null, Customer.RequiredCode));
        var longName = Single(Header, $"{new string('N', 101)},S,555,KIM,90001");
        Error(longName, () => Create(longName)).Should().Be(("cName", new string('N', 101), Customer.InvalidTextCode));
        var email = Single(Header + ",email", "Acme,S,555,KIM,90001,bad");
        Error(email, () => Create(email)).Should().Be(("email", "bad", Customer.InvalidTextCode));
        CustomerUploadFile.ErrorOf(row, new DomainException(Customer.TaxCodeCode, "NOPE")).Column.Should().Be("taxCode");
        CustomerUploadFile.ErrorOf(row, new DomainException(Customer.DuplicateNameCode, "ACME"))
            .Should().Match<CustomerUploadError>(e => e.Column == "cName" && e.Value == "Acme" && e.Args.Single() == "ACME");
    }

    [Fact, Trait("Id", "SD-UT-334")]
    public void ErrorOf_KrBusinessValues_PointAtTheirColumns()
    {
        var row = Single(Header + ",taxPartyType,businessRegNo", "Acme,S,555,KIM,04524,BUSINESS,123");

        var create = () => Create(row, CountryProfiles.Kr);

        Error(row, create).Should().Be(("ceoName", null, Customer.KrBusinessRequiredCode));
    }

    private static Customer Create(CustomerUploadRow row, string country = "XX")
    {
        var (values, _) = CustomerUploadFile.Read(row);
        return Customer.Create(values!.CName, values.Fields, country, new DateOnly(2026, 12, 10), Customer.ShipAndBill);
    }

    private static (string Column, string? Value, string Reason) Error(CustomerUploadRow row, Func<Customer> create)
    {
        var e = create.Should().Throw<DomainException>().Which;
        var error = CustomerUploadFile.ErrorOf(row, e);
        return (error.Column, error.Value, error.Reason);
    }

    private static CustomerUploadRow Single(string header, string line) => CustomerUploadFile.Parse(Bytes(header + "\n" + line)).Single();

    private static string ProblemOf(Action act)
    {
        var e = act.Should().Throw<DomainException>().Which;
        e.Code.Should().Be(CustomerUploadFile.FileCode);
        return (string)e.Args[0];
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
