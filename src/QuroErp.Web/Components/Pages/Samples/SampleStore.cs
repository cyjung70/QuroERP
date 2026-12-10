namespace QuroErp.Web.Components.Pages.Samples;

/// <summary>Item of the S and M samples.</summary>
public sealed class SampleItem
{
    public long Id { get; set; }

    public string? Code { get; set; }

    public string? Name { get; set; }

    public DateOnly? ValidFrom { get; set; }

    public decimal? Qty { get; set; }

    /// <summary>Supply type P (purchased) or M (made), shown as radio cards.</summary>
    public string? Supply { get; set; } = "P";

    public string? Remarks { get; set; }

    /// <summary>In use; the S sample's status chip and its deactivate command.</summary>
    public bool Active { get; set; } = true;

    public string? UpdatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public SampleItem Copy() => (SampleItem)MemberwiseClone();
}

/// <summary>Stock of an item in a warehouse, the S sample's read-only sub-grid.</summary>
public sealed record SampleStock(string Warehouse, decimal OnHand, decimal Allocated)
{
    public decimal Available => OnHand - Allocated;
}

/// <summary>Document that moved an item, the S sample's transactions tab.</summary>
public sealed record SampleTransaction(string DocNo, DateOnly DocDt, decimal Qty);

/// <summary>Header of the SM sample.</summary>
public sealed class SampleOrder
{
    public long Id { get; set; }

    public string? OrderNo { get; set; }

    public DateOnly? OrderDt { get; set; }

    public SampleOrder Copy() => (SampleOrder)MemberwiseClone();
}

/// <summary>Line of the SM sample and target row of the MM sample.</summary>
public sealed class SampleLine
{
    public long Id { get; set; }

    public long OwnerId { get; set; }

    public string? ItemCode { get; set; }

    public decimal? Qty { get; set; }

    public SampleLine Copy() => (SampleLine)MemberwiseClone();
}

/// <summary>Source row of the MM sample.</summary>
public sealed class SampleGroup
{
    public long Id { get; set; }

    public string Code { get; set; } = "";

    public string Name { get; set; } = "";
}

/// <summary>Document of the M list sample (TASK-CORE-042): one row per document with its status.</summary>
public sealed class SampleDocument
{
    public long Id { get; set; }

    public string DocNo { get; set; } = "";

    public DateOnly DocDt { get; set; }

    public string Customer { get; set; } = "";

    public decimal Amount { get; set; }

    /// <summary>DR draft, CF confirmed, IP in progress, CL completed.</summary>
    public string Status { get; set; } = SampleStore.Draft;

    /// <summary>The translated status the grid shows; the screen sets it.</summary>
    public string? StatusName { get; set; }

    public SampleDocument Copy() => (SampleDocument)MemberwiseClone();
}

/// <summary>Search conditions of the M list sample, as a list API takes them: the document date period and the customer's start.</summary>
public sealed record SampleDocumentQuery(DateOnly? From, DateOnly? To, string? Customer);

/// <summary>
/// In-memory data of the screen type sample pages (TASK-CORE-006). Development only; real screens call the API.
/// Callers get copies, like data that went through an API.
/// </summary>
public sealed class SampleStore
{
    private readonly Lock _lock = new();
    private readonly List<SampleItem> _items =
    [
        new() { Id = 1, Code = "A100", Name = "Apple", ValidFrom = new DateOnly(2026, 1, 1), Qty = 10 },
        new() { Id = 2, Code = "B200", Name = "Banana", ValidFrom = new DateOnly(2026, 2, 1), Qty = 20 },
    ];
    private readonly List<SampleOrder> _orders = [new() { Id = 1, OrderNo = "SO2610000001", OrderDt = new DateOnly(2026, 10, 1) }];
    private readonly List<SampleLine> _lines =
    [
        new() { Id = 1, OwnerId = 1, ItemCode = "A100", Qty = 3 },
        new() { Id = 2, OwnerId = 1, ItemCode = "B200", Qty = 5 },
    ];
    private readonly List<SampleGroup> _groups = [new() { Id = 1, Code = "G1", Name = "Fruit" }, new() { Id = 2, Code = "G2", Name = "Snack" }];
    private readonly List<SampleLine> _members = [new() { Id = 1, OwnerId = 1, ItemCode = "A100", Qty = 1 }];
    private readonly Dictionary<string, SampleStock[]> _stock = new()
    {
        ["A100"] = [new("WH01", 10, 2), new("WH02", 5, 0)],
        ["B200"] = [new("WH01", 20, 5)],
    };
    private readonly Dictionary<string, SampleTransaction[]> _transactions = new()
    {
        ["A100"] = [new("PO2610000001", new DateOnly(2026, 10, 1), 15), new("SO2610000001", new DateOnly(2026, 10, 2), -3)],
    };
    private const string SampleUser = "sample";
    private long _nextId = 100;

    public const string Draft = "DR";
    public const string Confirmed = "CF";
    public const string InProgress = "IP";
    public const string Completed = "CL";

    /// <summary>The statuses of the list sample in their chip order.</summary>
    public static IReadOnlyList<string> DocumentStatuses { get; } = [Draft, Confirmed, InProgress, Completed];

    // Dated from today, so the default period (the last 30 days) finds all but the oldest one
    private readonly List<SampleDocument> _documents = Documents(DateOnly.FromDateTime(DateTime.Today));

    private static List<SampleDocument> Documents(DateOnly today) =>
    [
        new() { Id = 1, DocNo = "PO261000001", DocDt = today.AddDays(-1), Customer = "ABC Trading Co.", Amount = 1825m, Status = Draft },
        new() { Id = 2, DocNo = "PO261000002", DocDt = today.AddDays(-2), Customer = "Blue Ocean Ltd.", Amount = 420.5m, Status = Draft },
        new() { Id = 3, DocNo = "PO261000003", DocDt = today.AddDays(-3), Customer = "ABC Trading Co.", Amount = 3100m, Status = Confirmed },
        new() { Id = 4, DocNo = "PO261000004", DocDt = today.AddDays(-5), Customer = "Cedar Supply", Amount = 77m, Status = Confirmed },
        new() { Id = 5, DocNo = "PO261000005", DocDt = today.AddDays(-6), Customer = "Delta Foods", Amount = 960m, Status = Confirmed },
        new() { Id = 6, DocNo = "PO261000006", DocDt = today.AddDays(-8), Customer = "Blue Ocean Ltd.", Amount = 1500m, Status = InProgress },
        new() { Id = 7, DocNo = "PO261000007", DocDt = today.AddDays(-10), Customer = "Cedar Supply", Amount = 250m, Status = InProgress },
        new() { Id = 8, DocNo = "PO261000008", DocDt = today.AddDays(-12), Customer = "Delta Foods", Amount = 640m, Status = Completed },
        new() { Id = 9, DocNo = "PO261000009", DocDt = today.AddDays(-15), Customer = "ABC Trading Co.", Amount = 88m, Status = Completed },
        new() { Id = 10, DocNo = "PO261000010", DocDt = today.AddDays(-20), Customer = "Cedar Supply", Amount = 1200m, Status = Completed },
        new() { Id = 11, DocNo = "PO261000011", DocDt = today.AddDays(-60), Customer = "Delta Foods", Amount = 300m, Status = Completed },
    ];

    /// <summary>The conditions of each Excel request of the list sample, so the tests can check them.</summary>
    public List<SampleDocumentQuery> DocumentExports { get; } = [];

    /// <summary>
    /// The documents of the conditions and the count of each status among them, as a list API answers (screen-templates.md 2):
    /// the counts come from the server, not from the rows the screen shows.
    /// </summary>
    public (IReadOnlyList<SampleDocument> Rows, IReadOnlyList<(string Status, int Count)> Counts) FindDocuments(SampleDocumentQuery query)
    {
        lock (_lock)
        {
            var rows = DocumentsOf(query);
            var counts = DocumentStatuses.Select(s => (s, rows.Count(r => r.Status == s))).Where(c => c.Item2 > 0).ToList();
            return (rows, counts);
        }
    }

    /// <summary>
    /// The list API's .xlsx: every document of the conditions (a real API writes it with the server's ClosedXML writer). The
    /// conditions are kept in <see cref="DocumentExports"/>.
    /// </summary>
    public byte[] DocumentsXlsx(SampleDocumentQuery query, string sheetName, IReadOnlyList<string> titles)
    {
        lock (_lock)
        {
            DocumentExports.Add(query);
            return Screens.QuroExcel.Create(sheetName, titles,
                DocumentsOf(query).Select(d => (IReadOnlyList<object?>)[d.DocNo, d.DocDt, d.Customer, d.Amount, d.Status]));
        }
    }

    private List<SampleDocument> DocumentsOf(SampleDocumentQuery query) =>
    [
        .. _documents.Where(d => (query.From is null || d.DocDt >= query.From) && (query.To is null || d.DocDt <= query.To)
                                 && (string.IsNullOrWhiteSpace(query.Customer)
                                     || d.Customer.StartsWith(query.Customer.Trim(), StringComparison.OrdinalIgnoreCase)))
                     .OrderByDescending(d => d.DocNo)
                     .Select(d => d.Copy()),
    ];

    public SampleItem? FindItem(string? code)
    {
        lock (_lock)
        {
            return _items.FirstOrDefault(i => i.Code == code)?.Copy();
        }
    }

    /// <summary>How often <see cref="Stock"/> was read, so the sample tests can check that a tab reads once.</summary>
    public int StockReads { get; private set; }

    public IReadOnlyList<SampleStock> Stock(string? itemCode)
    {
        lock (_lock)
        {
            StockReads++;
            return itemCode is not null && _stock.TryGetValue(itemCode, out var stock) ? [.. stock] : [];
        }
    }

    public IReadOnlyList<SampleTransaction> Transactions(string? itemCode)
    {
        lock (_lock)
        {
            return itemCode is not null && _transactions.TryGetValue(itemCode, out var rows) ? [.. rows] : [];
        }
    }

    public IReadOnlyList<SampleItem> Items()
    {
        lock (_lock)
        {
            return [.. _items.OrderBy(i => i.Code).Select(i => i.Copy())];
        }
    }

    public SampleItem SaveItem(SampleItem item)
    {
        lock (_lock)
        {
            var saved = item.Copy();
            saved.UpdatedBy = SampleUser;
            saved.UpdatedAt = DateTimeOffset.Now;
            Upsert(_items, saved, i => i.Id, (i, id) => i.Id = id);
            return saved.Copy();
        }
    }

    /// <summary>Puts a stored item in or out of use and returns it as stored.</summary>
    public SampleItem SetItemActive(long id, bool active)
    {
        lock (_lock)
        {
            var item = _items.Single(i => i.Id == id);
            item.Active = active;
            item.UpdatedBy = SampleUser;
            item.UpdatedAt = DateTimeOffset.Now;
            return item.Copy();
        }
    }

    public void SaveItems(IEnumerable<SampleItem> added, IEnumerable<SampleItem> updated, IEnumerable<long> deleted)
    {
        lock (_lock)
        {
            foreach (var item in added.Concat(updated))
            {
                Upsert(_items, item.Copy(), i => i.Id, (i, id) => i.Id = id);
            }
            _items.RemoveAll(i => deleted.Contains(i.Id));
        }
    }

    public void DeleteItem(long id)
    {
        lock (_lock)
        {
            _items.RemoveAll(i => i.Id == id);
        }
    }

    /// <summary>Orders for the document search dialog.</summary>
    public IReadOnlyList<SampleOrder> FindOrders(string? keyword)
    {
        lock (_lock)
        {
            return [.. _orders.Where(o => string.IsNullOrWhiteSpace(keyword) || (o.OrderNo?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false))
                              .OrderBy(o => o.OrderNo).Select(o => o.Copy())];
        }
    }

    public (SampleOrder Order, IReadOnlyList<SampleLine> Lines)? FindOrder(string? orderNo)
    {
        lock (_lock)
        {
            var order = _orders.FirstOrDefault(o => o.OrderNo == orderNo);
            return order is null ? null : (order.Copy(), LinesOf(_lines, order.Id));
        }
    }

    public (SampleOrder Order, IReadOnlyList<SampleLine> Lines) SaveOrder(
        SampleOrder order, IEnumerable<SampleLine> added, IEnumerable<SampleLine> updated, IEnumerable<SampleLine> deleted)
    {
        lock (_lock)
        {
            var saved = order.Copy();
            Upsert(_orders, saved, o => o.Id, (o, id) => o.Id = id);
            SaveLines(_lines, saved.Id, added, updated, deleted);
            return (saved.Copy(), LinesOf(_lines, saved.Id));
        }
    }

    public void DeleteOrder(long id)
    {
        lock (_lock)
        {
            _orders.RemoveAll(o => o.Id == id);
            _lines.RemoveAll(l => l.OwnerId == id);
        }
    }

    public IReadOnlyList<SampleGroup> Groups()
    {
        lock (_lock)
        {
            return [.. _groups];
        }
    }

    public IReadOnlyList<SampleLine> Members(long groupId)
    {
        lock (_lock)
        {
            return LinesOf(_members, groupId);
        }
    }

    public void SaveMembers(long groupId, IEnumerable<SampleLine> added, IEnumerable<SampleLine> updated, IEnumerable<SampleLine> deleted)
    {
        lock (_lock)
        {
            SaveLines(_members, groupId, added, updated, deleted);
        }
    }

    private void SaveLines(List<SampleLine> lines, long ownerId, IEnumerable<SampleLine> added, IEnumerable<SampleLine> updated, IEnumerable<SampleLine> deleted)
    {
        foreach (var line in added.Concat(updated))
        {
            var copy = line.Copy();
            copy.OwnerId = ownerId;
            Upsert(lines, copy, l => l.Id, (l, id) => l.Id = id);
        }
        var deletedIds = deleted.Select(l => l.Id).ToHashSet();
        lines.RemoveAll(l => deletedIds.Contains(l.Id));
    }

    private static List<SampleLine> LinesOf(List<SampleLine> lines, long ownerId) =>
        [.. lines.Where(l => l.OwnerId == ownerId).OrderBy(l => l.Id).Select(l => l.Copy())];

    private void Upsert<T>(List<T> list, T value, Func<T, long> id, Action<T, long> setId)
    {
        if (id(value) == 0)
        {
            setId(value, ++_nextId);
            list.Add(value);
            return;
        }
        var index = list.FindIndex(v => id(v) == id(value));
        if (index >= 0)
        {
            list[index] = value;
        }
    }
}
