using MicroCommerce.Carts;
using MicroCommerce.Carts.Data;
using MicroCommerce.Contracts.Catalog.V1;
using MicroCommerce.Contracts.Inventory.V1;
using MicroCommerce.ServiceDefaults;
using MicroCommerce.ServiceDefaults.Calls;

var builder = WebApplication.CreateBuilder(args);

builder.AddShopService<CartDbContext>();

builder.Services.AddOptions<CartOptions>().BindConfiguration(CartOptions.Section)
    .Validate(o => o.IsValid, "Cart: ShippingFee must be above 0.")
    .ValidateOnStart();
builder.Services.AddScoped<BuyerCart>();

builder.Services.AddServiceClient<CatalogService.CatalogServiceClient>("Catalog");
builder.Services.AddScoped<ICatalogClient, GrpcCatalogClient>();
builder.Services.AddExceptionHandler<CatalogUnavailableHandler>();
builder.Services.AddServiceClient<InventoryService.InventoryServiceClient>("Inventory");
builder.Services.AddScoped<IInventoryClient, GrpcInventoryClient>();

var app = builder.Build();

app.UseShopService();
app.MapForServices<CartCalls>();

await app.RunAsync();
