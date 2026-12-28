using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Buying.Data.Migrations;

/// <inheritdoc />
public partial class AddCartsAndCheckouts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "buying");

        migrationBuilder.CreateTable(
            name: "carts",
            schema: "buying",
            columns: table => new
            {
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_carts", x => x.account_id);
            });

        migrationBuilder.CreateTable(
            name: "checkouts",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                placed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                delivery_recipient_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                delivery_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                delivery_street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                delivery_ward = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                delivery_province = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                items_total = table.Column<long>(type: "bigint", nullable: false),
                shipping_total = table.Column<long>(type: "bigint", nullable: false),
                total = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_checkouts", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "cart_lines",
            schema: "buying",
            columns: table => new
            {
                variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cart_lines", x => new { x.account_id, x.variant_id });
                table.ForeignKey(
                    name: "FK_cart_lines_carts_account_id",
                    column: x => x.account_id,
                    principalSchema: "buying",
                    principalTable: "carts",
                    principalColumn: "account_id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "checkout_merchants",
            schema: "buying",
            columns: table => new
            {
                merchant_id = table.Column<Guid>(type: "uuid", nullable: false),
                checkout_id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                subtotal = table.Column<long>(type: "bigint", nullable: false),
                shipping_fee = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_checkout_merchants", x => new { x.checkout_id, x.merchant_id });
                table.ForeignKey(
                    name: "FK_checkout_merchants_checkouts_checkout_id",
                    column: x => x.checkout_id,
                    principalSchema: "buying",
                    principalTable: "checkouts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "order_lines",
            schema: "buying",
            columns: table => new
            {
                variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                checkout_id = table.Column<Guid>(type: "uuid", nullable: false),
                merchant_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                product_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                option_values = table.Column<List<string>>(type: "text[]", nullable: false),
                unit_price = table.Column<long>(type: "bigint", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_order_lines", x => new { x.checkout_id, x.variant_id });
                table.ForeignKey(
                    name: "FK_order_lines_checkouts_checkout_id",
                    column: x => x.checkout_id,
                    principalSchema: "buying",
                    principalTable: "checkouts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_checkouts_account_id_open",
            schema: "buying",
            table: "checkouts",
            column: "account_id",
            unique: true,
            filter: "status = 'AwaitingPayment'");

        migrationBuilder.CreateIndex(
            name: "ix_checkouts_account_id_placed_at",
            schema: "buying",
            table: "checkouts",
            columns: new[] { "account_id", "placed_at" },
            descending: new[] { false, true });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "cart_lines",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "checkout_merchants",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "order_lines",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "carts",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "checkouts",
            schema: "buying");
    }
}
