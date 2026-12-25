using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
var dataFile = builder.Configuration["AssetCare:DataFile"] ?? Path.Combine(builder.Environment.ContentRootPath, "data", "assetcare.json");
builder.Services.AddSingleton(new AssetStore(dataFile));
var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");
api.MapGet("/health", () => Results.Ok(new { status = "ok" }));
api.MapGet("/dashboard", (AssetStore store) => Results.Ok(store.Dashboard()));
api.MapGet("/assets", (AssetStore store, string? q, string? status) => Results.Ok(store.Assets(q, status)));
api.MapGet("/assets/{id:guid}", (AssetStore store, Guid id) => store.Asset(id) is { } asset ? Results.Ok(asset) : Results.NotFound());
api.MapPost("/assets", (AssetStore store, AssetInput input) => Execute(() => {
    var asset = store.CreateAsset(input);
    return Results.Created($"/api/assets/{asset.Id}", asset);
}));
api.MapPut("/assets/{id:guid}", (AssetStore store, Guid id, AssetInput input) =>
    Execute(() => Results.Ok(store.UpdateAsset(id, input))));
api.MapDelete("/assets/{id:guid}", (AssetStore store, Guid id) =>
    Execute(() => { store.DeleteAsset(id); return Results.NoContent(); }));
api.MapGet("/work-orders", (AssetStore store, string? q, string? status, string? priority) =>
    Results.Ok(store.Orders(q, status, priority)));
api.MapGet("/work-orders/{id:guid}", (AssetStore store, Guid id) =>
    store.Order(id) is { } order ? Results.Ok(order) : Results.NotFound());
api.MapPost("/work-orders", (AssetStore store, OrderInput input) => Execute(() => {
    var order = store.CreateOrder(input);
    return Results.Created($"/api/work-orders/{order.Id}", order);
}));
api.MapPut("/work-orders/{id:guid}", (AssetStore store, Guid id, OrderInput input) =>
    Execute(() => Results.Ok(store.UpdateOrder(id, input))));
api.MapPatch("/work-orders/{id:guid}/status", (AssetStore store, Guid id, StatusInput input) =>
    Execute(() => Results.Ok(store.Transition(id, input.Status))));
app.Run();

static IResult Execute(Func<IResult> action)
{
    try { return action(); }
    catch (DomainException e) { return Results.Problem(statusCode: e.StatusCode, title: e.Message); }
}
