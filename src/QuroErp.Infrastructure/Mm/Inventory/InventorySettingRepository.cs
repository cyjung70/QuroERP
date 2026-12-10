using System.Data;
using Dapper;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Inventory;

internal sealed class InventorySettingRepository : IInventorySettingRepository
{
    // One row per company (ux_mm_inventory_setting_company_id)
    private const string Select = """
        SELECT negative_stock_mode, over_receipt_mode, allow_cost_adjustment_edit, updated_at, updated_by
        FROM mm_inventory_setting
        WHERE company_id = @CompanyId
        """;

    private const string Update = """
        UPDATE mm_inventory_setting
        SET negative_stock_mode = @NegativeStockMode, over_receipt_mode = @OverReceiptMode,
            allow_cost_adjustment_edit = @AllowCostAdjustmentEdit, updated_at = now(), updated_by = @UpdatedBy
        WHERE company_id = @CompanyId AND updated_at = @ExpectedUpdatedAt
        RETURNING negative_stock_mode, over_receipt_mode, allow_cost_adjustment_edit, updated_at, updated_by
        """;

    public async Task<InventorySettingRow?> GetAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Select, companyId, null, transaction, cancellationToken));
        return row?.ToSetting();
    }

    public async Task<InventorySettingRow?> UpdateAsync(
        string negativeStockMode, string overReceiptMode, bool allowCostAdjustmentEdit, DateTimeOffset expectedUpdatedAt, string updatedBy,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(CompanySql.Command(
            Update,
            companyId,
            // Npgsql only accepts UTC values for timestamptz parameters
            new
            {
                NegativeStockMode = negativeStockMode,
                OverReceiptMode = overReceiptMode,
                AllowCostAdjustmentEdit = allowCostAdjustmentEdit,
                ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime,
                UpdatedBy = updatedBy,
            },
            transaction,
            cancellationToken));
        return row?.ToSetting();
    }

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(string NegativeStockMode, string OverReceiptMode, bool AllowCostAdjustmentEdit, DateTime UpdatedAt, string UpdatedBy)
    {
        public InventorySettingRow ToSetting() => new(
            NegativeStockMode, OverReceiptMode, AllowCostAdjustmentEdit, new DateTimeOffset(DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc)), UpdatedBy);
    }
}
