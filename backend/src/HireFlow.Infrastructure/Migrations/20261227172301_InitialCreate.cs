using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HireFlow.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    AuditId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ObjectType = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    ObjectId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    Action = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                    FromState = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: true),
                    ToState = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: true),
                    ReasonCode = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: true),
                    TraceId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.AuditId);
                    table.CheckConstraint("CK_AuditLogs_Action_NotBlank", "LEN(LTRIM(RTRIM([Action]))) > 0");
                    table.CheckConstraint("CK_AuditLogs_ObjectId_NotBlank", "LEN(LTRIM(RTRIM([ObjectId]))) > 0");
                    table.CheckConstraint("CK_AuditLogs_ObjectType_NotBlank", "LEN(LTRIM(RTRIM([ObjectType]))) > 0");
                    table.CheckConstraint("CK_AuditLogs_TraceId_NotBlank", "LEN(LTRIM(RTRIM([TraceId]))) > 0");
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventKey = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    EventType = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    EntityId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false, defaultValue: "Pending"),
                    Attempts = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    NextAttemptUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    LeaseUntilUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(7)", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.EventId);
                    table.CheckConstraint("CK_OutboxMessages_Attempts_NonNegative", "[Attempts] >= 0");
                    table.CheckConstraint("CK_OutboxMessages_PayloadJson", "ISJSON([PayloadJson]) = 1");
                    table.CheckConstraint("CK_OutboxMessages_Status", "[Status] IN ('Pending', 'Processing', 'Processed', 'Failed')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_Object_OccurredAt",
                table: "AuditLogs",
                columns: new[] { "ObjectType", "ObjectId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_OccurredAt",
                table: "AuditLogs",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Poll",
                table: "OutboxMessages",
                columns: new[] { "Status", "NextAttemptUtc", "LeaseUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "UQ_OutboxMessages_EventKey",
                table: "OutboxMessages",
                column: "EventKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropTable(
                name: "OutboxMessages");
        }
    }
}
