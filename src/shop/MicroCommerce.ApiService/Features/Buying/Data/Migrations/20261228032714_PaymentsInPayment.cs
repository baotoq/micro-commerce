using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Buying.Data.Migrations;

/// <inheritdoc />
public partial class PaymentsInPayment : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "paid_at",
            schema: "buying",
            table: "orders",
            type: "timestamp with time zone",
            nullable: true);

        // An Order awaiting payment has a workflow from before Payment was a service. It can't go on, so the Order ends here.
        migrationBuilder.Sql("""
            UPDATE buying.orders o SET paid_at = a.received_at
            FROM buying.payment_attempts a
            WHERE a.order_id = o.id AND a.status = 'Succeeded' AND o.status IN ('Paid', 'Delivered');

            UPDATE buying.orders SET status = 'Cancelled', version = version + 1 WHERE status = 'AwaitingPayment';
            """);

        migrationBuilder.DropTable(
            name: "payment_attempts",
            schema: "buying");

        migrationBuilder.DropTable(
            name: "refunds",
            schema: "buying");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "paid_at",
            schema: "buying",
            table: "orders");

        migrationBuilder.CreateTable(
            name: "payment_attempts",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                received_amount = table.Column<long>(type: "bigint", nullable: true),
                received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                order_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payment_attempts", x => x.id);
                table.ForeignKey(
                    name: "FK_payment_attempts_orders_order_id",
                    column: x => x.order_id,
                    principalSchema: "buying",
                    principalTable: "orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "refunds",
            schema: "buying",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                cause = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                order_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_refunds", x => x.id);
                table.ForeignKey(
                    name: "FK_refunds_orders_order_id",
                    column: x => x.order_id,
                    principalSchema: "buying",
                    principalTable: "orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_payment_attempts_order_id",
            schema: "buying",
            table: "payment_attempts",
            column: "order_id");

        migrationBuilder.CreateIndex(
            name: "ix_refunds_attempt_id",
            schema: "buying",
            table: "refunds",
            column: "attempt_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_refunds_order_id",
            schema: "buying",
            table: "refunds",
            column: "order_id");

        migrationBuilder.CreateIndex(
            name: "ix_refunds_requested_at",
            schema: "buying",
            table: "refunds",
            column: "requested_at",
            descending: new bool[0]);
    }
}
