using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Buying.Data.Migrations;

/// <inheritdoc />
public partial class AddPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "version",
            schema: "buying",
            table: "checkouts",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "payment_attempts",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                received_amount = table.Column<long>(type: "bigint", nullable: true),
                received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                checkout_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payment_attempts", x => x.id);
                table.ForeignKey(
                    name: "FK_payment_attempts_checkouts_checkout_id",
                    column: x => x.checkout_id,
                    principalSchema: "buying",
                    principalTable: "checkouts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "refunds",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                cause = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                checkout_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_refunds", x => x.id);
                table.ForeignKey(
                    name: "FK_refunds_checkouts_checkout_id",
                    column: x => x.checkout_id,
                    principalSchema: "buying",
                    principalTable: "checkouts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_payment_attempts_checkout_id",
            schema: "buying",
            table: "payment_attempts",
            column: "checkout_id");

        migrationBuilder.CreateIndex(
            name: "ix_refunds_attempt_id",
            schema: "buying",
            table: "refunds",
            column: "attempt_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_refunds_checkout_id",
            schema: "buying",
            table: "refunds",
            column: "checkout_id");

        migrationBuilder.CreateIndex(
            name: "ix_refunds_requested_at",
            schema: "buying",
            table: "refunds",
            column: "requested_at",
            descending: new bool[0]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payment_attempts",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "refunds",
            schema: "buying");

        migrationBuilder.DropColumn(
            name: "version",
            schema: "buying",
            table: "checkouts");
    }
}
