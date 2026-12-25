using System.Text.Json;

public record Asset(Guid Id, string Code, string Name, string Location, string Status, DateOnly? NextService);
public record WorkOrder(Guid Id, Guid AssetId, string Title, string Assignee, string Priority, string Status,
    DateOnly DueDate, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt);
public record AssetInput(string? Code, string? Name, string? Location, string? Status, DateOnly? NextService);
public record OrderInput(Guid AssetId, string? Title, string? Assignee, string? Priority, DateOnly? DueDate);
public record StatusInput(string? Status);
public record StoreData(List<Asset> Assets, List<WorkOrder> WorkOrders);
public sealed class DomainException(string message, int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class AssetStore
{
    private static readonly string[] AssetStatuses = ["Operational", "Maintenance", "Offline"];
    private static readonly string[] Priorities = ["Low", "Medium", "High", "Critical"];
    private static readonly string[] OrderStatuses = ["Open", "In progress", "Completed"];
    private readonly object _gate = new();
    private readonly string _path;
    private StoreData _data;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    public AssetStore(string path)
    {
        _path = Path.GetFullPath(path);
        if (File.Exists(_path))
            _data = JsonSerializer.Deserialize<StoreData>(File.ReadAllText(_path), _json)
                ?? throw new InvalidDataException("Data file is invalid.");
        else { _data = Seed(); Save(_data); }
    }

    private void Save(StoreData data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(data, _json));
        File.Move(temporary, _path, true);
    }
    private void Commit(StoreData next)
    {
        Save(next);
        _data = next;
    }
    private static string Required(string? value, string field, int max)
    {
        var clean = value?.Trim();
        if (string.IsNullOrWhiteSpace(clean) || clean.Length > max)
            throw new DomainException($"{field} must contain between 1 and {max} characters.");
        return clean;
    }
    private static string Choice(string? value, string[] choices, string field)
        => choices.FirstOrDefault(c => c.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new DomainException($"{field} must be one of: {string.Join(", ", choices)}.");
    private static bool Matches(string? query, params string[] values) =>
        string.IsNullOrWhiteSpace(query) || values.Any(v => v.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
    private static bool Filter(string? filter, string value) => string.IsNullOrWhiteSpace(filter) ||
        filter.Equals(value, StringComparison.OrdinalIgnoreCase);
    public Asset[] Assets(string? q, string? status)
    {
        lock (_gate) return _data.Assets.Where(a => Matches(q, a.Code, a.Name, a.Location) && Filter(status, a.Status))
            .OrderBy(a => a.Code).ToArray();
    }
    public WorkOrder[] Orders(string? q, string? status, string? priority)
    {
        lock (_gate) return _data.WorkOrders.Where(o => Matches(q, o.Title, o.Assignee,
                _data.Assets.First(a => a.Id == o.AssetId).Name) && Filter(status, o.Status) && Filter(priority, o.Priority))
            .OrderBy(o => o.Status == "Completed").ThenBy(o => o.DueDate).ToArray();
    }
    public Asset? Asset(Guid id) { lock (_gate) return _data.Assets.FirstOrDefault(a => a.Id == id); }
    public WorkOrder? Order(Guid id) { lock (_gate) return _data.WorkOrders.FirstOrDefault(o => o.Id == id); }
    private Asset MakeAsset(Guid id, AssetInput input)
    {
        var code = Required(input.Code, "Asset code", 24).ToUpperInvariant();
        if (_data.Assets.Any(a => a.Id != id && a.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
            throw new DomainException("Asset code already exists.", 409);
        return new Asset(id, code, Required(input.Name, "Name", 80), Required(input.Location, "Location", 80),
            Choice(input.Status, AssetStatuses, "Status"), input.NextService);
    }
    public Asset CreateAsset(AssetInput input)
    {
        lock (_gate) {
            var asset = MakeAsset(Guid.NewGuid(), input);
            Commit(_data with { Assets = [.. _data.Assets, asset] });
            return asset;
        }
    }
    public Asset UpdateAsset(Guid id, AssetInput input)
    {
        lock (_gate) {
            if (Asset(id) is null) throw new DomainException("Asset not found.", 404);
            var asset = MakeAsset(id, input);
            Commit(_data with { Assets = _data.Assets.Select(a => a.Id == id ? asset : a).ToList() });
            return asset;
        }
    }
    public void DeleteAsset(Guid id)
    {
        lock (_gate) {
            if (Asset(id) is null) throw new DomainException("Asset not found.", 404);
            if (_data.WorkOrders.Any(o => o.AssetId == id)) throw new DomainException("Asset has work orders and cannot be removed.", 409);
            Commit(_data with { Assets = _data.Assets.Where(a => a.Id != id).ToList() });
        }
    }
    private WorkOrder ApplyInput(WorkOrder order, OrderInput input)
    {
        if (Asset(input.AssetId) is null) throw new DomainException("Asset not found.", 400);
        if (input.DueDate is null) throw new DomainException("Due date is required.");
        return order with { AssetId = input.AssetId, Title = Required(input.Title, "Title", 120),
            Assignee = Required(input.Assignee, "Assignee", 80), Priority = Choice(input.Priority, Priorities, "Priority"),
            DueDate = input.DueDate.Value };
    }
    public WorkOrder CreateOrder(OrderInput input)
    {
        lock (_gate) {
            var order = ApplyInput(new WorkOrder(Guid.NewGuid(), Guid.Empty, "", "", "", "Open",
                default, DateTimeOffset.UtcNow, null), input);
            Commit(_data with { WorkOrders = [.. _data.WorkOrders, order] });
            return order;
        }
    }
    public WorkOrder UpdateOrder(Guid id, OrderInput input)
    {
        lock (_gate) {
            var existing = Order(id) ?? throw new DomainException("Work order not found.", 404);
            if (existing.Status == "Completed") throw new DomainException("Completed work orders are read-only.", 409);
            var order = ApplyInput(existing, input);
            Commit(_data with { WorkOrders = _data.WorkOrders.Select(o => o.Id == id ? order : o).ToList() });
            return order;
        }
    }
    public WorkOrder Transition(Guid id, string? requested)
    {
        lock (_gate) {
            var current = Order(id) ?? throw new DomainException("Work order not found.", 404);
            var status = Choice(requested, OrderStatuses, "Status");
            if ((current.Status, status) is not ("Open", "In progress") and not ("In progress", "Completed"))
                throw new DomainException("Work orders must progress Open → In progress → Completed.", 409);
            var updated = current with { Status = status, CompletedAt = status == "Completed" ? DateTimeOffset.UtcNow : null };
            Commit(_data with { WorkOrders = _data.WorkOrders.Select(o => o.Id == id ? updated : o).ToList() });
            return updated;
        }
    }

    public object Dashboard()
    {
        lock (_gate) {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var active = _data.WorkOrders.Where(o => o.Status != "Completed").ToArray();
            return new {
                totalAssets = _data.Assets.Count,
                operationalAssets = _data.Assets.Count(a => a.Status == "Operational"),
                activeOrders = active.Length,
                overdueOrders = active.Count(o => o.DueDate < today),
                criticalOrders = active.Count(o => o.Priority == "Critical"),
                assetHealth = AssetStatuses.Select(s => new { status = s, count = _data.Assets.Count(a => a.Status == s) }),
                orderFlow = OrderStatuses.Select(s => new { status = s, count = _data.WorkOrders.Count(o => o.Status == s) }),
                upcomingService = _data.Assets.Where(a => a.NextService.HasValue).OrderBy(a => a.NextService).Take(4).ToArray()
            };
        }
    }
    private static StoreData Seed()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var assets = new List<Asset>();
        string[][] equipment = [
            ["AC-101", "Air Compressor A", "Plant A • Utility bay", "Operational"],
            ["CV-202", "Conveyor Line B", "Plant A • Assembly", "Maintenance"],
            ["MP-303", "Hydraulic Pump", "Plant B • Press line", "Operational"],
            ["CL-404", "Cooling Tower", "Plant B • Utilities", "Offline"],
            ["FN-505", "Ventilation Fan", "Plant A • HVAC", "Operational"],
            ["MT-606", "Motor Drive 6", "Plant B • Assembly", "Operational"],
            ["GV-707", "Gateway Controller", "Plant C • Utilities", "Operational"],
            ["PK-808", "Packaging Station", "Plant C • Packaging", "Maintenance"]
        ];
        for (var i = 0; i < equipment.Length; i++)
            assets.Add(new Asset(Guid.NewGuid(), equipment[i][0], equipment[i][1], equipment[i][2], equipment[i][3], today.AddDays(i * 3 + 2)));
        string[][] work = [
            ["Replace worn conveyor belt", "Maya", "High", "In progress"],
            ["Inspect cooling tower isolation", "Arjun", "Critical", "Open"],
            ["Oil & filter inspection", "Leena", "Medium", "Open"],
            ["Quarterly lubrication", "Maya", "Low", "Completed"],
            ["Verify drive temperature readings", "Ravi", "Medium", "In progress"],
            ["Inspect packaging sensor alignment", "Leena", "High", "Open"]
        ];
        int[] indices = [1, 3, 0, 2, 5, 7];
        int[] days = [-1, 1, 3, -5, 5, 7];
        var orders = work.Select((w, i) => new WorkOrder(Guid.NewGuid(), assets[indices[i]].Id, w[0], w[1],
            w[2], w[3], today.AddDays(days[i]), DateTimeOffset.UtcNow.AddDays(-i - 1),
            w[3] == "Completed" ? DateTimeOffset.UtcNow.AddDays(-1) : null)).ToList();
        return new StoreData(assets, orders);
    }
}
