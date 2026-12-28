using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Buying.Data.Migrations;

/// <inheritdoc />
public partial class OrdersInCheckout : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "order_lines",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "orders",
            schema: "buying");

        migrationBuilder.CreateTable(
            name: "purchases",
            schema: "buying",
            columns: table => new
            {
                order_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_purchases", x => x.order_id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "purchases",
            schema: "buying");

        migrationBuilder.CreateTable(
            name: "orders",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                items_total = table.Column<long>(type: "bigint", nullable: false),
                paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                placed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                shipping_fee = table.Column<long>(type: "bigint", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                total = table.Column<long>(type: "bigint", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                delivery_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                delivery_province = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                delivery_recipient_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                delivery_street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                delivery_ward = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_orders", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "order_lines",
            schema: "buying",
            columns: table => new
            {
                order_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                unit_price = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_order_lines", x => new { x.order_id, x.product_id });
                table.ForeignKey(
                    name: "FK_order_lines_orders_order_id",
                    column: x => x.order_id,
                    principalSchema: "buying",
                    principalTable: "orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_orders_account_id_open",
            schema: "buying",
            table: "orders",
            column: "account_id",
            unique: true,
            filter: "status = 'AwaitingPayment'");

        migrationBuilder.CreateIndex(
            name: "ix_orders_account_id_placed_at",
            schema: "buying",
            table: "orders",
            columns: new[] { "account_id", "placed_at" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "ix_orders_placed_at",
            schema: "buying",
            table: "orders",
            column: "placed_at",
            descending: new bool[0]);
    }
}
