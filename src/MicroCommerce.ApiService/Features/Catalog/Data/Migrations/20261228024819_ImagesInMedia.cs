using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Catalog.Data.Migrations;

/// <inheritdoc />
public partial class ImagesInMedia : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // These files are in the API's old blob container, which nothing reads any more (039).
        migrationBuilder.Sql("DELETE FROM catalog.product_images;");

        migrationBuilder.DropPrimaryKey(
            name: "PK_product_images",
            schema: "catalog",
            table: "product_images");

        migrationBuilder.DropIndex(
            name: "IX_product_images_product_id",
            schema: "catalog",
            table: "product_images");

        migrationBuilder.DropColumn(
            name: "format",
            schema: "catalog",
            table: "product_images");

        migrationBuilder.DropColumn(
            name: "size_bytes",
            schema: "catalog",
            table: "product_images");

        migrationBuilder.DropColumn(
            name: "uploaded_at",
            schema: "catalog",
            table: "product_images");

        migrationBuilder.AddPrimaryKey(
            name: "PK_product_images",
            schema: "catalog",
            table: "product_images",
            columns: new[] { "product_id", "id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_product_images",
            schema: "catalog",
            table: "product_images");

        migrationBuilder.AddColumn<string>(
            name: "format",
            schema: "catalog",
            table: "product_images",
            type: "character varying(8)",
            maxLength: 8,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<long>(
            name: "size_bytes",
            schema: "catalog",
            table: "product_images",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "uploaded_at",
            schema: "catalog",
            table: "product_images",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

        migrationBuilder.AddPrimaryKey(
            name: "PK_product_images",
            schema: "catalog",
            table: "product_images",
            column: "id");

        migrationBuilder.CreateIndex(
            name: "IX_product_images_product_id",
            schema: "catalog",
            table: "product_images",
            column: "product_id");
    }
}
