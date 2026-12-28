using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Buying.Data.Migrations;

/// <inheritdoc />
public partial class OneShop : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Carts and Checkouts name Variants and Merchants, which no longer exist. It is sample data, so it isn't converted.
        migrationBuilder.Sql("DELETE FROM buying.carts; DELETE FROM buying.checkouts;");

        migrationBuilder.DropForeignKey(
            name: "FK_order_lines_checkouts_checkout_id",
            schema: "buying",
            table: "order_lines");

        migrationBuilder.DropForeignKey(
            name: "FK_payment_attempts_checkouts_checkout_id",
            schema: "buying",
            table: "payment_attempts");

        migrationBuilder.DropForeignKey(
            name: "FK_refunds_checkouts_checkout_id",
            schema: "buying",
            table: "refunds");

        migrationBuilder.DropTable(
            name: "checkout_merchants",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "checkouts",
            schema: "buying");

        migrationBuilder.DropPrimaryKey(
            name: "PK_order_lines",
            schema: "buying",
            table: "order_lines");

        migrationBuilder.DropColumn(
            name: "checkout_id",
            schema: "buying",
            table: "order_lines");

        migrationBuilder.DropColumn(
            name: "variant_id",
            schema: "buying",
            table: "order_lines");

        migrationBuilder.DropColumn(
            name: "option_values",
            schema: "buying",
            table: "order_lines");

        migrationBuilder.RenameColumn(
            name: "checkout_id",
            schema: "buying",
            table: "refunds",
            newName: "order_id");

        migrationBuilder.RenameIndex(
            name: "IX_refunds_checkout_id",
            schema: "buying",
            table: "refunds",
            newName: "IX_refunds_order_id");

        migrationBuilder.RenameColumn(
            name: "checkout_id",
            schema: "buying",
            table: "payment_attempts",
            newName: "order_id");

        migrationBuilder.RenameIndex(
            name: "IX_payment_attempts_checkout_id",
            schema: "buying",
            table: "payment_attempts",
            newName: "IX_payment_attempts_order_id");

        migrationBuilder.RenameColumn(
            name: "merchant_id",
            schema: "buying",
            table: "order_lines",
            newName: "order_id");

        migrationBuilder.RenameColumn(
            name: "variant_id",
            schema: "buying",
            table: "cart_lines",
            newName: "product_id");

        migrationBuilder.AddPrimaryKey(
            name: "PK_order_lines",
            schema: "buying",
            table: "order_lines",
            columns: new[] { "order_id", "product_id" });

        migrationBuilder.CreateTable(
            name: "orders",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                placed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                delivery_recipient_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                delivery_phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                delivery_street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                delivery_ward = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                delivery_province = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                items_total = table.Column<long>(type: "bigint", nullable: false),
                shipping_fee = table.Column<long>(type: "bigint", nullable: false),
                total = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_orders", x => x.id);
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

        migrationBuilder.AddForeignKey(
            name: "FK_order_lines_orders_order_id",
            schema: "buying",
            table: "order_lines",
            column: "order_id",
            principalSchema: "buying",
            principalTable: "orders",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_payment_attempts_orders_order_id",
            schema: "buying",
            table: "payment_attempts",
            column: "order_id",
            principalSchema: "buying",
            principalTable: "orders",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_refunds_orders_order_id",
            schema: "buying",
            table: "refunds",
            column: "order_id",
            principalSchema: "buying",
            principalTable: "orders",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_order_lines_orders_order_id",
            schema: "buying",
            table: "order_lines");

        migrationBuilder.DropForeignKey(
            name: "FK_payment_attempts_orders_order_id",
            schema: "buying",
            table: "payment_attempts");

        migrationBuilder.DropForeignKey(
            name: "FK_refunds_orders_order_id",
            schema: "buying",
            table: "refunds");

        migrationBuilder.DropTable(
            name: "orders",
            schema: "buying");

        migrationBuilder.DropPrimaryKey(
            name: "PK_order_lines",
            schema: "buying",
            table: "order_lines");

        migrationBuilder.RenameColumn(
            name: "order_id",
            schema: "buying",
            table: "refunds",
            newName: "checkout_id");

        migrationBuilder.RenameIndex(
            name: "IX_refunds_order_id",
            schema: "buying",
            table: "refunds",
            newName: "IX_refunds_checkout_id");

        migrationBuilder.RenameColumn(
            name: "order_id",
            schema: "buying",
            table: "payment_attempts",
            newName: "checkout_id");

        migrationBuilder.RenameIndex(
            name: "IX_payment_attempts_order_id",
            schema: "buying",
            table: "payment_attempts",
            newName: "IX_payment_attempts_checkout_id");

        migrationBuilder.RenameColumn(
            name: "order_id",
            schema: "buying",
            table: "order_lines",
            newName: "merchant_id");

        migrationBuilder.RenameColumn(
            name: "product_id",
            schema: "buying",
            table: "cart_lines",
            newName: "variant_id");

        migrationBuilder.AddColumn<Guid>(
            name: "checkout_id",
            schema: "buying",
            table: "order_lines",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "variant_id",
            schema: "buying",
            table: "order_lines",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<List<string>>(
            name: "option_values",
            schema: "buying",
            table: "order_lines",
            type: "text[]",
            nullable: false);

        migrationBuilder.AddPrimaryKey(
            name: "PK_order_lines",
            schema: "buying",
            table: "order_lines",
            columns: new[] { "checkout_id", "variant_id" });

        migrationBuilder.CreateTable(
            name: "checkouts",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                items_total = table.Column<long>(type: "bigint", nullable: false),
                placed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                shipping_total = table.Column<long>(type: "bigint", nullable: false),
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
                table.PrimaryKey("PK_checkouts", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "checkout_merchants",
            schema: "buying",
            columns: table => new
            {
                checkout_id = table.Column<Guid>(type: "uuid", nullable: false),
                merchant_id = table.Column<Guid>(type: "uuid", nullable: false),
                shipping_fee = table.Column<long>(type: "bigint", nullable: false),
                shop_name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                subtotal = table.Column<long>(type: "bigint", nullable: false)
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

        migrationBuilder.AddForeignKey(
            name: "FK_order_lines_checkouts_checkout_id",
            schema: "buying",
            table: "order_lines",
            column: "checkout_id",
            principalSchema: "buying",
            principalTable: "checkouts",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_payment_attempts_checkouts_checkout_id",
            schema: "buying",
            table: "payment_attempts",
            column: "checkout_id",
            principalSchema: "buying",
            principalTable: "checkouts",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_refunds_checkouts_checkout_id",
            schema: "buying",
            table: "refunds",
            column: "checkout_id",
            principalSchema: "buying",
            principalTable: "checkouts",
            principalColumn: "id",
            onDelete: ReferentialAction.Cascade);
    }
}
