using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MicroCommerce.ApiService.Features.Accounts.Data.Migrations;

/// <summary>
/// Drops what was removed together with its DbContext: the Traffic area, the sample workflow and the inbox. An
/// area that is gone can't migrate itself, so this one does it. A new database has none of it.
/// </summary>
public partial class DropUnusedTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP SCHEMA IF EXISTS traffic CASCADE;
            DROP TABLE IF EXISTS public.sample_processes, public.processed_events, public."__EFMigrationsHistory";
            """);

        // ClickHouse's replication slot keeps PostgreSQL's write-ahead log for a reader that never comes back.
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                PERFORM pg_drop_replication_slot(slot_name)
                FROM pg_replication_slots
                WHERE database = current_database() AND slot_type = 'logical' AND NOT active;
            END $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The data is gone, and no code reads these tables any more.
    }
}
