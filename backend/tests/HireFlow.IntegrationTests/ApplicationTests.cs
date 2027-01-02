using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HireFlow.Application.Applications;
using HireFlow.Application.Authorization;
using HireFlow.Application.Candidates;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Domain.Applications;
using HireFlow.Domain.Candidates;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class ApplicationTests(SqlServerFixture sql)
{
    private const string DefaultPassword = "integration job passphrase";
    private const string CandidatePassword = "application test passphrase";
    private const string DocumentsPath = "/api/v1/candidates/me/documents";

    private static readonly byte[] PdfV1 =
        Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Title (Synthetic Resume v1) >>\nendobj\n%%EOF\n");

    private static readonly byte[] PdfV2 =
        Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Title (Synthetic Resume v2) >>\nendobj\n%%EOF\n");

    private const string StaleEtag = "\"AAAAAAAAAAA=\"";

    [Fact]
    public async Task Apply_requires_eligible_job_ready_resume_and_verified_candidate_without_creating_data()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var candidate = await CreateCandidateAsync(client, masters.SkillAId, "Synthetic Candidate");
        var other = await CreateCandidateAsync(client, masters.SkillAId, "Other Candidate");
        var noProfile = await CreateCandidateAsync(client, masters.SkillAId, "No Profile Candidate",
            createProfile: false);

        var resume = await UploadAsync(client, candidate.Token, PdfV1, "resume.pdf");
        var otherResume = await UploadAsync(client, other.Token, PdfV1, "other-resume.pdf");
        var published = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters);
        var draft = await CreateDraftJobAsync(client, recruiter, manager, hrHead, masters);

        int baselineHistories, baselineAppAudits, baselineSubmittedOutbox;
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            baselineHistories = await database.ApplicationStatusHistories.CountAsync();
            baselineAppAudits = await database.AuditLogs.CountAsync(log => log.ObjectType == "JobApplication");
            baselineSubmittedOutbox = await database.OutboxMessages
                .CountAsync(item => item.EventType == "ApplicationSubmitted");
        }

        using (var anonymous = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{published.JobId}/applications", null, new { resumeDocumentId = resume.DocumentId }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using (var staffApply = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{published.JobId}/applications", recruiter.Token,
            new { resumeDocumentId = resume.DocumentId }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, staffApply.StatusCode);
        }

        (object Body, string Field)[] invalidBodies =
        [
            (new { resumeDocumentId = 0 }, "resumeDocumentId"),
            (new { resumeDocumentId = resume.DocumentId, source = "WalkIn" }, "source"),
        ];
        foreach (var (body, field) in invalidBodies)
        {
            using var invalid = await SendAsync(client, HttpMethod.Post,
                $"/api/v1/jobs/{published.JobId}/applications", candidate.Token, body);
            await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "APPLICATION_INVALID", field);
        }

        using (var notPublished = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{draft.JobId}/applications", candidate.Token,
            new { resumeDocumentId = resume.DocumentId }))
        {
            await AssertProblemAsync(notPublished, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        // Moving the deadline into the past simulates a clock past the deadline: apply must fail closed.
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var job = await database.JobOpenings.SingleAsync(item => item.JobId == published.JobId);
            job.DeadlineUtc = DateTime.UtcNow.AddSeconds(-1);
            await database.SaveChangesAsync();
        }

        using (var expired = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{published.JobId}/applications", candidate.Token,
            new { resumeDocumentId = resume.DocumentId }))
        {
            await AssertProblemAsync(expired, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        var liveJob = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters);
        using (var anotherCandidatesResume = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{liveJob.JobId}/applications", candidate.Token,
            new { resumeDocumentId = otherResume.DocumentId }))
        {
            await AssertProblemAsync(anotherCandidatesResume, HttpStatusCode.NotFound, "DOCUMENT_NOT_FOUND");
        }

        using (var noVerifiedProfile = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{liveJob.JobId}/applications", noProfile.Token,
            new { resumeDocumentId = resume.DocumentId }))
        {
            await AssertProblemAsync(noVerifiedProfile, HttpStatusCode.Forbidden, "CANDIDATE_NOT_VERIFIED");
        }

        // A quarantined resume is owned by the candidate but not attachable until Ready.
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var document = await database.CandidateDocuments.SingleAsync(item => item.DocumentId == resume.DocumentId);
            document.ScanStatus = CandidateDocumentScanStatuses.Quarantined;
            await database.SaveChangesAsync();
        }

        using (var unavailableResume = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{liveJob.JobId}/applications", candidate.Token,
            new { resumeDocumentId = resume.DocumentId }))
        {
            await AssertProblemAsync(unavailableResume, HttpStatusCode.Conflict, "APPLICATION_RESUME_NOT_READY");
        }

        // An unverified account cannot authenticate to apply at all; no application row is created.
        var unverified = await CreateCandidateAsync(client, masters.SkillAId, "Unverified Candidate");
        var unverifiedResume = await UploadAsync(client, unverified.Token, PdfV1, "resume.pdf");
        using (var scope = sql.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
            var user = await users.FindByIdAsync(unverified.UserId.ToString());
            user!.EmailConfirmed = false;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        }

        using (var unverifiedApply = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{liveJob.JobId}/applications", unverified.Token,
            new { resumeDocumentId = unverifiedResume.DocumentId }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unverifiedApply.StatusCode);
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            Assert.False(await database.JobApplications.AnyAsync(item =>
                item.JobId == published.JobId || item.JobId == draft.JobId || item.JobId == liveJob.JobId));
            Assert.Equal(baselineHistories, await database.ApplicationStatusHistories.CountAsync());
            Assert.Equal(baselineAppAudits,
                await database.AuditLogs.CountAsync(log => log.ObjectType == "JobApplication"));
            Assert.Equal(baselineSubmittedOutbox, await database.OutboxMessages
                .CountAsync(item => item.EventType == "ApplicationSubmitted"));
        }
    }

    [Fact]
    public async Task Apply_persists_snapshots_history_audit_outbox_and_keeps_snapshots_immutable()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var unrelated = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter Two", AppRoles.Recruiter);
        var salesManager = await CreateStaffAsync(client, masters.SalesDepartmentId, masters.DesignationId,
            "Sales Manager", AppRoles.Manager);
        var admin = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Admin",
            AppRoles.Admin);
        var candidate = await CreateCandidateAsync(client, masters.SkillAId, "Original Candidate");
        var resumeV1 = await UploadAsync(client, candidate.Token, PdfV1, "resume-v1.pdf");
        var job = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters,
            title: "Backend Engineer");

        var (created, createdEtag) = await ApplyAsync(client, candidate.Token, job.JobId, resumeV1.DocumentId,
            "Referral");
        Assert.True(created.ApplicationId > 0);
        Assert.StartsWith($"APP-{created.AppliedAtUtc.Year}-", created.ApplicationNo, StringComparison.Ordinal);
        Assert.Equal(job.JobId, created.JobId);
        Assert.Equal("Applied", created.Status);
        Assert.NotEqual(default, created.AppliedAtUtc);
        Assert.Equal(DateTimeKind.Utc, created.AppliedAtUtc.Kind);

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await database.JobApplications.AsNoTracking()
                .SingleAsync(item => item.ApplicationId == created.ApplicationId);
            Assert.Equal(candidate.CandidateId, row.CandidateId);
            Assert.Equal(resumeV1.DocumentId, row.ResumeDocumentId);
            Assert.Equal(ApplicationSources.Referral, row.Source);
            Assert.Equal(ApplicationStatuses.Applied, row.Status);
            Assert.Equal(candidate.UserId, row.CreatedBy);

            var profileSnapshot = ApplicationRules.DeserializeProfileSnapshot(row.ProfileSnapshotJson);
            Assert.Equal(1, profileSnapshot.Version);
            Assert.Equal("Original Candidate", profileSnapshot.FullName);
            Assert.Equal("Pune", profileSnapshot.Location);
            Assert.Single(profileSnapshot.Education);
            Assert.Single(profileSnapshot.Experience);
            Assert.Single(profileSnapshot.Skills);
            Assert.DoesNotContain("ExpectedSalary", row.ProfileSnapshotJson, StringComparison.OrdinalIgnoreCase);

            var requirements = ApplicationRules.DeserializeJobRequirementsSnapshot(row.JobRequirementsSnapshotJson);
            Assert.Equal(1, requirements.Version);
            Assert.Equal("Backend Engineer", requirements.Title);
            Assert.Contains("Description for Backend Engineer", requirements.Description, StringComparison.Ordinal);
            Assert.Equal(masters.LocationName, requirements.LocationName);
            Assert.Equal(masters.WorkModeName, requirements.WorkModeName);

            var history = await database.ApplicationStatusHistories.AsNoTracking()
                .Where(item => item.ApplicationId == created.ApplicationId).ToArrayAsync();
            var initial = Assert.Single(history);
            Assert.Null(initial.FromStatus);
            Assert.Equal(ApplicationStatuses.Applied, initial.ToStatus);
            Assert.Equal(candidate.UserId, initial.ActorUserId);
            Assert.Null(initial.Reason);

            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "JobApplication"
                && log.ObjectId == created.ApplicationId.ToString() && log.Action == "ApplicationSubmitted"
                && log.ActorUserId == candidate.UserId && log.ToState == "Applied" && log.FromState == null));
            var outbox = await database.OutboxMessages.AsNoTracking()
                .SingleAsync(item => item.EntityId == created.ApplicationId.ToString()
                    && item.EventType == "ApplicationSubmitted");
            Assert.StartsWith("application-", outbox.EventKey, StringComparison.Ordinal);
            Assert.DoesNotContain("Original Candidate", outbox.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain("+91-", outbox.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain("resume-v1", outbox.PayloadJson, StringComparison.Ordinal);
        }

        // TC-15 duplicate: sequential re-apply and direct unique constraint conflict map to 409.
        using (var duplicate = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{job.JobId}/applications", candidate.Token,
            new { resumeDocumentId = resumeV1.DocumentId }))
        {
            await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "APPLICATION_DUPLICATE");
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            Assert.Equal(1, await database.JobApplications.CountAsync(item =>
                item.JobId == job.JobId && item.CandidateId == candidate.CandidateId));
            Assert.Equal(1, await database.ApplicationStatusHistories.CountAsync(item =>
                item.ApplicationId == created.ApplicationId));
        }

        // TC-17: upload resume v2 and edit the profile; the submitted snapshot and v1 remain immutable.
        var resumeV2 = await UploadAsync(client, candidate.Token, PdfV2, "resume-v2.pdf");
        Assert.Equal(2, resumeV2.VersionNo);

        string profileEtag;
        using (var profileResponse = await SendAsync(client, HttpMethod.Get, "/api/v1/candidates/me", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
            var (_, etag) = await ReadAsync(profileResponse);
            profileEtag = etag;
        }

        using (var update = await SendAsync(client, HttpMethod.Put, "/api/v1/candidates/me", candidate.Token, new
        {
            fullName = "Updated Candidate",
            phone = "+91-1111111111",
            location = "Mumbai",
            currentDesignation = "Senior Engineer",
            experienceMonths = 60,
            expectedSalary = 1500000m,
            currency = "INR",
            noticeDays = 15,
            portfolioUrl = "https://example.invalid/portfolio-v2",
            linkedinUrl = "https://example.invalid/linkedin-v2",
            education = new[] { new { degree = "M.Tech", institution = "Updated Institute", passingYear = 2024 } },
            experience = new[]
            {
                new
                {
                    company = "Updated Corp",
                    designation = "Senior Engineer",
                    startDate = new DateOnly(2024, 1, 1),
                    endDate = (DateOnly?)null,
                },
            },
            skillIds = new[] { masters.SkillAId },
        }, profileEtag))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        using (var candidateDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{created.ApplicationId}", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, candidateDetail.StatusCode);
            var (body, _) = await ReadAsync(candidateDetail);
            var raw = body.GetRawText();
            Assert.Equal("Submitted", body.GetProperty("status").GetString());
            Assert.Equal(created.ApplicationId, body.GetProperty("applicationId").GetInt64());
            Assert.Equal(resumeV1.DocumentId, body.GetProperty("resume").GetProperty("documentId").GetInt64());
            Assert.Equal(1, body.GetProperty("resume").GetProperty("versionNo").GetInt32());
            Assert.Equal("resume-v1.pdf", body.GetProperty("resume").GetProperty("originalName").GetString());
            Assert.True(body.GetProperty("actions").GetProperty("canWithdraw").GetBoolean());
            Assert.False(body.TryGetProperty("profileSnapshot", out _));
            Assert.False(body.TryGetProperty("jobRequirements", out _));
            Assert.False(body.TryGetProperty("source", out _));
            Assert.False(body.TryGetProperty("candidateName", out _));
            Assert.DoesNotContain("Updated Candidate", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Mumbai", raw, StringComparison.Ordinal);
        }

        using (var candidateList = await SendAsync(client, HttpMethod.Get, "/api/v1/applications/me",
            candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, candidateList.StatusCode);
            var (list, _) = await ReadAsync(candidateList);
            var item = Assert.Single(list.GetProperty("items").EnumerateArray().ToArray(),
                entry => entry.GetProperty("applicationId").GetInt64() == created.ApplicationId);
            Assert.Equal("Submitted", item.GetProperty("status").GetString());
            Assert.Equal("Backend Engineer", item.GetProperty("jobTitle").GetString());
            Assert.True(item.GetProperty("canWithdraw").GetBoolean());
        }

        using (var recruiterDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{created.ApplicationId}", recruiter.Token))
        {
            Assert.Equal(HttpStatusCode.OK, recruiterDetail.StatusCode);
            var (body, etag) = await ReadAsync(recruiterDetail);
            Assert.False(string.IsNullOrWhiteSpace(etag));
            Assert.Equal("Applied", body.GetProperty("status").GetString());
            // candidateName reflects the current profile while profileSnapshot stays frozen at submission.
            Assert.Equal("Updated Candidate", body.GetProperty("candidateName").GetString());
            Assert.Equal(resumeV1.DocumentId, body.GetProperty("resume").GetProperty("documentId").GetInt64());
            Assert.Equal(1, body.GetProperty("resume").GetProperty("versionNo").GetInt32());
            var profile = body.GetProperty("profileSnapshot");
            Assert.Equal("Original Candidate", profile.GetProperty("fullName").GetString());
            Assert.Equal("Pune", profile.GetProperty("location").GetString());
            Assert.Equal(36, profile.GetProperty("experienceMonths").GetInt32());
            Assert.False(profile.TryGetProperty("expectedSalary", out _));
            var requirements = body.GetProperty("jobRequirements");
            Assert.Equal("Backend Engineer", requirements.GetProperty("title").GetString());
            Assert.Equal(1, requirements.GetProperty("skills").GetArrayLength());
            Assert.True(body.GetProperty("actions").GetProperty("canScreen").GetBoolean());
            Assert.False(body.GetProperty("actions").GetProperty("canShortlist").GetBoolean());
        }

        using (var managerDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{created.ApplicationId}", manager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, managerDetail.StatusCode);
            var (body, _) = await ReadAsync(managerDetail);
            Assert.False(body.GetProperty("actions").GetProperty("canScreen").GetBoolean());
            Assert.False(body.GetProperty("actions").GetProperty("canSelect").GetBoolean());
        }

        // Scope concealment for unrelated recruiter, other department manager and Admin.
        using (var unrelatedDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{created.ApplicationId}", unrelated.Token))
        {
            await AssertProblemAsync(unrelatedDetail, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var salesDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{created.ApplicationId}", salesManager.Token))
        {
            await AssertProblemAsync(salesDetail, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var adminDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{created.ApplicationId}", admin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, adminDetail.StatusCode);
        }

        // Assigned-application staff can download the attached ready resume version only; v1 bytes
        // are unchanged by uploading v2, and unrelated staff still get concealed 404.
        using (var ownerDownload = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{resumeV1.DocumentId}/download", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, ownerDownload.StatusCode);
            Assert.Equal(PdfV1, await ownerDownload.Content.ReadAsByteArrayAsync());
        }

        foreach (var reader in new[] { recruiter, manager })
        {
            using var download = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/documents/{resumeV1.DocumentId}/download", reader.Token);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal(PdfV1, await download.Content.ReadAsByteArrayAsync());
        }

        foreach (var reader in new[] { unrelated, salesManager })
        {
            using var download = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/documents/{resumeV1.DocumentId}/download", reader.Token);
            await AssertProblemAsync(download, HttpStatusCode.NotFound, "DOCUMENT_NOT_FOUND");
        }

        using (var adminDownload = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{resumeV1.DocumentId}/download", admin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, adminDownload.StatusCode);
        }

        using (var ownerV2Download = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{resumeV2.DocumentId}/download", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, ownerV2Download.StatusCode);
            Assert.Equal(PdfV2, await ownerV2Download.Content.ReadAsByteArrayAsync());
        }

        // The later upload is not attached to this application, so assigned staff cannot fetch it.
        using (var v2Download = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/documents/{resumeV2.DocumentId}/download", recruiter.Token))
        {
            await AssertProblemAsync(v2Download, HttpStatusCode.NotFound, "DOCUMENT_NOT_FOUND");
        }
    }

    [Fact]
    public async Task Concurrent_duplicate_applications_return_one_created_and_one_conflict()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var candidate = await CreateCandidateAsync(client, masters.SkillAId, "Concurrent Candidate");
        var resume = await UploadAsync(client, candidate.Token, PdfV1, "resume.pdf");
        var job = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters,
            title: "Concurrent Engineer");

        async Task<HttpResponseMessage> AttemptAsync()
        {
            using var attemptClient = sql.Factory.CreateClient();
            return await SendAsync(attemptClient, HttpMethod.Post,
                $"/api/v1/jobs/{job.JobId}/applications", candidate.Token,
                new { resumeDocumentId = resume.DocumentId });
        }

        var responses = await Task.WhenAll(AttemptAsync(), AttemptAsync());
        try
        {
            var created = responses.Single(response => response.StatusCode == HttpStatusCode.Created);
            var conflict = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
            var (body, _) = await ReadAsync(created);
            var applicationId = body.GetProperty("applicationId").GetInt64();
            Assert.Equal("Applied", body.GetProperty("status").GetString());
            Assert.Equal(job.JobId, body.GetProperty("jobId").GetInt64());
            await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "APPLICATION_DUPLICATE");

            using var scope = sql.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var rows = await database.JobApplications.AsNoTracking()
                .Where(item => item.JobId == job.JobId && item.CandidateId == candidate.CandidateId).ToArrayAsync();
            var row = Assert.Single(rows);
            Assert.Equal(applicationId, row.ApplicationId);
            var history = await database.ApplicationStatusHistories.AsNoTracking()
                .Where(item => item.ApplicationId == applicationId).ToArrayAsync();
            var initial = Assert.Single(history);
            Assert.Null(initial.FromStatus);
            Assert.Equal(ApplicationStatuses.Applied, initial.ToStatus);
            Assert.Equal(1, await database.AuditLogs.CountAsync(log =>
                log.ObjectType == "JobApplication" && log.ObjectId == applicationId.ToString()
                && log.Action == "ApplicationSubmitted"));
            Assert.Equal(1, await database.OutboxMessages.CountAsync(message =>
                message.EntityId == applicationId.ToString() && message.EventType == "ApplicationSubmitted"));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task Application_pipeline_enforces_scope_etags_notes_rejection_and_public_safe_projection()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var salesManager = await CreateStaffAsync(client, masters.SalesDepartmentId, masters.DesignationId,
            "Sales Manager", AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var unrelated = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter Two", AppRoles.Recruiter);
        var interviewer = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Panel Member", AppRoles.Interviewer);
        var admin = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Admin",
            AppRoles.Admin);
        var candidate = await CreateCandidateAsync(client, masters.SkillAId, "Pipeline Candidate");
        var otherCandidate = await CreateCandidateAsync(client, masters.SkillAId, "Other Pipeline Candidate");
        var resume = await UploadAsync(client, candidate.Token, PdfV1, "pipeline-resume.pdf");
        var job = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters,
            title: "Pipeline Engineer");
        var (created, _) = await ApplyAsync(client, candidate.Token, job.JobId, resume.DocumentId);
        var applicationId = created.ApplicationId;

        // Candidate self-service authorization and concealed access to another candidate's data.
        using (var candidateList = await SendAsync(client, HttpMethod.Get, "/api/v1/applications", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, candidateList.StatusCode);
        }

        using (var candidateNotes = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}/notes", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, candidateNotes.StatusCode);
        }

        using (var candidateSelect = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/select", candidate.Token, new { reason = "self" },
            etag: StaleEtag))
        {
            Assert.Equal(HttpStatusCode.Forbidden, candidateSelect.StatusCode);
        }

        using (var otherDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", otherCandidate.Token))
        {
            await AssertProblemAsync(otherDetail, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var otherHistory = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}/history", otherCandidate.Token))
        {
            await AssertProblemAsync(otherHistory, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var otherWithdraw = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", otherCandidate.Token, new { }, etag: StaleEtag))
        {
            await AssertProblemAsync(otherWithdraw, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        // Staff list scoped before count/pagination; invalid sort/filter injection is rejected.
        using (var recruiterList = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications?jobId={job.JobId}&pageSize=100", recruiter.Token))
        {
            Assert.Equal(HttpStatusCode.OK, recruiterList.StatusCode);
            var (body, _) = await ReadAsync(recruiterList);
            Assert.Equal(1, body.GetProperty("totalRecords").GetInt32());
            var item = Assert.Single(body.GetProperty("items").EnumerateArray());
            Assert.Equal(applicationId, item.GetProperty("applicationId").GetInt64());
            Assert.Equal("Pipeline Candidate", item.GetProperty("candidateName").GetString());
            Assert.Equal("Applied", item.GetProperty("status").GetString());
        }

        using (var managerList = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications?jobId={job.JobId}&pageSize=100", manager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, managerList.StatusCode);
            Assert.Equal(1, (await managerList.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("totalRecords").GetInt32());
        }

        using (var hrList = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications?jobId={job.JobId}&pageSize=100", hrHead.Token))
        {
            Assert.Equal(HttpStatusCode.OK, hrList.StatusCode);
            Assert.Equal(1, (await hrList.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("totalRecords").GetInt32());
        }

        using (var unrelatedList = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications?jobId={job.JobId}&pageSize=100", unrelated.Token))
        {
            Assert.Equal(HttpStatusCode.OK, unrelatedList.StatusCode);
            var body = await unrelatedList.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0, body.GetProperty("totalRecords").GetInt32());
            Assert.Empty(body.GetProperty("items").EnumerateArray());
        }

        using (var salesList = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications?jobId={job.JobId}&pageSize=100", salesManager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, salesList.StatusCode);
            Assert.Equal(0, (await salesList.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("totalRecords").GetInt32());
        }

        using (var adminList = await SendAsync(client, HttpMethod.Get, "/api/v1/applications", admin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, adminList.StatusCode);
        }

        using (var interviewerList = await SendAsync(client, HttpMethod.Get, "/api/v1/applications",
            interviewer.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, interviewerList.StatusCode);
        }

        using (var badSort = await SendAsync(client, HttpMethod.Get, "/api/v1/applications?sort=password",
            recruiter.Token))
        {
            await AssertProblemAsync(badSort, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "sort");
        }

        using (var badStatus = await SendAsync(client, HttpMethod.Get, "/api/v1/applications?status=Pending",
            recruiter.Token))
        {
            await AssertProblemAsync(badStatus, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "status");
        }

        using (var badDirection = await SendAsync(client, HttpMethod.Get,
            "/api/v1/applications?direction=side", recruiter.Token))
        {
            await AssertProblemAsync(badDirection, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "direction");
        }

        foreach (var actor in new[] { unrelated, salesManager, interviewer })
        {
            using var detail = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/applications/{applicationId}", actor.Token);
            await AssertProblemAsync(detail, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var interviewerHistory = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}/history", interviewer.Token))
        {
            await AssertProblemAsync(interviewerHistory, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        // Screen/shortlist/reject transitions: ETag preconditions, scope and role checks.
        using (var recruiterDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", recruiter.Token))
        {
            Assert.Equal(HttpStatusCode.OK, recruiterDetail.StatusCode);
        }

        string currentEtag;
        using (var detail = await SendAsync(client, HttpMethod.Get, $"/api/v1/applications/{applicationId}",
            recruiter.Token))
        {
            var (body, etag) = await ReadAsync(detail);
            currentEtag = etag;
            var actions = body.GetProperty("actions");
            Assert.True(actions.GetProperty("canScreen").GetBoolean());
            Assert.True(actions.GetProperty("canReject").GetBoolean());
            Assert.False(actions.GetProperty("canShortlist").GetBoolean());
            Assert.False(actions.GetProperty("canSelect").GetBoolean());
            Assert.True(actions.GetProperty("canAddNote").GetBoolean());
        }

        using (var missingIfMatch = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/screen", recruiter.Token, new { }))
        {
            await AssertProblemAsync(missingIfMatch, HttpStatusCode.PreconditionRequired, "PRECONDITION_REQUIRED");
        }

        using (var stale = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/screen", recruiter.Token, new { }, etag: StaleEtag))
        {
            await AssertProblemAsync(stale, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        using (var unrelatedScreen = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/screen", unrelated.Token, new { }, etag: currentEtag))
        {
            await AssertProblemAsync(unrelatedScreen, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var managerScreen = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/screen", manager.Token, new { }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerScreen.StatusCode);
        }

        using (var screened = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/screen", recruiter.Token, new { }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.OK, screened.StatusCode);
            var (body, etag) = await ReadAsync(screened);
            currentEtag = etag;
            Assert.Equal("Screening", body.GetProperty("status").GetString());
            Assert.True(body.GetProperty("actions").GetProperty("canShortlist").GetBoolean());
            Assert.False(body.GetProperty("actions").GetProperty("canScreen").GetBoolean());
        }

        using (var candidateAfterScreen = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", candidate.Token))
        {
            var (body, _) = await ReadAsync(candidateAfterScreen);
            Assert.Equal("Under review", body.GetProperty("status").GetString());
        }

        using (var shortlistMissingReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/shortlist", recruiter.Token, new { }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.OK, shortlistMissingReason.StatusCode);
            var (body, etag) = await ReadAsync(shortlistMissingReason);
            currentEtag = etag;
            Assert.Equal("Shortlisted", body.GetProperty("status").GetString());
        }

        using (var candidateAfterShortlist = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", candidate.Token))
        {
            var (body, _) = await ReadAsync(candidateAfterShortlist);
            Assert.Equal("Shortlisted", body.GetProperty("status").GetString());
            Assert.True(body.GetProperty("actions").GetProperty("canWithdraw").GetBoolean());
        }

        // Internal notes: recruiter writes scoped note; manager/HR read; candidate never sees it.
        using (var noteResponse = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/notes", recruiter.Token,
            new { body = "  Strong communicator  " }))
        {
            Assert.Equal(HttpStatusCode.Created, noteResponse.StatusCode);
            var (body, _) = await ReadAsync(noteResponse);
            Assert.Equal("Strong communicator", body.GetProperty("body").GetString());
            Assert.Equal("Recruiter One", body.GetProperty("authorName").GetString());
            Assert.Equal(recruiter.UserId, body.GetProperty("authorUserId").GetGuid());
            var noteId = body.GetProperty("noteId").GetInt64();
            Assert.EndsWith($"/api/v1/applications/{applicationId}/notes/{noteId}",
                noteResponse.Headers.Location?.OriginalString);
        }

        using (var emptyNote = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/notes", recruiter.Token, new { body = "   " }))
        {
            await AssertProblemAsync(emptyNote, HttpStatusCode.BadRequest, "APPLICATION_NOTE_INVALID", "body");
        }

        using (var managerNote = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/notes", manager.Token, new { body = "Manager note" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerNote.StatusCode);
        }

        foreach (var reader in new[] { recruiter, manager, hrHead })
        {
            using var notesResponse = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/applications/{applicationId}/notes", reader.Token);
            Assert.Equal(HttpStatusCode.OK, notesResponse.StatusCode);
            var notes = await notesResponse.Content.ReadFromJsonAsync<JsonElement>();
            var note = Assert.Single(notes.EnumerateArray());
            Assert.Equal("Strong communicator", note.GetProperty("body").GetString());
        }

        foreach (var reader in new[] { unrelated, salesManager, interviewer })
        {
            using var notesResponse = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/applications/{applicationId}/notes", reader.Token);
            await AssertProblemAsync(notesResponse, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        // Reject is terminal and requires a reason; the confidential reason stays internal.
        using (var rejectWithoutReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/reject", recruiter.Token, new { }, etag: currentEtag))
        {
            await AssertProblemAsync(rejectWithoutReason, HttpStatusCode.BadRequest,
                "APPLICATION_REASON_REQUIRED", "reason");
        }

        const string confidentialReason = "Confidential rejection reason XYZ";
        using (var rejected = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/reject", recruiter.Token,
            new { reason = confidentialReason }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
            var (body, etag) = await ReadAsync(rejected);
            currentEtag = etag;
            Assert.Equal("Rejected", body.GetProperty("status").GetString());
            Assert.False(body.GetProperty("actions").GetProperty("canReject").GetBoolean());
        }

        using (var terminalReject = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/reject", recruiter.Token,
            new { reason = "Again" }, etag: currentEtag))
        {
            await AssertProblemAsync(terminalReject, HttpStatusCode.Conflict, "INVALID_APPLICATION_TRANSITION");
        }

        using (var terminalWithdraw = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", candidate.Token, new { }, etag: currentEtag))
        {
            await AssertProblemAsync(terminalWithdraw, HttpStatusCode.Conflict, "INVALID_APPLICATION_TRANSITION");
        }

        using (var candidateDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, candidateDetail.StatusCode);
            var raw = await candidateDetail.Content.ReadAsStringAsync();
            Assert.Contains("\"status\":\"Not proceeding\"", raw, StringComparison.Ordinal);
            Assert.Contains("pipeline-resume.pdf", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(confidentialReason, raw, StringComparison.Ordinal);
            Assert.DoesNotContain("Strong communicator", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("profileSnapshot", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("jobRequirements", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("notes", raw, StringComparison.OrdinalIgnoreCase);
        }

        using (var candidateHistory = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}/history", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, candidateHistory.StatusCode);
            var raw = await candidateHistory.Content.ReadAsStringAsync();
            Assert.Contains("\"candidateSafe\":true", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(confidentialReason, raw, StringComparison.Ordinal);
            Assert.DoesNotContain(recruiter.UserId.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Strong communicator", raw, StringComparison.Ordinal);
            var (body, _) = await ReadAsync(candidateHistory);
            Assert.Equal(0, body.GetProperty("internal").GetArrayLength());
            var entries = body.GetProperty("candidate").EnumerateArray().ToArray();
            Assert.Equal(4, entries.Length);
            Assert.Equal("Submitted", entries[0].GetProperty("toStatus").GetString());
            Assert.Equal("Under review", entries[1].GetProperty("toStatus").GetString());
            Assert.Equal("Shortlisted", entries[2].GetProperty("toStatus").GetString());
            Assert.Equal("Not proceeding", entries[3].GetProperty("toStatus").GetString());
            foreach (var entry in entries)
            {
                Assert.False(entry.TryGetProperty("reason", out _));
                Assert.False(entry.TryGetProperty("actorUserId", out _));
                Assert.False(entry.TryGetProperty("historyId", out _));
            }
        }

        using (var staffHistory = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}/history", recruiter.Token))
        {
            Assert.Equal(HttpStatusCode.OK, staffHistory.StatusCode);
            var (body, _) = await ReadAsync(staffHistory);
            Assert.False(body.GetProperty("candidateSafe").GetBoolean());
            Assert.Equal(0, body.GetProperty("candidate").GetArrayLength());
            var entries = body.GetProperty("internal").EnumerateArray().ToArray();
            Assert.Equal(4, entries.Length);
            Assert.Equal("Rejected", entries[3].GetProperty("toStatus").GetString());
            Assert.Equal(confidentialReason, entries[3].GetProperty("reason").GetString());
            Assert.Equal(recruiter.UserId, entries[3].GetProperty("actorUserId").GetGuid());
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "JobApplication"
                && log.ObjectId == applicationId.ToString() && log.Action == "ApplicationScreened"
                && log.FromState == "Applied" && log.ToState == "Screening"));
            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "JobApplication"
                && log.ObjectId == applicationId.ToString() && log.Action == "ApplicationShortlisted"
                && log.FromState == "Screening" && log.ToState == "Shortlisted"));
            var rejectedAudit = await database.AuditLogs.AsNoTracking().SingleAsync(log =>
                log.ObjectType == "JobApplication" && log.ObjectId == applicationId.ToString()
                && log.Action == "ApplicationRejected");
            Assert.Equal("Shortlisted", rejectedAudit.FromState);
            Assert.Equal("Rejected", rejectedAudit.ToState);
            Assert.NotEqual(confidentialReason, rejectedAudit.ReasonCode);
            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "JobApplication"
                && log.Action == "ApplicationNoteAdded" && log.ActorUserId == recruiter.UserId));
            var history = await database.ApplicationStatusHistories.AsNoTracking()
                .Where(item => item.ApplicationId == applicationId).OrderBy(item => item.HistoryId).ToArrayAsync();
            Assert.Equal(4, history.Length);
            Assert.Equal(confidentialReason, history[3].Reason);
            Assert.True(await database.OutboxMessages.AnyAsync(message =>
                message.EntityId == applicationId.ToString() && message.EventType == "ApplicationRejected"));
            var note = await database.ApplicationNotes.AsNoTracking().SingleAsync(item =>
                item.ApplicationId == applicationId);
            Assert.Equal("Strong communicator", note.Body);
            Assert.Equal(recruiter.UserId, note.AuthorUserId);
        }
    }

    [Fact]
    public async Task Selection_and_selection_reversal_are_manager_scoped_and_audited()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var salesManager = await CreateStaffAsync(client, masters.SalesDepartmentId, masters.DesignationId,
            "Sales Manager", AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var candidate = await CreateCandidateAsync(client, masters.SkillAId, "Selected Candidate");
        var resume = await UploadAsync(client, candidate.Token, PdfV1, "resume.pdf");
        var job = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters,
            title: "Selectable Engineer");
        var (created, _) = await ApplyAsync(client, candidate.Token, job.JobId, resume.DocumentId);
        var applicationId = created.ApplicationId;

        // The selection action starts after interviews; Week 8 seeds the Interviewing state directly
        // with a matching history row until interview endpoints arrive in Week 9.
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var application = await database.JobApplications.SingleAsync(item => item.ApplicationId == applicationId);
            var now = DateTime.UtcNow;
            application.Status = ApplicationStatuses.Interviewing;
            application.UpdatedBy = recruiter.UserId;
            database.ApplicationStatusHistories.AddRange(
                new ApplicationStatusHistory
                {
                    ApplicationId = applicationId, FromStatus = ApplicationStatuses.Applied,
                    ToStatus = ApplicationStatuses.Screening, ActorUserId = recruiter.UserId,
                    OccurredAtUtc = now.AddMinutes(-3),
                },
                new ApplicationStatusHistory
                {
                    ApplicationId = applicationId, FromStatus = ApplicationStatuses.Screening,
                    ToStatus = ApplicationStatuses.Shortlisted, ActorUserId = recruiter.UserId,
                    OccurredAtUtc = now.AddMinutes(-2),
                },
                new ApplicationStatusHistory
                {
                    ApplicationId = applicationId, FromStatus = ApplicationStatuses.Shortlisted,
                    ToStatus = ApplicationStatuses.Interviewing, ActorUserId = recruiter.UserId,
                    OccurredAtUtc = now.AddMinutes(-1),
                });
            await database.SaveChangesAsync();
        }

        string currentEtag;
        using (var managerDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", manager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, managerDetail.StatusCode);
            var (body, etag) = await ReadAsync(managerDetail);
            currentEtag = etag;
            Assert.True(body.GetProperty("actions").GetProperty("canSelect").GetBoolean());
            Assert.False(body.GetProperty("actions").GetProperty("canReject").GetBoolean());
        }

        using (var recruiterSelect = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/select", recruiter.Token, new { reason = "Selected" },
            etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.Forbidden, recruiterSelect.StatusCode);
        }

        using (var salesSelect = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/select", salesManager.Token, new { reason = "Selected" },
            etag: currentEtag))
        {
            await AssertProblemAsync(salesSelect, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var missingVersion = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/select", manager.Token, new { reason = "Selected" }))
        {
            await AssertProblemAsync(missingVersion, HttpStatusCode.PreconditionRequired, "PRECONDITION_REQUIRED");
        }

        using (var missingReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/select", manager.Token, new { }, etag: currentEtag))
        {
            await AssertProblemAsync(missingReason, HttpStatusCode.BadRequest, "APPLICATION_REASON_REQUIRED", "reason");
        }

        using (var selected = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/select", manager.Token,
            new { reason = "Best fit for the team" }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
            var (body, etag) = await ReadAsync(selected);
            currentEtag = etag;
            Assert.Equal("Selected", body.GetProperty("status").GetString());
            Assert.True(body.GetProperty("selectedAtUtc").ValueKind == JsonValueKind.String);
            Assert.True(body.GetProperty("actions").GetProperty("canReject").GetBoolean());
            Assert.False(body.GetProperty("actions").GetProperty("canSelect").GetBoolean());
        }

        using (var recruiterRejectSelected = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/reject", recruiter.Token,
            new { reason = "Recruiter cannot reverse selection" }, etag: currentEtag))
        {
            await AssertProblemAsync(recruiterRejectSelected, HttpStatusCode.Forbidden,
                "APPLICATION_MANAGER_REQUIRED");
        }

        using (var candidateSelected = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", candidate.Token))
        {
            var (body, _) = await ReadAsync(candidateSelected);
            Assert.Equal("Under consideration", body.GetProperty("status").GetString());
        }

        using (var salesReject = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/reject", salesManager.Token,
            new { reason = "Out of department" }, etag: currentEtag))
        {
            await AssertProblemAsync(salesReject, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var managerReject = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/reject", manager.Token,
            new { reason = "Selection reversed after review" }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.OK, managerReject.StatusCode);
            var (body, _) = await ReadAsync(managerReject);
            Assert.Equal("Rejected", body.GetProperty("status").GetString());
        }

        using (var candidateRejected = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", candidate.Token))
        {
            var (body, _) = await ReadAsync(candidateRejected);
            Assert.Equal("Not proceeding", body.GetProperty("status").GetString());
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var selectAudit = await database.AuditLogs.AsNoTracking().SingleAsync(log =>
                log.ObjectType == "JobApplication" && log.ObjectId == applicationId.ToString()
                && log.Action == "ApplicationSelected");
            Assert.Equal(manager.UserId, selectAudit.ActorUserId);
            Assert.Equal("Interviewing", selectAudit.FromState);
            Assert.Equal("Selected", selectAudit.ToState);
            Assert.Equal("ReasonProvided", selectAudit.ReasonCode);
            var reversal = await database.AuditLogs.AsNoTracking().SingleAsync(log =>
                log.ObjectType == "JobApplication" && log.ObjectId == applicationId.ToString()
                && log.Action == "ApplicationRejected");
            Assert.Equal(manager.UserId, reversal.ActorUserId);
            Assert.Equal("Selected", reversal.FromState);
            Assert.Equal("Rejected", reversal.ToState);
            Assert.Equal("SelectionReversed", reversal.ReasonCode);
            var history = await database.ApplicationStatusHistories.AsNoTracking()
                .Where(item => item.ApplicationId == applicationId).OrderBy(item => item.HistoryId).ToArrayAsync();
            Assert.Equal(6, history.Length);
            Assert.Equal("Applied", history[0].ToStatus);
            Assert.Equal("Interviewing", history[3].ToStatus);
            Assert.Equal("Selected", history[4].ToStatus);
            Assert.Equal("Best fit for the team", history[4].Reason);
            Assert.Equal("Rejected", history[5].ToStatus);
            Assert.Equal("Selection reversed after review", history[5].Reason);
        }
    }

    [Fact]
    public async Task Withdraw_is_owner_only_etag_checked_terminal_and_releases_job_cancellation()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var candidate = await CreateCandidateAsync(client, masters.SkillAId, "Withdrawing Candidate");
        var other = await CreateCandidateAsync(client, masters.SkillAId, "Other Candidate");
        var resume = await UploadAsync(client, candidate.Token, PdfV1, "resume.pdf");
        var job = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters,
            title: "Withdrawable Engineer");
        var (created, _) = await ApplyAsync(client, candidate.Token, job.JobId, resume.DocumentId);
        var applicationId = created.ApplicationId;

        string currentEtag;
        using (var detail = await SendAsync(client, HttpMethod.Get, $"/api/v1/applications/{applicationId}",
            candidate.Token))
        {
            var (body, etag) = await ReadAsync(detail);
            currentEtag = etag;
            Assert.Equal("Submitted", body.GetProperty("status").GetString());
            Assert.True(body.GetProperty("actions").GetProperty("canWithdraw").GetBoolean());
        }

        // TC-19: accepted offers cannot be withdrawn; seed the OfferAccepted state directly until
        // offer endpoints arrive in Week 11.
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await database.JobApplications.SingleAsync(item => item.ApplicationId == applicationId);
            row.Status = ApplicationStatuses.OfferAccepted;
            row.SelectedAtUtc = DateTime.UtcNow;
            await database.SaveChangesAsync();
        }

        string acceptedEtag;
        using (var acceptedDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", candidate.Token))
        {
            Assert.Equal(HttpStatusCode.OK, acceptedDetail.StatusCode);
            var (body, etag) = await ReadAsync(acceptedDetail);
            acceptedEtag = etag;
            Assert.Equal("Offer accepted", body.GetProperty("status").GetString());
            Assert.False(body.GetProperty("actions").GetProperty("canWithdraw").GetBoolean());
        }

        using (var acceptedWithdraw = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", candidate.Token, new { }, etag: acceptedEtag))
        {
            await AssertProblemAsync(acceptedWithdraw, HttpStatusCode.Conflict, "INVALID_APPLICATION_TRANSITION");
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await database.JobApplications.AsNoTracking().SingleAsync(item =>
                item.ApplicationId == applicationId);
            Assert.Equal(ApplicationStatuses.OfferAccepted, row.Status);
            Assert.False(await database.ApplicationStatusHistories.AnyAsync(item =>
                item.ApplicationId == applicationId && item.ToStatus == ApplicationStatuses.Withdrawn));
        }

        // Return to a withdrawable state with a fresh history row (Week 11 offer endpoints own the
        // full decline/expire/rescind lifecycle).
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await database.JobApplications.SingleAsync(item => item.ApplicationId == applicationId);
            row.Status = ApplicationStatuses.Shortlisted;
            await database.SaveChangesAsync();
        }

        using (var activeDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/applications/{applicationId}", candidate.Token))
        {
            var (body, etag) = await ReadAsync(activeDetail);
            currentEtag = etag;
            Assert.Equal("Shortlisted", body.GetProperty("status").GetString());
            Assert.True(body.GetProperty("actions").GetProperty("canWithdraw").GetBoolean());
        }

        // A live application blocks BR-02 job cancellation.
        string jobEtag;
        using (var jobDetail = await SendAsync(client, HttpMethod.Get, $"/api/v1/jobs/{job.JobId}",
            recruiter.Token))
        {
            Assert.Equal(HttpStatusCode.OK, jobDetail.StatusCode);
            var (_, etag) = await ReadAsync(jobDetail);
            jobEtag = etag;
        }

        using (var cancelBlocked = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{job.JobId}/cancel", recruiter.Token, new { reason = "No longer hiring" }, jobEtag))
        {
            await AssertProblemAsync(cancelBlocked, HttpStatusCode.Conflict, "JOB_HAS_LIVE_COMMITMENTS");
        }

        using (var stillPublished = await SendAsync(client, HttpMethod.Get, $"/api/v1/jobs/{job.JobId}",
            recruiter.Token))
        {
            var (body, _) = await ReadAsync(stillPublished);
            Assert.Equal("Published", body.GetProperty("status").GetString());
        }

        using (var missingIfMatch = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", candidate.Token, new { }))
        {
            await AssertProblemAsync(missingIfMatch, HttpStatusCode.PreconditionRequired, "PRECONDITION_REQUIRED");
        }

        using (var stale = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", candidate.Token, new { }, etag: StaleEtag))
        {
            await AssertProblemAsync(stale, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        using (var otherWithdraw = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", other.Token, new { }, etag: currentEtag))
        {
            await AssertProblemAsync(otherWithdraw, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        }

        using (var recruiterWithdraw = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", recruiter.Token, new { }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.Forbidden, recruiterWithdraw.StatusCode);
        }

        using (var withdrawn = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", candidate.Token,
            new { reason = "Accepted another role" }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
            var (body, etag) = await ReadAsync(withdrawn);
            currentEtag = etag;
            Assert.Equal("Withdrawn", body.GetProperty("status").GetString());
            Assert.False(body.GetProperty("actions").GetProperty("canWithdraw").GetBoolean());
        }

        using (var withdrawAgain = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/withdraw", candidate.Token, new { }, etag: currentEtag))
        {
            await AssertProblemAsync(withdrawAgain, HttpStatusCode.Conflict, "INVALID_APPLICATION_TRANSITION");
        }

        using (var recruiterScreenTerminal = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/applications/{applicationId}/screen", recruiter.Token, new { }, etag: currentEtag))
        {
            await AssertProblemAsync(recruiterScreenTerminal, HttpStatusCode.Conflict,
                "INVALID_APPLICATION_TRANSITION");
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await database.JobApplications.AsNoTracking().SingleAsync(item =>
                item.ApplicationId == applicationId);
            Assert.Equal(ApplicationStatuses.Withdrawn, row.Status);
            var history = await database.ApplicationStatusHistories.AsNoTracking()
                .Where(item => item.ApplicationId == applicationId).OrderBy(item => item.HistoryId).ToArrayAsync();
            Assert.Contains(history, item => item.ToStatus == ApplicationStatuses.Withdrawn
                && item.FromStatus == ApplicationStatuses.Shortlisted
                && item.Reason == "Accepted another role" && item.ActorUserId == candidate.UserId);
            Assert.True(await database.AuditLogs.AnyAsync(log => log.ObjectType == "JobApplication"
                && log.ObjectId == applicationId.ToString() && log.Action == "ApplicationWithdrawn"
                && log.ActorUserId == candidate.UserId && log.FromState == "Shortlisted"
                && log.ToState == "Withdrawn"));
            Assert.True(await database.OutboxMessages.AnyAsync(message =>
                message.EntityId == applicationId.ToString() && message.EventType == "ApplicationWithdrawn"));
        }

        using (var candidateList = await SendAsync(client, HttpMethod.Get, "/api/v1/applications/me",
            candidate.Token))
        {
            var (list, _) = await ReadAsync(candidateList);
            var item = Assert.Single(list.GetProperty("items").EnumerateArray().ToArray(),
                entry => entry.GetProperty("applicationId").GetInt64() == applicationId);
            Assert.Equal("Withdrawn", item.GetProperty("status").GetString());
            Assert.False(item.GetProperty("canWithdraw").GetBoolean());
        }

        // With no live applications left, the job can be cancelled and stops accepting applications.
        using (var cancelled = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{job.JobId}/cancel", recruiter.Token, new { reason = "Role closed" }, jobEtag))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
            var (body, _) = await ReadAsync(cancelled);
            Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        }

        using (var applyToCancelled = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{job.JobId}/applications", other.Token,
            new { resumeDocumentId = 123456 }))
        {
            await AssertProblemAsync(applyToCancelled, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }
    }

    [Fact]
    public async Task Apply_and_withdraw_roll_back_atomically_when_audit_or_outbox_fails()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var candidate = await CreateCandidateAsync(client, masters.SkillAId, "Rollback Candidate");
        var resume = await UploadAsync(client, candidate.Token, PdfV1, "resume.pdf");
        var job = await CreatePublishedJobAsync(client, recruiter, manager, hrHead, masters,
            title: "Rollback Engineer");

        int baselineHistories, baselineAppAudits, baselineSubmittedOutbox;
        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            baselineHistories = await database.ApplicationStatusHistories.CountAsync();
            baselineAppAudits = await database.AuditLogs.CountAsync(log => log.ObjectType == "JobApplication");
            baselineSubmittedOutbox = await database.OutboxMessages
                .CountAsync(item => item.EventType == "ApplicationSubmitted");
        }

        using (var auditFactory = CreateFactoryWith(services =>
               {
                   services.RemoveAll<IAuditLogWriter>();
                   services.AddScoped<IAuditLogWriter, ThrowingAuditLogWriter>();
               }))
        using (var failingClient = auditFactory.CreateClient())
        using (var failedApply = await SendAsync(failingClient, HttpMethod.Post,
            $"/api/v1/jobs/{job.JobId}/applications", candidate.Token,
            new { resumeDocumentId = resume.DocumentId }))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, failedApply.StatusCode);
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            Assert.False(await database.JobApplications.AnyAsync(item => item.JobId == job.JobId));
            Assert.Equal(baselineHistories, await database.ApplicationStatusHistories.CountAsync());
            Assert.Equal(baselineAppAudits,
                await database.AuditLogs.CountAsync(log => log.ObjectType == "JobApplication"));
            Assert.Equal(baselineSubmittedOutbox, await database.OutboxMessages
                .CountAsync(item => item.EventType == "ApplicationSubmitted"));
        }

        using (var outboxFactory = CreateFactoryWith(services =>
               {
                   services.RemoveAll<IOutboxWriter>();
                   services.AddScoped<IOutboxWriter, ThrowingOutboxWriter>();
               }))
        using (var outboxClient = outboxFactory.CreateClient())
        using (var failedOutboxApply = await SendAsync(outboxClient, HttpMethod.Post,
            $"/api/v1/jobs/{job.JobId}/applications", candidate.Token,
            new { resumeDocumentId = resume.DocumentId }))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, failedOutboxApply.StatusCode);
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            Assert.False(await database.JobApplications.AnyAsync(item => item.JobId == job.JobId));
            Assert.Equal(baselineHistories, await database.ApplicationStatusHistories.CountAsync());
            Assert.Equal(baselineAppAudits,
                await database.AuditLogs.CountAsync(log => log.ObjectType == "JobApplication"));
            Assert.Equal(baselineSubmittedOutbox, await database.OutboxMessages
                .CountAsync(item => item.EventType == "ApplicationSubmitted"));
        }

        var (created, _) = await ApplyAsync(client, candidate.Token, job.JobId, resume.DocumentId);
        string currentEtag;
        using (var detail = await SendAsync(client, HttpMethod.Get, $"/api/v1/applications/{created.ApplicationId}",
            candidate.Token))
        {
            var (_, etag) = await ReadAsync(detail);
            currentEtag = etag;
        }

        using (var auditFactory = CreateFactoryWith(services =>
               {
                   services.RemoveAll<IAuditLogWriter>();
                   services.AddScoped<IAuditLogWriter, ThrowingAuditLogWriter>();
               }))
        using (var failingClient = auditFactory.CreateClient())
        using (var failedWithdraw = await SendAsync(failingClient, HttpMethod.Post,
            $"/api/v1/applications/{created.ApplicationId}/withdraw", candidate.Token,
            new { reason = "Should roll back" }, etag: currentEtag))
        {
            Assert.Equal(HttpStatusCode.InternalServerError, failedWithdraw.StatusCode);
        }

        using (var scope = sql.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var row = await database.JobApplications.AsNoTracking().SingleAsync(item =>
                item.ApplicationId == created.ApplicationId);
            Assert.Equal(ApplicationStatuses.Applied, row.Status);
            var histories = await database.ApplicationStatusHistories.AsNoTracking()
                .Where(item => item.ApplicationId == created.ApplicationId).ToArrayAsync();
            Assert.Single(histories);
            Assert.Equal(ApplicationStatuses.Applied, histories[0].ToStatus);
            Assert.False(await database.OutboxMessages.AnyAsync(message =>
                message.EntityId == created.ApplicationId.ToString() && message.EventType == "ApplicationWithdrawn"));
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateFactoryWith(
        Action<IServiceCollection> configureServices) =>
        sql.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => configureServices(services)));

    private async Task<Masters> CreateMastersAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        using var scope = sql.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        var it = new Department { Code = $"IT{suffix}", Name = $"Information Technology {suffix}" };
        var sales = new Department { Code = $"SL{suffix}", Name = $"Sales {suffix}" };
        var designation = new Designation { Name = $"Engineer {suffix}" };
        var employmentType = new EmploymentType { Code = $"FT{suffix}", Name = $"Full Time {suffix}" };
        var location = new Location { Name = $"Pune {suffix}" };
        var workMode = new WorkMode { Code = $"HY{suffix}", Name = $"Hybrid {suffix}" };
        var skillA = new Skill { Name = $"C# {suffix}", NormalizedName = $"c# {suffix}" };
        var skillB = new Skill { Name = $"SQL {suffix}", NormalizedName = $"sql {suffix}" };
        database.AddRange(it, sales, designation, employmentType, location, workMode, skillA, skillB);
        await database.SaveChangesAsync();
        return new Masters(
            suffix,
            it.DepartmentId,
            sales.DepartmentId,
            designation.DesignationId,
            designation.Name,
            employmentType.EmploymentTypeId,
            employmentType.Name,
            location.LocationId,
            location.Name,
            workMode.WorkModeId,
            workMode.Name,
            skillA.SkillId,
            skillB.SkillId);
    }

    private async Task<Staff> CreateStaffAsync(HttpClient client, long departmentId, long designationId,
        string fullName, params string[] roles)
    {
        var email = $"app-staff-{Guid.NewGuid():N}@example.test";
        using var scope = sql.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        var user = new HireFlowUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            EmailConfirmed = true,
            IsActive = true,
        };
        var created = await users.CreateAsync(user, DefaultPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
        foreach (var role in roles)
        {
            var assigned = await users.AddToRoleAsync(user, role);
            Assert.True(assigned.Succeeded, string.Join("; ", assigned.Errors.Select(error => error.Description)));
        }

        var profile = new EmployeeProfile
        {
            UserId = user.Id,
            DepartmentId = departmentId,
            DesignationId = designationId,
            EmployeeCode = ($"E{Guid.NewGuid():N}")[..20],
            FullName = fullName,
        };
        database.Add(profile);
        await database.SaveChangesAsync();
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = DefaultPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var token = loginBody.RootElement.GetProperty("accessToken").GetString()!;
        return new Staff(user.Id, email, token, profile.EmployeeId, departmentId);
    }

    private async Task<CandidateSession> CreateCandidateAsync(HttpClient client, long skillId, string fullName,
        bool createProfile = true)
    {
        var email = $"app-candidate-{Guid.NewGuid():N}@example.test";
        using var scope = sql.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<HireFlowUser>>();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        var user = new HireFlowUser
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            EmailConfirmed = true,
            IsActive = true,
        };
        var created = await users.CreateAsync(user, CandidatePassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Description)));
        var role = await users.AddToRoleAsync(user, AppRoles.Candidate);
        Assert.True(role.Succeeded, string.Join("; ", role.Errors.Select(error => error.Description)));
        long candidateId = 0;
        if (createProfile)
        {
            var profile = new CandidateProfile
            {
                UserId = user.Id,
                FullName = fullName,
                Phone = "+91-0000000000",
                Location = "Pune",
                CurrentDesignation = "Engineer",
                ExperienceMonths = 36,
                NoticeDays = 30,
                ExpectedSalary = 1200000m,
                Currency = "INR",
                PortfolioUrl = "https://example.invalid/portfolio",
                LinkedInUrl = "https://example.invalid/linkedin",
            };
            database.Add(profile);
            await database.SaveChangesAsync();
            candidateId = profile.CandidateId;
            database.AddRange(
                new CandidateEducation
                {
                    CandidateId = candidateId,
                    Degree = "B.Tech",
                    Institution = "Synthetic Institute",
                    PassingYear = 2022,
                },
                new CandidateExperience
                {
                    CandidateId = candidateId,
                    Company = "Synthetic Corp",
                    Designation = "Engineer",
                    StartDate = new DateOnly(2022, 7, 1),
                },
                new CandidateSkill { CandidateId = candidateId, SkillId = skillId });
            await database.SaveChangesAsync();
        }

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = CandidatePassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;
        return new CandidateSession(user.Id, email, token, candidateId);
    }

    private async Task<JobSession> CreatePublishedJobAsync(HttpClient client, Staff recruiter, Staff manager,
        Staff hrHead, Masters masters, string? title = null, DateTime? deadlineUtc = null)
    {
        var created = await CreateDraftJobAsync(client, recruiter, manager, hrHead, masters, title, deadlineUtc);
        using var published = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{created.JobId}/publish", recruiter.Token, etag: created.ETag);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        var (body, etag) = await ReadAsync(published);
        Assert.Equal("Published", body.GetProperty("status").GetString());
        return created with { ETag = etag, Slug = body.GetProperty("slug").GetString()!,
            Title = body.GetProperty("title").GetString()! };
    }

    private async Task<JobSession> CreateDraftJobAsync(HttpClient client, Staff recruiter, Staff manager,
        Staff hrHead, Masters masters, string? title = null, DateTime? deadlineUtc = null)
    {
        var requisition = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var jobTitle = title ?? $"Engineer {suffix}";
        var slug = $"job-{suffix}";
        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiter.Token, new
        {
            requisitionId = requisition.RequisitionId,
            title = jobTitle,
            slug,
            description = $"Description for {jobTitle}",
            locationId = masters.LocationId,
            workModeId = masters.WorkModeId,
            allocatedVacancies = 1,
            deadlineUtc = deadlineUtc ?? DateTime.UtcNow.AddDays(30),
            skillIds = new[] { masters.SkillAId },
            recruiterIds = new[] { recruiter.EmployeeId },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var (body, etag) = await ReadAsync(created);
        return new JobSession(body.GetProperty("jobId").GetInt64(), slug, jobTitle, etag);
    }

    private async Task<(long RequisitionId, string RequestNo)> CreateApprovedRequisitionAsync(HttpClient client,
        Staff manager, Staff hrHead, Masters masters)
    {
        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", manager.Token,
            new
            {
                departmentId = manager.DepartmentId,
                designationId = masters.DesignationId,
                employmentTypeId = masters.EmploymentTypeId,
                vacancyCount = 2,
                minExperienceMonths = 24,
                maxExperienceMonths = 48,
                salaryMin = 600000m,
                salaryMax = 1000000m,
                currency = "INR",
                priority = "High",
                reason = $"Application test funding {masters.Suffix}",
                expectedJoiningDate = new DateOnly(2027, 6, 1),
                skillIds = new[] { masters.SkillAId },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var (requisition, etag) = await ReadAsync(created);
        var requisitionId = requisition.GetProperty("requisitionId").GetInt64();
        using var submitted = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/submit", manager.Token, etag: etag);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var (_, submittedEtag) = await ReadAsync(submitted);
        using var approved = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/approve", hrHead.Token,
            new { comment = "Approved for application tests" }, submittedEtag);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var (approvedBody, _) = await ReadAsync(approved);
        return (requisitionId, approvedBody.GetProperty("requestNo").GetString()!);
    }

    private async Task<DocumentView> UploadAsync(HttpClient client, string token, byte[] bytes, string fileName)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        form.Add(file, "file", fileName);
        using var request = new HttpRequestMessage(HttpMethod.Post, DocumentsPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = form;
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new DocumentView(body.GetProperty("documentId").GetInt64(),
            body.GetProperty("versionNo").GetInt32());
    }

    private static async Task<(ApplicationCreated Created, string ETag)> ApplyAsync(HttpClient client, string token,
        long jobId, long resumeDocumentId, string? source = null)
    {
        using var response = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{jobId}/applications", token,
            new { resumeDocumentId, source });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var body = await response.Content.ReadFromJsonAsync<ApplicationCreated>();
        Assert.NotNull(body);
        Assert.EndsWith($"/api/v1/applications/{body!.ApplicationId}", response.Headers.Location!.OriginalString);
        return (body, response.Headers.ETag?.Tag ?? string.Empty);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string uri,
        string? token, object? body = null, string? etag = null)
    {
        using var request = new HttpRequestMessage(method, uri);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    private static async Task<(JsonElement Body, string ETag)> ReadAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(raw);
        return (document.RootElement.Clone(), response.Headers.ETag?.Tag ?? string.Empty);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code,
        string? field = null)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode,
            $"Expected {(int)status} {code}, got {(int)response.StatusCode}: {raw}");
        Assert.True(
            string.Equals("application/problem+json", response.Content.Headers.ContentType?.MediaType,
                StringComparison.Ordinal),
            $"Expected problem+json, got '{response.Content.Headers.ContentType?.MediaType}': {raw}");
        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        Assert.Equal(code, root.GetProperty("code").GetString());
        Assert.Equal((int)status, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        if (field is not null)
        {
            Assert.True(root.TryGetProperty("errors", out var errors) && errors.TryGetProperty(field, out _),
                $"Expected field error '{field}' in {raw}");
        }
    }

    private sealed record Masters(
        string Suffix,
        long ItDepartmentId,
        long SalesDepartmentId,
        long DesignationId,
        string DesignationName,
        long EmploymentTypeId,
        string EmploymentTypeName,
        long LocationId,
        string LocationName,
        long WorkModeId,
        string WorkModeName,
        long SkillAId,
        long SkillBId);

    private sealed record Staff(Guid UserId, string Email, string Token, long EmployeeId, long DepartmentId);

    private sealed record CandidateSession(Guid UserId, string Email, string Token, long CandidateId);

    private sealed record JobSession(long JobId, string Slug, string Title, string ETag);

    private sealed record DocumentView(long DocumentId, int VersionNo);

    private sealed class ThrowingAuditLogWriter : IAuditLogWriter
    {
        public Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated audit persistence failure.");
    }

    private sealed class ThrowingOutboxWriter : IOutboxWriter
    {
        public Task EnqueueAsync(OutboxEnvelope envelope, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated outbox persistence failure.");
    }
}
