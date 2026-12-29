using HireFlow.Application.Admin;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Domain.Common;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Admin;

internal sealed class MasterDataService(HireFlowDbContext database, IAuditLogWriter audit) : IMasterDataService
{
    public Task<PagedResult<MasterValue>> ListAsync(string type, MasterQuery query, CancellationToken cancellationToken) =>
        Resolve(type).ListAsync(query, cancellationToken);

    public Task<MasterValue> GetAsync(string type, long id, bool includeInactive, CancellationToken cancellationToken) =>
        Resolve(type).GetAsync(id, includeInactive, cancellationToken);

    public Task<MasterValue> SaveAsync(string type, long? id, MasterChange change, byte[]? version, Guid actor,
        string traceId, CancellationToken cancellationToken) =>
        Resolve(type).SaveAsync(id, change, version, actor, traceId, cancellationToken);

    private IMasterTable Resolve(string type) => type switch
    {
        "departments" => Table(nameof(Department.DepartmentId), true, () => new Department { Name = "", Code = "" }),
        "designations" => Table(nameof(Designation.DesignationId), false, () => new Designation { Name = "" }),
        "locations" => Table(nameof(Location.LocationId), false, () => new Location { Name = "" }),
        "skills" => Table(nameof(Skill.SkillId), false, () => new Skill { Name = "" }),
        "employment-types" => Table(nameof(EmploymentType.EmploymentTypeId), true, () => new EmploymentType { Name = "", Code = "" }),
        "work-modes" => Table(nameof(WorkMode.WorkModeId), true, () => new WorkMode { Name = "", Code = "" }),
        "interview-types" => Table(nameof(InterviewType.InterviewTypeId), true, () => new InterviewType { Name = "", Code = "" }),
        "rejection-reasons" => Table(nameof(RejectionReason.RejectionReasonId), true, () => new RejectionReason { Name = "", Code = "" }),
        _ => throw new NotFoundAppException("Master type was not found.", "MASTER_TYPE_NOT_FOUND"),
    };

    private MasterTable<TEntity> Table<TEntity>(string key, bool coded, Func<TEntity> create)
        where TEntity : AuditableEntity, IMasterValue =>
        new(database, audit, key, coded, create);

    private interface IMasterTable
    {
        Task<PagedResult<MasterValue>> ListAsync(MasterQuery query, CancellationToken cancellationToken);
        Task<MasterValue> GetAsync(long id, bool includeInactive, CancellationToken cancellationToken);
        Task<MasterValue> SaveAsync(long? id, MasterChange change, byte[]? version, Guid actor,
            string traceId, CancellationToken cancellationToken);
    }

    private sealed class MasterTable<TEntity>(
        HireFlowDbContext database, IAuditLogWriter audit, string key, bool coded, Func<TEntity> create) : IMasterTable
        where TEntity : AuditableEntity, IMasterValue
    {
        public async Task<PagedResult<MasterValue>> ListAsync(MasterQuery query, CancellationToken cancellationToken)
        {
            var entries = Visible(query.IncludeInactive);
            var search = query.Search?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                entries = coded
                    ? entries.Where(item => item.Name.Contains(search) || EF.Property<string>(item, "Code").Contains(search))
                    : entries.Where(item => item.Name.Contains(search));
            }

            var total = await entries.CountAsync(cancellationToken);
            var offset = ((long)query.Page - 1) * query.PageSize;
            var items = offset >= total ? [] : await Project(entries.OrderBy(item => item.Name)
                .ThenBy(item => EF.Property<long>(item, key)).Skip((int)offset).Take(query.PageSize))
                .ToArrayAsync(cancellationToken);
            return new(items, query.Page, query.PageSize, total, (int)Math.Ceiling((double)total / query.PageSize));
        }

        public async Task<MasterValue> GetAsync(long id, bool includeInactive, CancellationToken cancellationToken) =>
            await Project(Visible(includeInactive).Where(item => EF.Property<long>(item, key) == id))
                .SingleOrDefaultAsync(cancellationToken) ?? throw Missing();

        public async Task<MasterValue> SaveAsync(long? id, MasterChange change, byte[]? version, Guid actor,
            string traceId, CancellationToken cancellationToken)
        {
            var name = change.Name.Trim();
            var code = change.Code?.Trim().ToUpperInvariant();
            if (name.Length is 0 or > 100)
            {
                throw Invalid("name", "Enter a name up to 100 characters.");
            }

            if (coded && (string.IsNullOrEmpty(code) || code.Length > 40
                || code.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'))))
            {
                throw Invalid("code", "Enter a code up to 40 characters using letters, digits, dots, hyphens or underscores.");
            }

            if (!coded && !string.IsNullOrEmpty(code))
            {
                throw Invalid("code", "This master type uses a name only.");
            }

            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            var entry = id.HasValue
                ? await database.Set<TEntity>().FindAsync([id.Value], cancellationToken) ?? throw Missing()
                : create();
            if (id.HasValue && (version is null || !entry.RowVersion.AsSpan().SequenceEqual(version)))
            {
                throw new PreconditionFailedAppException();
            }

            var previous = entry.IsActive;
            entry.Name = name;
            entry.IsActive = change.IsActive;
            if (entry is ICodedMasterValue codedEntry) codedEntry.Code = code!;
            if (entry is Skill skill) skill.NormalizedName = name.ToUpperInvariant();

            if (id.HasValue)
            {
                entry.UpdatedBy = actor;
                database.Entry(entry).Property(item => item.UpdatedBy).IsModified = true;
            }
            else
            {
                entry.CreatedBy = actor;
                database.Add(entry);
            }

            try
            {
                await database.SaveChangesAsync(cancellationToken);
                var savedId = database.Entry(entry).Property<long>(key).CurrentValue;
                var action = !id.HasValue ? "MasterCreated" : previous == entry.IsActive ? "MasterUpdated"
                    : entry.IsActive ? "MasterActivated" : "MasterDeactivated";
                await audit.WriteAsync(new AuditLogEntry(actor, typeof(TEntity).Name, savedId.ToString(), action,
                    id.HasValue ? State(previous) : null, State(entry.IsActive), null, traceId), cancellationToken);
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new(savedId, entry.Name, (entry as ICodedMasterValue)?.Code, entry.IsActive, entry.RowVersion);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new PreconditionFailedAppException();
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
            {
                throw new ConflictAppException("A master value with that code or name already exists.", "MASTER_DUPLICATE");
            }
        }

        private IQueryable<TEntity> Visible(bool includeInactive) =>
            database.Set<TEntity>().AsNoTracking().Where(item => includeInactive || item.IsActive);

        private IQueryable<MasterValue> Project(IQueryable<TEntity> query) => coded
            ? query.Select(item => new MasterValue(EF.Property<long>(item, key), item.Name,
                EF.Property<string>(item, "Code"), item.IsActive, item.RowVersion))
            : query.Select(item => new MasterValue(EF.Property<long>(item, key), item.Name, null, item.IsActive, item.RowVersion));

        private static string State(bool active) => active ? "Active" : "Inactive";

        private static ValidationAppException Invalid(string field, string message) =>
            new(errors: new Dictionary<string, string[]> { [field] = [message] });

        private static NotFoundAppException Missing() => new("Master value was not found.", "MASTER_NOT_FOUND");
    }
}
