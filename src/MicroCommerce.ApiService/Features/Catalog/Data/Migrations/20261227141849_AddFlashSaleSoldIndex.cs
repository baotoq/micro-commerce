using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Catalog.Data.Migrations;

/// <inheritdoc />
public partial class AddFlashSaleSoldIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_reservations_flash_sale_id_variant_id",
            schema: "catalog",
            table: "reservations",
            columns: new[] { "flash_sale_id", "variant_id" },
            filter: "flash_sale_id IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_reservations_flash_sale_id_variant_id",
            schema: "catalog",
            table: "reservations");
    }
}
