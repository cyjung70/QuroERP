namespace QuroErp.Application.Common.Persistence;

/// <summary>
/// A row a request refers to by id (database.md "회사 키", "참조 일관성"). It must belong to the signed-in company;
/// an id of another company is the same as an id that does not exist.
/// </summary>
public enum CompanyReference
{
    Item,
    Customer,
    Vendor,
    Warehouse,
    Location,
    BusinessPlace,
    TaxCode,
    Lot,
    Pallet,
}
