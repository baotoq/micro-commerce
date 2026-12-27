using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Buying.Data.Migrations;

/// <inheritdoc />
public partial class RemoveVouchers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_checkout_merchants_vouchers_voucher_id",
            schema: "buying",
            table: "checkout_merchants");

        migrationBuilder.DropTable(
            name: "vouchers",
            schema: "buying");

        migrationBuilder.DropIndex(
            name: "ix_checkout_merchants_voucher_id",
            schema: "buying",
            table: "checkout_merchants");

        migrationBuilder.DropColumn(
            name: "discount_total",
            schema: "buying",
            table: "checkouts");

        migrationBuilder.DropColumn(
            name: "discount",
            schema: "buying",
            table: "checkout_merchants");

        migrationBuilder.DropColumn(
            name: "voucher_code",
            schema: "buying",
            table: "checkout_merchants");

        migrationBuilder.DropColumn(
            name: "voucher_id",
            schema: "buying",
            table: "checkout_merchants");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "discount_total",
            schema: "buying",
            table: "checkouts",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "discount",
            schema: "buying",
            table: "checkout_merchants",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "voucher_code",
            schema: "buying",
            table: "checkout_merchants",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "voucher_id",
            schema: "buying",
            table: "checkout_merchants",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "vouchers",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                merchant_id = table.Column<Guid>(type: "uuid", nullable: false),
                minimum_spend = table.Column<long>(type: "bigint", nullable: true),
                starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                total_uses = table.Column<int>(type: "integer", nullable: false),
                uses_per_account = table.Column<int>(type: "integer", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                discount_amount = table.Column<long>(type: "bigint", nullable: true),
                discount_limit = table.Column<long>(type: "bigint", nullable: true),
                discount_percent = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_vouchers", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_checkout_merchants_voucher_id",
            schema: "buying",
            table: "checkout_merchants",
            column: "voucher_id");

        migrationBuilder.CreateIndex(
            name: "ix_vouchers_merchant_id_code",
            schema: "buying",
            table: "vouchers",
            columns: new[] { "merchant_id", "code" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_checkout_merchants_vouchers_voucher_id",
            schema: "buying",
            table: "checkout_merchants",
            column: "voucher_id",
            principalSchema: "buying",
            principalTable: "vouchers",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }
}
