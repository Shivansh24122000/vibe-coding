using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Linq.Expressions;
using HireFlow.Application.Authorization;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HireFlow.Infrastructure.Admin;

public sealed class DemoDataSeeder(HireFlowDbContext database, UserManager<HireFlowUser> users)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly DemoPerson[] People =
    [
        new("admin", "Morgan Reed", AppRoles.Admin, "DEMO-001", false, "Demo Systems Analyst"),
        new("hr", "Avery Patel", AppRoles.HrHead, "DEMO-002", false, "Demo HR Specialist"),
        new("recruiter", "Jordan Silva", AppRoles.Recruiter, "DEMO-003", false, "Demo HR Specialist"),
        new("manager", "Riley Chen", AppRoles.Manager, "DEMO-004", true, "Demo Engineering Lead"),
        new("interviewer", "Casey Okafor", AppRoles.Interviewer, "DEMO-005", true, "Demo Systems Analyst"),
        new("candidate", "Taylor Das", AppRoles.Candidate, null, false, null),
    ];

    public async Task<DemoSeedResult> RunAsync(string privateRoot, CancellationToken cancellationToken)
    {
        if ((await database.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
        {
            throw new InvalidOperationException("Apply the HireFlow database migrations before enabling demo data.");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'HireFlow.DemoSeed',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @result < 0 THROW 50001, 'Could not acquire the HireFlow demo seed lock.', 1;
            """, cancellationToken);

        var people = await FindOrAdd(new Department { Code = "DEMO-PEOPLE", Name = "People Operations" },
            row => row.Code == "DEMO-PEOPLE", cancellationToken);
        var engineering = await FindOrAdd(new Department { Code = "DEMO-ENG", Name = "Engineering" },
            row => row.Code == "DEMO-ENG", cancellationToken);
        var designations = new Dictionary<string, Designation>(StringComparer.Ordinal);
        foreach (var name in People.Select(person => person.Designation).OfType<string>().Distinct())
        {
            designations.Add(name, await FindOrAdd(new Designation { Name = name }, row => row.Name == name, cancellationToken));
        }

        await SeedLookupsAsync(cancellationToken);
        await database.SaveChangesAsync(cancellationToken);

        var credentials = new List<DemoCredential>();
        foreach (var person in People)
        {
            var email = person.Alias + "@hireflow.example";
            if (await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
            {
                // The reserved address may already belong to a manually provisioned account.
                continue;
            }

            if (person.EmployeeCode is not null && await database.Set<EmployeeProfile>()
                    .AnyAsync(profile => profile.EmployeeCode == person.EmployeeCode, cancellationToken))
            {
                throw new InvalidOperationException($"The demo employee code {person.EmployeeCode} is already assigned.");
            }

            var password = "Demo-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var user = new HireFlowUser { Id = Guid.NewGuid(), UserName = email, Email = email, EmailConfirmed = true };
            RequireSuccess(await users.CreateAsync(user, password), "create");
            RequireSuccess(await users.AddToRoleAsync(user, person.Role), "assign a role to");

            if (person.EmployeeCode is null)
            {
                database.Add(new CandidateProfile { UserId = user.Id, FullName = person.FullName });
            }
            else
            {
                database.Add(new EmployeeProfile
                {
                    UserId = user.Id,
                    EmployeeCode = person.EmployeeCode,
                    FullName = person.FullName,
                    DepartmentId = person.Engineering ? engineering.DepartmentId : people.DepartmentId,
                    DesignationId = designations[person.Designation!].DesignationId,
                });
            }

            credentials.Add(new(email, person.Role, password));
        }

        await database.SaveChangesAsync(cancellationToken);
        var path = credentials.Count == 0 ? null : await WriteCredentialsAsync(privateRoot, credentials, cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
        return new(credentials.Count, path);
    }

    private async Task SeedLookupsAsync(CancellationToken cancellationToken)
    {
        await FindOrAdd(new Location { Name = "Bengaluru" }, row => row.Name == "Bengaluru", cancellationToken);
        await FindOrAdd(new Location { Name = "Pune" }, row => row.Name == "Pune", cancellationToken);
        await FindOrAdd(new Skill { Name = "SQL Server", NormalizedName = "SQL SERVER" },
            row => row.NormalizedName == "SQL SERVER", cancellationToken);
        await FindOrAdd(new Skill { Name = "Angular", NormalizedName = "ANGULAR" },
            row => row.NormalizedName == "ANGULAR", cancellationToken);
        await FindOrAdd(new EmploymentType { Code = "FULL-TIME", Name = "Full time" },
            row => row.Code == "FULL-TIME", cancellationToken);
        await FindOrAdd(new WorkMode { Code = "HYBRID", Name = "Hybrid" },
            row => row.Code == "HYBRID", cancellationToken);
        await FindOrAdd(new InterviewType { Code = "TECHNICAL", Name = "Technical interview" },
            row => row.Code == "TECHNICAL", cancellationToken);
        await FindOrAdd(new RejectionReason { Code = "SKILL-MATCH", Name = "Required skills mismatch" },
            row => row.Code == "SKILL-MATCH", cancellationToken);
    }

    private async Task<TEntity> FindOrAdd<TEntity>(TEntity sample, Expression<Func<TEntity, bool>> matches,
        CancellationToken cancellationToken) where TEntity : class
    {
        var set = database.Set<TEntity>();
        return await set.SingleOrDefaultAsync(matches, cancellationToken) ?? set.Add(sample).Entity;
    }

    private async Task<string> WriteCredentialsAsync(string privateRoot, IReadOnlyList<DemoCredential> created,
        CancellationToken cancellationToken)
    {
        var connection = database.Database.GetDbConnection();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{connection.DataSource.ToUpperInvariant()}\n{connection.Database.ToUpperInvariant()}")));
        var directory = Path.Combine(privateRoot, "demo-seed");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"credentials-{key}.json");
        var previous = Array.Empty<DemoCredential>();
        if (File.Exists(path))
        {
            await using var stream = File.OpenRead(path);
            previous = await JsonSerializer.DeserializeAsync<DemoCredential[]>(stream, JsonOptions, cancellationToken) ?? [];
        }

        var newAddresses = created.Select(account => account.Email).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = previous.Where(account => !newAddresses.Contains(account.Email)).Concat(created).ToArray();
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var stream = new FileStream(temporary, options))
            {
                await JsonSerializer.SerializeAsync(stream, all, JsonOptions, cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            // Publish before committing so there is always a credential record for committed new accounts.
            // If the commit fails, a rerun replaces entries for missing accounts only.
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        return path;
    }

    private static void RequireSuccess(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Could not {operation} a demo account ({string.Join(", ", result.Errors.Select(error => error.Code))}).");
        }
    }

    private sealed record DemoPerson(string Alias, string FullName, string Role, string? EmployeeCode, bool Engineering, string? Designation);
    private sealed record DemoCredential(string Email, string Role, string Password);
}

public sealed record DemoSeedResult(int AccountsCreated, string? CredentialsPath);
