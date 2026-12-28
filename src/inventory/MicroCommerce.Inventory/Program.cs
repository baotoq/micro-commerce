using MicroCommerce.Inventory;
using MicroCommerce.Inventory.Data;
using MicroCommerce.ServiceDefaults;
using MicroCommerce.ServiceDefaults.Calls;

var builder = WebApplication.CreateBuilder(args);

builder.AddShopService<InventoryDbContext>();

builder.Services.AddScoped<StockLevels>();
builder.Services.AddScoped<StockReservations>();

var app = builder.Build();

app.UseShopService();
app.MapForServices<InventoryCalls>();

await app.RunAsync();
