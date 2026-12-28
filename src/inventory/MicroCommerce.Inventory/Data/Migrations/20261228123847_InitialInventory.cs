using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.Inventory.Data.Migrations;

/// <inheritdoc />
public partial class InitialInventory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "reservations",
            columns: table => new
            {
                order_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                hold_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_reservations", x => new { x.order_id, x.product_id });
            });

        migrationBuilder.CreateTable(
            name: "stock_items",
            columns: table => new
            {
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                stock = table.Column<int>(type: "integer", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_stock_items", x => x.product_id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_reservations_product_id_reserved",
            table: "reservations",
            column: "product_id",
            filter: "state = 'Reserved'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "reservations");

        migrationBuilder.DropTable(
            name: "stock_items");
    }
}
