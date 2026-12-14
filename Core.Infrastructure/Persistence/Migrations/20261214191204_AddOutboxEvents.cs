using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Core.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261214191204_AddOutboxEvents : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "OutboxEvents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                WorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                Type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                AggregateType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                AggregateId = table.Column<Guid>(type: "uuid", nullable: false),
                Payload = table.Column<string>(type: "jsonb", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                LastError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxEvents", x => x.Id);
            });

        migrationBuilder.InsertData(
            table: "JobDefinitions",
            columns: new[] { "Id", "CronExpression", "Description", "IsEnabled", "Key", "LogRetentionDays", "MaxLogLinesPerRun", "Name", "TimeZoneId" },
            values: new object[] { new Guid("00000000-0000-0000-0000-000000001960"), "* * * * *", "Run due domain events through their registered handlers, retry failures with backoff, dead-letter exhausted ones and purge old processed events", true, "DomainOutboxDispatch", 30, 5000, "Domain outbox dispatch", "UTC" });

        migrationBuilder.CreateIndex(
            name: "IX_OutboxEvents_AggregateType_AggregateId",
            table: "OutboxEvents",
            columns: new[] { "AggregateType", "AggregateId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutboxEvents_NextAttemptAt",
            table: "OutboxEvents",
            column: "NextAttemptAt",
            filter: "\"ProcessedAt\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OutboxEvents");

        migrationBuilder.DeleteData(
            table: "JobDefinitions",
            keyColumn: "Id",
            keyValue: new Guid("00000000-0000-0000-0000-000000001960"));
    }
}
