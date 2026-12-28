using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Catalog.Data.Migrations;

/// <inheritdoc />
public partial class OneShop : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "price",
            schema: "catalog",
            table: "products",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<int>(
            name: "stock",
            schema: "catalog",
            table: "products",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        // A Product keeps its lowest price and all of its stock. What an operator removed comes back as a Draft.
        migrationBuilder.Sql("""
            UPDATE catalog.products p
            SET price = v.price, stock = v.stock, status = CASE p.status WHEN 'Removed' THEN 'Draft' ELSE p.status END
            FROM (SELECT product_id, min(price) AS price, least(sum(stock), 2147483647)::integer AS stock FROM catalog.variants GROUP BY product_id) v
            WHERE v.product_id = p.id;
            """);

        // The Orders they were held for are gone (the Buying area's OneShop).
        migrationBuilder.Sql("DELETE FROM catalog.reservations;");

        // Merchants had an area and a schema of their own.
        migrationBuilder.Sql("DROP SCHEMA IF EXISTS accounts CASCADE;");

        migrationBuilder.DropTable(
            name: "variants",
            schema: "catalog");

        migrationBuilder.DropIndex(
            name: "ix_products_merchant_id_created_at",
            schema: "catalog",
            table: "products");

        migrationBuilder.DropColumn(
            name: "merchant_id",
            schema: "catalog",
            table: "products");

        migrationBuilder.DropColumn(
            name: "options",
            schema: "catalog",
            table: "products");

        migrationBuilder.RenameColumn(
            name: "variant_id",
            schema: "catalog",
            table: "reservations",
            newName: "product_id");

        migrationBuilder.RenameColumn(
            name: "checkout_id",
            schema: "catalog",
            table: "reservations",
            newName: "order_id");

        migrationBuilder.RenameIndex(
            name: "ix_reservations_variant_id_reserved",
            schema: "catalog",
            table: "reservations",
            newName: "ix_reservations_product_id_reserved");

        migrationBuilder.CreateIndex(
            name: "ix_products_created_at",
            schema: "catalog",
            table: "products",
            column: "created_at",
            descending: new bool[0]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_products_created_at",
            schema: "catalog",
            table: "products");

        migrationBuilder.DropColumn(
            name: "price",
            schema: "catalog",
            table: "products");

        migrationBuilder.DropColumn(
            name: "stock",
            schema: "catalog",
            table: "products");

        migrationBuilder.RenameColumn(
            name: "product_id",
            schema: "catalog",
            table: "reservations",
            newName: "variant_id");

        migrationBuilder.RenameColumn(
            name: "order_id",
            schema: "catalog",
            table: "reservations",
            newName: "checkout_id");

        migrationBuilder.RenameIndex(
            name: "ix_reservations_product_id_reserved",
            schema: "catalog",
            table: "reservations",
            newName: "ix_reservations_variant_id_reserved");

        migrationBuilder.AddColumn<Guid>(
            name: "merchant_id",
            schema: "catalog",
            table: "products",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<string>(
            name: "options",
            schema: "catalog",
            table: "products",
            type: "jsonb",
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateTable(
            name: "variants",
            schema: "catalog",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                option_values = table.Column<List<string>>(type: "text[]", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                price = table.Column<long>(type: "bigint", nullable: false),
                stock = table.Column<int>(type: "integer", nullable: false),
                weight_grams = table.Column<int>(type: "integer", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_variants", x => x.id);
                table.ForeignKey(
                    name: "FK_variants_products_product_id",
                    column: x => x.product_id,
                    principalSchema: "catalog",
                    principalTable: "products",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_products_merchant_id_created_at",
            schema: "catalog",
            table: "products",
            columns: new[] { "merchant_id", "created_at" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "IX_variants_product_id",
            schema: "catalog",
            table: "variants",
            column: "product_id");
    }
}
