using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class OutboxPersistenceTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Outbox_writer_enqueues_pending_event_and_database_enforces_unique_event_key()
    {
        var eventKey = $"test.event:{Guid.NewGuid():N}";

        using (var scope = fixture.CreateScope())
        {
            var writer = scope.ServiceProvider.GetRequiredService<IOutboxWriter>();
            var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            await writer.EnqueueAsync(new OutboxEnvelope(
                eventKey,
                "TestEvent",
                "42",
                """{"applicationId":42}"""));
            await dbContext.SaveChangesAsync();
        }

        using (var scope = fixture.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await dbContext.OutboxMessages.AsNoTracking().SingleAsync(x => x.EventKey == eventKey);

            Assert.Equal("Pending", row.Status);
            Assert.Equal(0, row.Attempts);
            Assert.NotEqual(Guid.Empty, row.EventId);
            Assert.Equal("TestEvent", row.EventType);
            Assert.Equal("42", row.EntityId);
            Assert.Equal("""{"applicationId":42}""", row.PayloadJson);
            Assert.Null(row.LeaseUntilUtc);
            Assert.True(row.CreatedAtUtc > DateTime.UtcNow.AddMinutes(-5));
        }

        using (var scope = fixture.CreateScope())
        {
            var writer = scope.ServiceProvider.GetRequiredService<IOutboxWriter>();
            var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            await writer.EnqueueAsync(new OutboxEnvelope(eventKey, "TestEvent", "43", "{}"));

            await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Outbox_writer_rejects_invalid_payload_json_before_persisting()
    {
        using var scope = fixture.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<IOutboxWriter>();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            writer.EnqueueAsync(new OutboxEnvelope($"test.invalid:{Guid.NewGuid():N}", "TestEvent", "1", "not-json")));
    }

    [Fact]
    public async Task Database_rejects_invalid_outbox_status_and_invalid_json()
    {
        using var scope = fixture.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        await dbContext.Database.OpenConnectionAsync();
        try
        {
            await Assert.ThrowsAsync<SqlException>(() => ExecuteInsertAsync(
                dbContext,
                $"test.status:{Guid.NewGuid():N}",
                "{}",
                "Bogus"));

            await Assert.ThrowsAsync<SqlException>(() => ExecuteInsertAsync(
                dbContext,
                $"test.json:{Guid.NewGuid():N}",
                "not-json",
                "Pending"));
        }
        finally
        {
            await dbContext.Database.CloseConnectionAsync();
        }
    }

    [Fact]
    public async Task Audit_logs_are_written_and_cannot_be_modified_or_deleted()
    {
        var traceId = $"trace-audit-{Guid.NewGuid():N}";

        using (var scope = fixture.CreateScope())
        {
            var writer = scope.ServiceProvider.GetRequiredService<IAuditLogWriter>();
            var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            await writer.WriteAsync(new AuditLogEntry(
                ActorUserId: null,
                ObjectType: "TestObject",
                ObjectId: "1",
                Action: "TestAction",
                FromState: "Draft",
                ToState: "Submitted",
                ReasonCode: null,
                TraceId: traceId));
            await dbContext.SaveChangesAsync();
        }

        using (var scope = fixture.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await dbContext.AuditLogs.AsNoTracking().SingleAsync(x => x.TraceId == traceId);

            Assert.Equal("TestObject", row.ObjectType);
            Assert.Equal("1", row.ObjectId);
            Assert.Equal("TestAction", row.Action);
            Assert.Equal("Draft", row.FromState);
            Assert.Equal("Submitted", row.ToState);
            Assert.Null(row.ActorUserId);
            Assert.True(row.OccurredAtUtc > DateTime.UtcNow.AddMinutes(-5));

            var tracked = await dbContext.AuditLogs.SingleAsync(x => x.AuditId == row.AuditId);
            tracked.Action = "Tampered";
            await Assert.ThrowsAsync<InvalidOperationException>(() => dbContext.SaveChangesAsync());

            dbContext.ChangeTracker.Clear();
            var toDelete = await dbContext.AuditLogs.SingleAsync(x => x.AuditId == row.AuditId);
            dbContext.AuditLogs.Remove(toDelete);
            await Assert.ThrowsAsync<InvalidOperationException>(() => dbContext.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Initial_migration_creates_expected_columns_types_and_constraints()
    {
        using var scope = fixture.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        await dbContext.Database.OpenConnectionAsync();
        try
        {
            var columns = new Dictionary<string, ColumnInfo>(StringComparer.Ordinal);
            await using (var command = dbContext.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = """
                    SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, DATETIME_PRECISION, IS_NULLABLE
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_NAME IN ('AuditLogs', 'OutboxMessages')
                    """;

                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var key = $"{reader.GetString(0)}.{reader.GetString(1)}";
                    columns[key] = new ColumnInfo(
                        reader.GetString(2),
                        reader.IsDBNull(3) ? null : Convert.ToInt32(reader.GetValue(3)),
                        reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4)),
                        reader.GetString(5));
                }
            }

            Assert.Equal("datetime2", columns["AuditLogs.OccurredAtUtc"].DataType);
            Assert.Equal(7, columns["AuditLogs.OccurredAtUtc"].DateTimePrecision);
            Assert.Equal("NO", columns["AuditLogs.OccurredAtUtc"].IsNullable);

            Assert.Equal("bigint", columns["AuditLogs.AuditId"].DataType);
            Assert.Equal("uniqueidentifier", columns["AuditLogs.ActorUserId"].DataType);
            Assert.Equal("YES", columns["AuditLogs.ActorUserId"].IsNullable);
            Assert.Equal("varchar", columns["AuditLogs.ObjectType"].DataType);
            Assert.Equal(80, columns["AuditLogs.ObjectType"].CharacterMaximumLength);
            Assert.Equal("varchar", columns["AuditLogs.TraceId"].DataType);
            Assert.Equal(100, columns["AuditLogs.TraceId"].CharacterMaximumLength);

            Assert.Equal("uniqueidentifier", columns["OutboxMessages.EventId"].DataType);
            Assert.Equal("varchar", columns["OutboxMessages.EventKey"].DataType);
            Assert.Equal(200, columns["OutboxMessages.EventKey"].CharacterMaximumLength);
            Assert.Equal("nvarchar", columns["OutboxMessages.PayloadJson"].DataType);
            Assert.Equal(-1, columns["OutboxMessages.PayloadJson"].CharacterMaximumLength);
            Assert.Equal("varchar", columns["OutboxMessages.Status"].DataType);
            Assert.Equal("datetime2", columns["OutboxMessages.NextAttemptUtc"].DataType);
            Assert.Equal(7, columns["OutboxMessages.NextAttemptUtc"].DateTimePrecision);
            Assert.Equal("YES", columns["OutboxMessages.LeaseUntilUtc"].IsNullable);

            var checkConstraints = new List<string>();
            await using (var command = dbContext.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = "SELECT name FROM sys.check_constraints WHERE parent_object_id IN (OBJECT_ID('dbo.AuditLogs'), OBJECT_ID('dbo.OutboxMessages'))";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    checkConstraints.Add(reader.GetString(0));
                }
            }

            Assert.Contains("CK_OutboxMessages_Status", checkConstraints);
            Assert.Contains("CK_OutboxMessages_PayloadJson", checkConstraints);
            Assert.Contains("CK_AuditLogs_Action_NotBlank", checkConstraints);

            var uniqueIndexes = new List<string>();
            await using (var command = dbContext.Database.GetDbConnection().CreateCommand())
            {
                command.CommandText = "SELECT name FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.OutboxMessages') AND is_unique = 1 AND name IS NOT NULL";
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    uniqueIndexes.Add(reader.GetString(0));
                }
            }

            Assert.Contains("UQ_OutboxMessages_EventKey", uniqueIndexes);
        }
        finally
        {
            await dbContext.Database.CloseConnectionAsync();
        }
    }

    private static async Task ExecuteInsertAsync(HireFlowDbContext dbContext, string eventKey, string payloadJson, string status)
    {
        await using var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            INSERT INTO OutboxMessages (EventId, EventKey, EventType, EntityId, PayloadJson, Status, Attempts, NextAttemptUtc, CreatedAtUtc)
            VALUES (@eventId, @eventKey, 'TestEvent', '1', @payloadJson, @status, 0, SYSUTCDATETIME(), SYSUTCDATETIME())
            """;

        var eventId = command.CreateParameter();
        eventId.ParameterName = "@eventId";
        eventId.Value = Guid.NewGuid();
        command.Parameters.Add(eventId);

        var key = command.CreateParameter();
        key.ParameterName = "@eventKey";
        key.Value = eventKey;
        command.Parameters.Add(key);

        var payload = command.CreateParameter();
        payload.ParameterName = "@payloadJson";
        payload.Value = payloadJson;
        command.Parameters.Add(payload);

        var statusParameter = command.CreateParameter();
        statusParameter.ParameterName = "@status";
        statusParameter.Value = status;
        command.Parameters.Add(statusParameter);

        await command.ExecuteNonQueryAsync();
    }

    private sealed record ColumnInfo(string DataType, int? CharacterMaximumLength, int? DateTimePrecision, string IsNullable);
}
