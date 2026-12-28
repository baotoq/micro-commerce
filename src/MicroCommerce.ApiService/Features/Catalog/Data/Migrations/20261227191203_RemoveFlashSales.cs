using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Catalog.Data.Migrations;

/// <inheritdoc />
public partial class RemoveFlashSales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "flash_sale_offers",
            schema: "catalog");

        migrationBuilder.DropTable(
            name: "flash_sales",
            schema: "catalog");

        migrationBuilder.DropIndex(
            name: "ix_reservations_flash_sale_id_variant_id",
            schema: "catalog",
            table: "reservations");

        migrationBuilder.DropColumn(
            name: "account_id",
            schema: "catalog",
            table: "reservations");

        migrationBuilder.DropColumn(
            name: "flash_sale_id",
            schema: "catalog",
            table: "reservations");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "account_id",
            schema: "catalog",
            table: "reservations",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "flash_sale_id",
            schema: "catalog",
            table: "reservations",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "flash_sales",
            schema: "catalog",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                limit_per_account = table.Column<int>(type: "integer", nullable: true),
                merchant_id = table.Column<Guid>(type: "uuid", nullable: false),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_flash_sales", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "flash_sale_offers",
            schema: "catalog",
            columns: table => new
            {
                flash_sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                price = table.Column<long>(type: "bigint", nullable: false),
                units = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_flash_sale_offers", x => new { x.flash_sale_id, x.variant_id });
                table.ForeignKey(
                    name: "FK_flash_sale_offers_flash_sales_flash_sale_id",
                    column: x => x.flash_sale_id,
                    principalSchema: "catalog",
                    principalTable: "flash_sales",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_reservations_flash_sale_id_variant_id",
            schema: "catalog",
            table: "reservations",
            columns: new[] { "flash_sale_id", "variant_id" },
            filter: "flash_sale_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_flash_sale_offers_variant_id",
            schema: "catalog",
            table: "flash_sale_offers",
            column: "variant_id");

        migrationBuilder.CreateIndex(
            name: "ix_flash_sales_merchant_id_starts_at",
            schema: "catalog",
            table: "flash_sales",
            columns: new[] { "merchant_id", "starts_at" });
    }
}
