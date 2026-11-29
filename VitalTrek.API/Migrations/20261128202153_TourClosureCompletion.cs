using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalTrek.API.Migrations;

public partial class TourClosureCompletion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // MySQL 8 executes this ALTER atomically. A duplicate legacy summary leaves both the rows and schema intact.
        migrationBuilder.Sql("""
            ALTER TABLE `tour_summaries`
                ADD COLUMN `AcknowledgedAlertsAtClosure` int NOT NULL DEFAULT 0,
                ADD COLUMN `ClosedByUserId` int NULL,
                ADD COLUMN `ConfirmedCheckpointIdsJson` text NULL,
                ADD COLUMN `OpenIncidentsAtClosure` int NOT NULL DEFAULT 0,
                ADD COLUMN `PendingLocalRecordCount` int NOT NULL DEFAULT 0,
                ADD COLUMN `TotalRouteCheckpoints` int NULL,
                ADD UNIQUE INDEX `ux_tour_summaries_agency_group` (`AgencyId`, `ExpeditionGroupId`);
            """);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "first_attempt_started_at",
            table: "incident_notifications",
            type: "datetime",
            nullable: true);
        migrationBuilder.Sql("""
            UPDATE incident_notifications
            SET first_attempt_started_at = requested_at
            WHERE status = 'pending' AND attempt_count > 0
                AND (last_error_code IS NULL OR last_error_code <> 'provider_not_configured');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "first_attempt_started_at", table: "incident_notifications");
        migrationBuilder.Sql("""
            ALTER TABLE `tour_summaries`
                DROP INDEX `ux_tour_summaries_agency_group`,
                DROP COLUMN `AcknowledgedAlertsAtClosure`,
                DROP COLUMN `ClosedByUserId`,
                DROP COLUMN `ConfirmedCheckpointIdsJson`,
                DROP COLUMN `OpenIncidentsAtClosure`,
                DROP COLUMN `PendingLocalRecordCount`,
                DROP COLUMN `TotalRouteCheckpoints`;
            """);
    }
}
