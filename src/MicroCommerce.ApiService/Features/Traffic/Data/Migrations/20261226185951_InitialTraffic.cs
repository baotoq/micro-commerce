using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Traffic.Data.Migrations;

/// <inheritdoc />
public partial class InitialTraffic : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "traffic");

        migrationBuilder.CreateTable(
            name: "product_searches",
            schema: "traffic",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                searched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                keyword = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_searches", x => new { x.searched_at, x.id });
            });

        migrationBuilder.CreateTable(
            name: "product_views",
            schema: "traffic",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                merchant_id = table.Column<Guid>(type: "uuid", nullable: false),
                viewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                search_keyword = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_views", x => new { x.merchant_id, x.viewed_at, x.id });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "product_searches",
            schema: "traffic");

        migrationBuilder.DropTable(
            name: "product_views",
            schema: "traffic");
    }
}
