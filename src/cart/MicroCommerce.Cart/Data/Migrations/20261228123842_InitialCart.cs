using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.Carts.Data.Migrations;

/// <inheritdoc />
public partial class InitialCart : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "carts",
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
            name: "purchases",
            columns: table => new
            {
                order_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_purchases", x => x.order_id);
            });

        migrationBuilder.CreateTable(
            name: "cart_lines",
            columns: table => new
            {
                product_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_cart_lines", x => new { x.account_id, x.product_id });
                table.ForeignKey(
                    name: "FK_cart_lines_carts_account_id",
                    column: x => x.account_id,
                    principalTable: "carts",
                    principalColumn: "account_id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "cart_lines");

        migrationBuilder.DropTable(
            name: "purchases");

        migrationBuilder.DropTable(
            name: "carts");
    }
}
