using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HireFlow.Application.Authorization;
using HireFlow.Domain.Jobs;
using HireFlow.Domain.Organization;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class JobTests(SqlServerFixture sql)
{
    private const string DefaultPassword = "integration job passphrase";

    [Fact]
    public async Task Job_validation_authorization_and_scope_conceal_unassigned_jobs()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var managerTwo = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "IT Manager Two", AppRoles.Manager);
        var salesManager = await CreateStaffAsync(client, masters.SalesDepartmentId, masters.DesignationId,
            "Sales Manager", AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiterOne = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var recruiterTwo = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter Two", AppRoles.Recruiter);
        var admin = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Admin",
            AppRoles.Admin);
        var approved = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 4);
        var draftRequisition = await CreateRequisitionAsync(client, manager, masters, manager.DepartmentId,
            vacancyCount: 2, reason: "Unapproved funding");

        // Invalid payloads are rejected with field errors; master/recruiter references must be active.
        (object Body, string Field)[] invalidCases =
        [
            (JobBody(masters, approved.RequisitionId, "title-blank", "   ", recruiterIds: [recruiterOne.EmployeeId]),
                "title"),
            (JobBody(masters, approved.RequisitionId, "Bad Slug!", "Bad Slug", recruiterIds: [recruiterOne.EmployeeId]),
                "slug"),
            (JobBody(masters, approved.RequisitionId, "alloc-zero", "Zero allocation", allocatedVacancies: 0,
                recruiterIds: [recruiterOne.EmployeeId]), "allocatedVacancies"),
            (JobBody(masters, approved.RequisitionId, "no-skills", "No skills", skillIds: [],
                recruiterIds: [recruiterOne.EmployeeId]), "skillIds"),
            (JobBody(masters, approved.RequisitionId, "bad-skill", "Inactive skill",
                skillIds: [masters.InactiveSkillId], recruiterIds: [recruiterOne.EmployeeId]), "skillIds"),
            (JobBody(masters, approved.RequisitionId, "bad-location", "Inactive location",
                locationId: masters.InactiveLocationId, recruiterIds: [recruiterOne.EmployeeId]), "locationId"),
            (JobBody(masters, approved.RequisitionId, "bad-workmode", "Inactive work mode",
                workModeId: masters.InactiveWorkModeId, recruiterIds: [recruiterOne.EmployeeId]), "workModeId"),
            (JobBody(masters, approved.RequisitionId, "no-recruiters", "No recruiters", recruiterIds: []),
                "recruiterIds"),
            (JobBody(masters, approved.RequisitionId, "non-recruiter", "Wrong role",
                recruiterIds: [manager.EmployeeId]), "recruiterIds"),
            (JobBody(masters, approved.RequisitionId, "dup-recruiters", "Duplicate recruiters",
                recruiterIds: [recruiterOne.EmployeeId, recruiterOne.EmployeeId]), "recruiterIds"),
        ];

        foreach (var (body, field) in invalidCases)
        {
            using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token, body);
            await AssertProblemAsync(response, HttpStatusCode.BadRequest, "JOB_INVALID", field);
        }

        using (var unapproved = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token,
            JobBody(masters, draftRequisition.RequisitionId, "unapproved-job", "Unapproved job",
                recruiterIds: [recruiterOne.EmployeeId])))
        {
            await AssertProblemAsync(unapproved, HttpStatusCode.Conflict, "JOB_REQUISITION_NOT_APPROVED");
        }

        // Only recruiters can create jobs.
        foreach (var actor in new[] { manager, hrHead })
        {
            using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", actor.Token,
                JobBody(masters, approved.RequisitionId, $"forbidden-{suffix}", "Forbidden",
                    recruiterIds: [recruiterOne.EmployeeId]));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"engineer-{suffix}", $"Engineer {suffix}",
                allocatedVacancies: 2, recruiterIds: [recruiterOne.EmployeeId],
                skillIds: [masters.SkillAId, masters.SkillBId]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var (job, etag) = await ReadAsync(created);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var jobId = job.GetProperty("jobId").GetInt64();
        var jobNo = job.GetProperty("jobNo").GetString()!;
        Assert.StartsWith($"JOB-{DateTime.UtcNow.Year}-", jobNo, StringComparison.Ordinal);
        Assert.Equal($"engineer-{suffix}", job.GetProperty("slug").GetString());
        Assert.Equal("Draft", job.GetProperty("status").GetString());
        Assert.Equal(approved.RequestNo, job.GetProperty("requestNo").GetString());
        Assert.Equal("Approved", job.GetProperty("requisitionStatus").GetString());
        Assert.Equal("Information Technology " + masters.Suffix, job.GetProperty("departmentName").GetString());
        Assert.Equal(masters.DesignationName, job.GetProperty("designationName").GetString());
        Assert.Equal(masters.EmploymentTypeName, job.GetProperty("employmentTypeName").GetString());
        Assert.Equal(24, job.GetProperty("minExperienceMonths").GetInt32());
        Assert.Equal(48, job.GetProperty("maxExperienceMonths").GetInt32());
        Assert.Equal(2, job.GetProperty("skills").GetArrayLength());
        Assert.Equal("Recruiter One", job.GetProperty("recruiters")[0].GetProperty("fullName").GetString());
        Assert.False(job.TryGetProperty("salaryMin", out _));
        Assert.True(job.GetProperty("actions").GetProperty("canEdit").GetBoolean());
        Assert.True(job.GetProperty("actions").GetProperty("canPublish").GetBoolean());
        Assert.False(job.GetProperty("actions").GetProperty("canHold").GetBoolean());
        Assert.NotNull(created.Headers.Location);
        Assert.False(string.IsNullOrWhiteSpace(etag));

        using (var duplicateSlug = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"engineer-{suffix}", "Duplicate slug",
                recruiterIds: [recruiterOne.EmployeeId])))
        {
            await AssertProblemAsync(duplicateSlug, HttpStatusCode.Conflict, "JOB_SLUG_TAKEN");
        }

        // Active recruiter options power the job form picker; read requires Job.Read.
        using (var optionsResponse = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs/recruiter-options",
            hrHead.Token))
        {
            Assert.Equal(HttpStatusCode.OK, optionsResponse.StatusCode);
            var options = await optionsResponse.Content.ReadFromJsonAsync<JsonElement>();
            var names = options.EnumerateArray()
                .Select(item => item.GetProperty("fullName").GetString())
                .ToArray();
            Assert.Contains("Recruiter One", names);
            Assert.Contains("Recruiter Two", names);
            Assert.DoesNotContain("IT Manager", names);
        }
        using (var deniedOptions = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs/recruiter-options",
            admin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, deniedOptions.StatusCode);
        }

        // Unassigned recruiters cannot see or mutate the job (concealed as 404).
        using (var twoList = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?pageSize=100", recruiterTwo.Token))
        {
            var (list, _) = await ReadAsync(twoList);
            Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("jobId").GetInt64() == jobId);
        }

        using (var twoDetail = await SendAsync(client, HttpMethod.Get, $"/api/v1/jobs/{jobId}", recruiterTwo.Token))
        {
            await AssertProblemAsync(twoDetail, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var twoUpdate = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}", recruiterTwo.Token,
            JobBody(masters, approved.RequisitionId, $"engineer-{suffix}", "Hijack",
                recruiterIds: [recruiterTwo.EmployeeId]), etag))
        {
            await AssertProblemAsync(twoUpdate, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var twoPublish = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/publish",
            recruiterTwo.Token, etag: etag))
        {
            await AssertProblemAsync(twoPublish, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        // Managers read jobs for their own department only; HR Head reads all departments.
        foreach (var reader in new[] { manager, managerTwo, hrHead, recruiterOne })
        {
            using var detail = await SendAsync(client, HttpMethod.Get, $"/api/v1/jobs/{jobId}", reader.Token);
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        }

        using (var salesDetail = await SendAsync(client, HttpMethod.Get, $"/api/v1/jobs/{jobId}", salesManager.Token))
        {
            await AssertProblemAsync(salesDetail, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var salesList = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?pageSize=100",
            salesManager.Token))
        {
            var (list, _) = await ReadAsync(salesList);
            Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("jobId").GetInt64() == jobId);
        }

        using (var hrList = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?pageSize=100", hrHead.Token))
        {
            var (list, _) = await ReadAsync(hrList);
            Assert.Contains(list.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("jobId").GetInt64() == jobId);
        }

        using (var managerList = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?pageSize=100", manager.Token))
        {
            var (list, _) = await ReadAsync(managerList);
            Assert.Contains(list.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("jobId").GetInt64() == jobId);
        }

        using (var recruiterList = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?pageSize=100",
            recruiterOne.Token))
        {
            var (list, _) = await ReadAsync(recruiterList);
            Assert.Contains(list.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("jobId").GetInt64() == jobId);
        }

        // Internal query allowlists and filters.
        using (var bySkill = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/jobs?skillId={masters.SkillBId}&pageSize=100", recruiterOne.Token))
        {
            var (list, _) = await ReadAsync(bySkill);
            Assert.Contains(list.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("jobId").GetInt64() == jobId);
        }

        using (var byLocation = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/jobs?locationId={masters.LocationId}&status=Draft&search={suffix}&pageSize=100",
            recruiterOne.Token))
        {
            var (list, _) = await ReadAsync(byLocation);
            Assert.Equal(1, list.GetProperty("totalRecords").GetInt32());
        }

        using (var badStatus = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?status=Pending",
            recruiterOne.Token))
        {
            await AssertProblemAsync(badStatus, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "status");
        }

        using (var badSort = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?sort=salaryMin",
            recruiterOne.Token))
        {
            await AssertProblemAsync(badSort, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "sort");
        }

        using (var badDirection = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?direction=side",
            recruiterOne.Token))
        {
            await AssertProblemAsync(badDirection, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "direction");
        }

        using (var tooLarge = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs?pageSize=101", hrHead.Token))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);
        }

        // Admin, interviewer and anonymous callers cannot read internal jobs.
        var interviewer = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Interviewer", AppRoles.Interviewer);
        foreach (var token in new[] { admin.Token, interviewer.Token, null })
        {
            using var response = await SendAsync(client, HttpMethod.Get, "/api/v1/jobs", token);
            Assert.Equal(token is null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden, response.StatusCode);
        }

        // A draft job is never publicly visible.
        using (var publicDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs/engineer-{suffix}", null))
        {
            await AssertProblemAsync(publicDetail, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var publicSearch = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?search={Uri.EscapeDataString($"Engineer {suffix}")}", null))
        {
            Assert.Equal(HttpStatusCode.OK, publicSearch.StatusCode);
            var (list, _) = await ReadAsync(publicSearch);
            Assert.Equal(0, list.GetProperty("totalRecords").GetInt32());
        }
    }

    [Fact]
    public async Task Job_lifecycle_enforces_etags_reasons_audit_outbox_and_post_publish_description_audit()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Recruiter",
            AppRoles.Recruiter);
        var approved = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 3);

        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiter.Token,
            JobBody(masters, approved.RequisitionId, $"platform-engineer-{suffix}", "Platform Engineer",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId],
                skillIds: [masters.SkillAId, masters.SkillBId],
                description: "Initial description"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var (createdBody, etag1) = await ReadAsync(created);
        var jobId = createdBody.GetProperty("jobId").GetInt64();
        var slug = createdBody.GetProperty("slug").GetString()!;

        // Update requires If-Match and a current version.
        using (var missingIfMatch = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}",
            recruiter.Token, JobBody(masters, approved.RequisitionId, slug, "Platform Engineer",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId])))
        {
            await AssertProblemAsync(missingIfMatch, HttpStatusCode.PreconditionRequired, "PRECONDITION_REQUIRED");
        }

        using (var malformedIfMatch = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}",
            recruiter.Token, JobBody(masters, approved.RequisitionId, slug, "Platform Engineer",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId]), "\"not-an-etag\""))
        {
            await AssertProblemAsync(malformedIfMatch, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        using (var movedRequisition = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}",
            recruiter.Token, JobBody(masters, approved.RequisitionId + 999999, slug, "Platform Engineer",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId]), etag1))
        {
            await AssertProblemAsync(movedRequisition, HttpStatusCode.BadRequest, "JOB_INVALID", "requisitionId");
        }

        using var updatedResponse = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}",
            recruiter.Token, JobBody(masters, approved.RequisitionId, slug, $"Platform Engineer {suffix}",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId],
                skillIds: [masters.SkillAId, masters.SkillBId], description: "Updated draft description"), etag1);
        Assert.Equal(HttpStatusCode.OK, updatedResponse.StatusCode);
        var (updated, etag2) = await ReadAsync(updatedResponse);
        Assert.NotEqual(etag1, etag2);
        Assert.Equal($"Platform Engineer {suffix}", updated.GetProperty("title").GetString());
        Assert.Equal("Updated draft description", updated.GetProperty("description").GetString());

        using (var staleUpdate = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}",
            recruiter.Token, JobBody(masters, approved.RequisitionId, slug, "Stale",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId]), etag1))
        {
            await AssertProblemAsync(staleUpdate, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        // Publish requires the current ETag and starts the lifecycle.
        using (var missingPublishIfMatch = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{jobId}/publish", recruiter.Token))
        {
            await AssertProblemAsync(missingPublishIfMatch, HttpStatusCode.PreconditionRequired, "PRECONDITION_REQUIRED");
        }

        using (var stalePublish = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/publish",
            recruiter.Token, etag: etag1))
        {
            await AssertProblemAsync(stalePublish, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        using var publishedResponse = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/publish",
            recruiter.Token, etag: etag2);
        Assert.Equal(HttpStatusCode.OK, publishedResponse.StatusCode);
        var (published, etag3) = await ReadAsync(publishedResponse);
        Assert.Equal("Published", published.GetProperty("status").GetString());
        var publishedAt = published.GetProperty("publishedAtUtc").GetDateTime();
        Assert.True(published.GetProperty("actions").GetProperty("canHold").GetBoolean());
        Assert.True(published.GetProperty("actions").GetProperty("canResume").GetBoolean() == false);
        Assert.False(published.GetProperty("actions").GetProperty("canPublish").GetBoolean());

        // Public endpoints expose only public-safe fields once published.
        using (var publicDetail = await SendAsync(client, HttpMethod.Get, $"/api/v1/public/jobs/{slug}", null))
        {
            Assert.Equal(HttpStatusCode.OK, publicDetail.StatusCode);
            var (detail, _) = await ReadAsync(publicDetail);
            Assert.Equal("Published", detail.GetProperty("status").GetString());
            Assert.Equal($"Platform Engineer {suffix}", detail.GetProperty("title").GetString());
            Assert.Equal("Updated draft description", detail.GetProperty("description").GetString());
            Assert.Equal(masters.DesignationName, detail.GetProperty("designationName").GetString());
            Assert.Equal(masters.EmploymentTypeName, detail.GetProperty("employmentTypeName").GetString());
            Assert.Equal(masters.LocationName, detail.GetProperty("locationName").GetString());
            Assert.False(detail.TryGetProperty("departmentName", out _));
            Assert.Equal(2, detail.GetProperty("skills").GetArrayLength());
            foreach (var forbidden in new[]
                     {
                         "requisitionId", "jobNo", "salaryMin", "salaryMax", "recruiters", "createdBy",
                     })
            {
                Assert.False(detail.TryGetProperty(forbidden, out _), $"Public detail leaked {forbidden}");
            }
        }

        using (var list = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?locationId={masters.LocationId}&skillId={masters.SkillBId}&search={suffix}",
            null))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var (body, _) = await ReadAsync(list);
            Assert.Equal(1, body.GetProperty("totalRecords").GetInt32());
            var item = body.GetProperty("items")[0];
            Assert.Equal(jobId, item.GetProperty("jobId").GetInt64());
            Assert.Equal("Published", item.GetProperty("status").GetString());
            Assert.False(item.TryGetProperty("salaryMin", out _));
        }

        // Description edits after publication are audited separately.
        using var descriptionChangedResponse = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}",
            recruiter.Token, JobBody(masters, approved.RequisitionId, slug, $"Platform Engineer {suffix}",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId],
                skillIds: [masters.SkillAId, masters.SkillBId], description: "Revised public description"), etag3);
        Assert.Equal(HttpStatusCode.OK, descriptionChangedResponse.StatusCode);
        var (descriptionChanged, etag4) = await ReadAsync(descriptionChangedResponse);
        Assert.Equal("Published", descriptionChanged.GetProperty("status").GetString());
        Assert.Equal(publishedAt, descriptionChanged.GetProperty("publishedAtUtc").GetDateTime());
        var descriptionChangedEtag = etag4;

        using (var sameDescriptionResponse = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}",
            recruiter.Token, JobBody(masters, approved.RequisitionId, slug, $"Platform Engineer {suffix}",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId],
                skillIds: [masters.SkillAId, masters.SkillBId], description: "Revised public description"), etag4))
        {
            Assert.Equal(HttpStatusCode.OK, sameDescriptionResponse.StatusCode);
            var (_, nextEtag) = await ReadAsync(sameDescriptionResponse);
            etag4 = nextEtag;
        }

        using (var publicAfterEdit = await SendAsync(client, HttpMethod.Get, $"/api/v1/public/jobs/{slug}", null))
        {
            var (detail, _) = await ReadAsync(publicAfterEdit);
            Assert.Equal("Revised public description", detail.GetProperty("description").GetString());
        }

        // Hold requires a reason and hides the job from public queries.
        using (var holdWithoutReason = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/hold",
            recruiter.Token, new { }, etag4))
        {
            await AssertProblemAsync(holdWithoutReason, HttpStatusCode.BadRequest, "JOB_REASON_REQUIRED", "reason");
        }

        using (var holdTooLong = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/hold",
            recruiter.Token, new { reason = new string('h', 1001) }, etag4))
        {
            await AssertProblemAsync(holdTooLong, HttpStatusCode.BadRequest, "JOB_REASON_REQUIRED", "reason");
        }

        using var heldResponse = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/hold",
            recruiter.Token, new { reason = "Pending budget confirmation" }, etag4);
        Assert.Equal(HttpStatusCode.OK, heldResponse.StatusCode);
        var (held, etag5) = await ReadAsync(heldResponse);
        Assert.Equal("OnHold", held.GetProperty("status").GetString());
        Assert.True(held.GetProperty("actions").GetProperty("canResume").GetBoolean());
        Assert.False(held.GetProperty("actions").GetProperty("canHold").GetBoolean());

        using (var publicHeld = await SendAsync(client, HttpMethod.Get, $"/api/v1/public/jobs/{slug}", null))
        {
            await AssertProblemAsync(publicHeld, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var publicHeldList = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?search={Uri.EscapeDataString($"Platform Engineer {suffix}")}", null))
        {
            var (list, _) = await ReadAsync(publicHeldList);
            Assert.Equal(0, list.GetProperty("totalRecords").GetInt32());
        }

        using (var holdAgain = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/hold",
            recruiter.Token, new { reason = "Again" }, etag5))
        {
            await AssertProblemAsync(holdAgain, HttpStatusCode.Conflict, "INVALID_JOB_TRANSITION");
        }

        using (var publishWhileHeld = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/publish",
            recruiter.Token, etag: etag5))
        {
            await AssertProblemAsync(publishWhileHeld, HttpStatusCode.Conflict, "INVALID_JOB_TRANSITION");
        }

        using var resumedResponse = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/resume",
            recruiter.Token, etag: etag5);
        Assert.Equal(HttpStatusCode.OK, resumedResponse.StatusCode);
        var (resumed, etag6) = await ReadAsync(resumedResponse);
        Assert.Equal("Published", resumed.GetProperty("status").GetString());
        Assert.Equal(publishedAt, resumed.GetProperty("publishedAtUtc").GetDateTime());

        using (var publicResumed = await SendAsync(client, HttpMethod.Get, $"/api/v1/public/jobs/{slug}", null))
        {
            Assert.Equal(HttpStatusCode.OK, publicResumed.StatusCode);
        }

        using (var resumeWhilePublished = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/resume",
            recruiter.Token, etag: etag6))
        {
            await AssertProblemAsync(resumeWhilePublished, HttpStatusCode.Conflict, "INVALID_JOB_TRANSITION");
        }

        // Close requires a reason, makes the job terminal and leaves it out of public queries.
        using (var closeWithoutReason = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/close",
            recruiter.Token, new { }, etag6))
        {
            await AssertProblemAsync(closeWithoutReason, HttpStatusCode.BadRequest, "JOB_REASON_REQUIRED", "reason");
        }

        using var closedResponse = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/close",
            recruiter.Token, new { reason = "Deadline reached" }, etag6);
        Assert.Equal(HttpStatusCode.OK, closedResponse.StatusCode);
        var (closed, etag7) = await ReadAsync(closedResponse);
        Assert.Equal("Closed", closed.GetProperty("status").GetString());
        Assert.False(closed.GetProperty("actions").GetProperty("canEdit").GetBoolean());
        Assert.False(closed.GetProperty("actions").GetProperty("canCancel").GetBoolean());

        using (var publicClosed = await SendAsync(client, HttpMethod.Get, $"/api/v1/public/jobs/{slug}", null))
        {
            await AssertProblemAsync(publicClosed, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var editClosed = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobId}", recruiter.Token,
            JobBody(masters, approved.RequisitionId, slug, "Closed edit",
                allocatedVacancies: 2, recruiterIds: [recruiter.EmployeeId]), etag7))
        {
            await AssertProblemAsync(editClosed, HttpStatusCode.Conflict, "INVALID_JOB_TRANSITION");
        }

        foreach (var action in new[] { "publish", "resume", "close", "cancel" })
        {
            using var invalid = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/{action}",
                recruiter.Token, action is "publish" or "resume" ? null : new { reason = "Terminal" }, etag7);
            await AssertProblemAsync(invalid, HttpStatusCode.Conflict, "INVALID_JOB_TRANSITION");
        }

        // Cancel a second published job with a reason; cancelled jobs release their allocation.
        using var secondCreated = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiter.Token,
            JobBody(masters, approved.RequisitionId, $"second-job-{suffix}", "Second Job",
                allocatedVacancies: 1, recruiterIds: [recruiter.EmployeeId]));
        var (secondBody, secondEtag1) = await ReadAsync(secondCreated);
        var secondId = secondBody.GetProperty("jobId").GetInt64();
        using var secondPublished = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{secondId}/publish",
            recruiter.Token, etag: secondEtag1);
        var (_, secondEtag2) = await ReadAsync(secondPublished);
        using (var cancelWithoutReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{secondId}/cancel", recruiter.Token, new { }, secondEtag2))
        {
            await AssertProblemAsync(cancelWithoutReason, HttpStatusCode.BadRequest, "JOB_REASON_REQUIRED", "reason");
        }

        using var secondCancelled = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{secondId}/cancel",
            recruiter.Token, new { reason = "No longer hiring" }, secondEtag2);
        Assert.Equal(HttpStatusCode.OK, secondCancelled.StatusCode);
        var (cancelled, secondEtag3) = await ReadAsync(secondCancelled);
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        using (var cancelAgain = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{secondId}/cancel",
            recruiter.Token, new { reason = "Terminal" }, secondEtag3))
        {
            await AssertProblemAsync(cancelAgain, HttpStatusCode.Conflict, "INVALID_JOB_TRANSITION");
        }

        using (var thirdCreated = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiter.Token,
            JobBody(masters, approved.RequisitionId, $"third-job-{suffix}", "Third Job",
                allocatedVacancies: 1, recruiterIds: [recruiter.EmployeeId])))
        {
            Assert.Equal(HttpStatusCode.Created, thirdCreated.StatusCode);
        }

        using var scope = sql.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        var persisted = await database.JobOpenings.AsNoTracking().SingleAsync(item => item.JobId == jobId);
        Assert.Equal(JobStatuses.Closed, persisted.Status);
        Assert.NotNull(persisted.PublishedAtUtc);
        var auditActions = await database.AuditLogs.AsNoTracking()
            .Where(entry => entry.ObjectType == "JobOpening" && entry.ObjectId == jobId.ToString())
            .Select(entry => entry.Action).ToListAsync();
        Assert.Contains("JobCreated", auditActions);
        Assert.Contains("JobUpdated", auditActions);
        Assert.Contains("JobPublished", auditActions);
        Assert.Contains("JobHeld", auditActions);
        Assert.Contains("JobResumed", auditActions);
        Assert.Contains("JobClosed", auditActions);
        Assert.Equal(1, auditActions.Count(action => action == "JobDescriptionChanged"));
        Assert.True(await database.AuditLogs.AsNoTracking().AnyAsync(entry =>
            entry.ObjectType == "JobOpening" && entry.ObjectId == jobId.ToString()
            && entry.Action == "JobDescriptionChanged" && entry.ReasonCode == "DescriptionChanged"
            && entry.FromState == "Published" && entry.ToState == "Published"));
        Assert.True(await database.AuditLogs.AsNoTracking().AnyAsync(entry =>
            entry.ObjectType == "JobOpening" && entry.ObjectId == jobId.ToString()
            && entry.Action == "JobHeld" && entry.ReasonCode == "ReasonProvided"));

        var outbox = await database.OutboxMessages.AsNoTracking()
            .Where(message => message.EntityId == jobId.ToString())
            .ToListAsync();
        Assert.Contains(outbox, message => message.EventType == "JobPublished");
        Assert.Contains(outbox, message => message.EventType == "JobHeld");
        Assert.Contains(outbox, message => message.EventType == "JobResumed");
        Assert.Contains(outbox, message => message.EventType == "JobClosed");
        Assert.Equal(outbox.Count, outbox.Select(message => message.EventKey).Distinct().Count());
        Assert.All(outbox, message =>
        {
            Assert.DoesNotContain("Revised public description", message.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Pending budget confirmation", message.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Deadline reached", message.PayloadJson, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task TC13_unapproved_excess_and_invalid_publish_are_conflicts_and_public_excludes_invalid_jobs()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiterOne = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter One", AppRoles.Recruiter);
        var recruiterTwo = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId,
            "Recruiter Two", AppRoles.Recruiter);

        // Jobs cannot be created against draft or submitted requisitions.
        var draftRequisition = await CreateRequisitionAsync(client, manager, masters, manager.DepartmentId,
            vacancyCount: 2, reason: "Draft requisition");
        using (var onDraft = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token,
            JobBody(masters, draftRequisition.RequisitionId, $"draft-funding-{suffix}", "Draft funding",
                recruiterIds: [recruiterOne.EmployeeId])))
        {
            await AssertProblemAsync(onDraft, HttpStatusCode.Conflict, "JOB_REQUISITION_NOT_APPROVED");
        }

        using (var submitDraft = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{draftRequisition.RequisitionId}/submit", manager.Token, etag: draftRequisition.ETag))
        {
            Assert.Equal(HttpStatusCode.OK, submitDraft.StatusCode);
        }

        using (var onSubmitted = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token,
            JobBody(masters, draftRequisition.RequisitionId, $"submitted-funding-{suffix}", "Submitted funding",
                recruiterIds: [recruiterOne.EmployeeId])))
        {
            await AssertProblemAsync(onSubmitted, HttpStatusCode.Conflict, "JOB_REQUISITION_NOT_APPROVED");
        }

        // Allocation capacity is enforced on create and update under the requisition lock.
        var approved = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 3);
        var (jobA, jobAEtag) = await CreateJobAsync(client, recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"job-a-{suffix}", $"{suffix} Job A",
                allocatedVacancies: 2, recruiterIds: [recruiterOne.EmployeeId]));
        var jobAId = jobA.GetProperty("jobId").GetInt64();
        using (var excessCreate = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"job-b-excess-{suffix}", "Job B excess",
                allocatedVacancies: 2, recruiterIds: [recruiterOne.EmployeeId])))
        {
            await AssertProblemAsync(excessCreate, HttpStatusCode.Conflict, "JOB_ALLOCATION_EXCEEDED");
        }

        var (jobB, jobBEtag) = await CreateJobAsync(client, recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"job-b-{suffix}", $"{suffix} Job B",
                allocatedVacancies: 1, recruiterIds: [recruiterOne.EmployeeId]));
        var jobBId = jobB.GetProperty("jobId").GetInt64();
        using (var anotherExcess = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"job-c-excess-{suffix}", "Job C excess",
                allocatedVacancies: 1, recruiterIds: [recruiterOne.EmployeeId])))
        {
            await AssertProblemAsync(anotherExcess, HttpStatusCode.Conflict, "JOB_ALLOCATION_EXCEEDED");
        }

        using (var excessUpdate = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{jobAId}", recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"job-a-{suffix}", $"{suffix} Job A",
                allocatedVacancies: 3, recruiterIds: [recruiterOne.EmployeeId]), jobAEtag))
        {
            await AssertProblemAsync(excessUpdate, HttpStatusCode.Conflict, "JOB_ALLOCATION_EXCEEDED");
        }

        // Publish A, then cancel it: cancelled jobs release unused allocation.
        using var publishedA = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobAId}/publish",
            recruiterOne.Token, etag: jobAEtag);
        Assert.Equal(HttpStatusCode.OK, publishedA.StatusCode);
        var (_, publishedAEtag) = await ReadAsync(publishedA);
        using var cancelledA = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobAId}/cancel",
            recruiterOne.Token, new { reason = "Allocation moved to another role" }, publishedAEtag);
        Assert.Equal(HttpStatusCode.OK, cancelledA.StatusCode);
        var (jobC, _) = await CreateJobAsync(client, recruiterOne.Token,
            JobBody(masters, approved.RequisitionId, $"job-c-{suffix}", $"{suffix} Job C",
                allocatedVacancies: 2, recruiterIds: [recruiterOne.EmployeeId]));
        var jobCId = jobC.GetProperty("jobId").GetInt64();

        // Invalid publish/resume paths conflict: expired draft, held-then-expired resume, wrong transitions.
        var fundingTwo = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 3);
        var (expiredDraft, expiredDraftEtag) = await CreateJobAsync(client, recruiterOne.Token,
            JobBody(masters, fundingTwo.RequisitionId, $"expired-draft-{suffix}", $"{suffix} Expired Draft",
                allocatedVacancies: 1, deadlineUtc: DateTime.UtcNow.AddDays(-1),
                recruiterIds: [recruiterOne.EmployeeId]));
        var expiredDraftId = expiredDraft.GetProperty("jobId").GetInt64();
        using (var publishExpired = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{expiredDraftId}/publish", recruiterOne.Token, etag: expiredDraftEtag))
        {
            await AssertProblemAsync(publishExpired, HttpStatusCode.Conflict, "JOB_DEADLINE_EXPIRED");
        }

        var (heldJob, heldJobEtag) = await CreateJobAsync(client, recruiterOne.Token,
            JobBody(masters, fundingTwo.RequisitionId, $"held-expired-{suffix}", $"{suffix} Held Expired",
                allocatedVacancies: 1, deadlineUtc: DateTime.UtcNow.AddDays(10),
                recruiterIds: [recruiterOne.EmployeeId]));
        var heldJobId = heldJob.GetProperty("jobId").GetInt64();
        using (var publishHeld = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{heldJobId}/publish",
            recruiterOne.Token, etag: heldJobEtag))
        {
            Assert.Equal(HttpStatusCode.OK, publishHeld.StatusCode);
            var (_, publishedHeldEtag) = await ReadAsync(publishHeld);
            using var holdHeld = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{heldJobId}/hold",
                recruiterOne.Token, new { reason = "Paused" }, publishedHeldEtag);
            Assert.Equal(HttpStatusCode.OK, holdHeld.StatusCode);
            var (_, heldEtag) = await ReadAsync(holdHeld);
            using var publishWhileHeld = await SendAsync(client, HttpMethod.Post,
                $"/api/v1/jobs/{heldJobId}/publish", recruiterOne.Token, etag: heldEtag);
            await AssertProblemAsync(publishWhileHeld, HttpStatusCode.Conflict, "INVALID_JOB_TRANSITION");
            using var rescheduled = await SendAsync(client, HttpMethod.Put, $"/api/v1/jobs/{heldJobId}",
                recruiterOne.Token, JobBody(masters, fundingTwo.RequisitionId, $"held-expired-{suffix}",
                    $"{suffix} Held Expired", allocatedVacancies: 1, deadlineUtc: DateTime.UtcNow.AddDays(-1),
                    recruiterIds: [recruiterOne.EmployeeId]), heldEtag);
            Assert.Equal(HttpStatusCode.OK, rescheduled.StatusCode);
            var (_, expiredResumeEtag) = await ReadAsync(rescheduled);
            using var resumeExpired = await SendAsync(client, HttpMethod.Post,
                $"/api/v1/jobs/{heldJobId}/resume", recruiterOne.Token, etag: expiredResumeEtag);
            await AssertProblemAsync(resumeExpired, HttpStatusCode.Conflict, "JOB_DEADLINE_EXPIRED");
        }

        // Unassigned recruiter cannot publish.
        using (var unassignedPublish = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/jobs/{jobBId}/publish", recruiterTwo.Token, etag: jobBEtag))
        {
            await AssertProblemAsync(unassignedPublish, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        // Public portal excludes every non-accepting job in this scenario (draft, cancelled, expired, held).
        using (var publicList = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?locationId={masters.LocationId}&search={suffix}&pageSize=100", null))
        {
            Assert.Equal(HttpStatusCode.OK, publicList.StatusCode);
            var (list, _) = await ReadAsync(publicList);
            Assert.Equal(0, list.GetProperty("totalRecords").GetInt32());
            Assert.Equal(0, list.GetProperty("items").GetArrayLength());
        }

        foreach (var slug in new[]
                 {
                     $"job-a-{suffix}", $"job-b-{suffix}", $"job-c-{suffix}", $"expired-draft-{suffix}",
                     $"held-expired-{suffix}",
                 })
        {
            using var detail = await SendAsync(client, HttpMethod.Get, $"/api/v1/public/jobs/{slug}", null);
            await AssertProblemAsync(detail, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        // Cancelled and draft jobs are not publicly visible even after later allocation reuse.
        Assert.NotEqual(0, jobCId);
    }

    [Fact]
    public async Task TC14_public_search_filters_paging_and_hold_removal_are_deterministic()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Recruiter",
            AppRoles.Recruiter);
        var approved = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 25);

        var createdJobs = new List<(long JobId, string Slug, string Title)>();
        for (var index = 1; index <= 25; index++)
        {
            var title = index == 7
                ? $"{suffix} Senior Backend Engineer"
                : $"{suffix} Role {index:D2}";
            var slug = $"tc14-{suffix}-{index:D2}";
            var (job, etag) = await CreateJobAsync(client, recruiter.Token,
                JobBody(masters, approved.RequisitionId, slug, title, allocatedVacancies: 1,
                    skillIds: [index % 2 == 0 ? masters.SkillBId : masters.SkillAId],
                    recruiterIds: [recruiter.EmployeeId]));
            var jobId = job.GetProperty("jobId").GetInt64();
            using var publish = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/publish",
                recruiter.Token, etag: etag);
            Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
            createdJobs.Add((jobId, slug, title));
        }

        // Page through 25 results deterministically with a stable sort and secondary ID tiebreak.
        var pagedIds = new List<long>();
        var pagedTitles = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            using var response = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/public/jobs?locationId={masters.LocationId}&sort=title&direction=asc&page={page}&pageSize=10",
                null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var (body, _) = await ReadAsync(response);
            Assert.Equal(25, body.GetProperty("totalRecords").GetInt32());
            Assert.Equal(3, body.GetProperty("totalPages").GetInt32());
            Assert.Equal(page, body.GetProperty("page").GetInt32());
            Assert.Equal(10, body.GetProperty("pageSize").GetInt32());
            var items = body.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(page < 3 ? 10 : 5, items.Length);
            foreach (var item in items)
            {
                pagedIds.Add(item.GetProperty("jobId").GetInt64());
                pagedTitles.Add(item.GetProperty("title").GetString()!);
            }
        }

        Assert.Equal(25, pagedIds.Distinct().Count());
        Assert.Equal(createdJobs.Select(job => job.JobId).OrderBy(id => id), pagedIds.OrderBy(id => id));
        Assert.Equal(createdJobs.Select(job => job.Title).OrderBy(title => title, StringComparer.Ordinal),
            pagedTitles);

        // Repeating page 1 returns identical deterministic results.
        using (var repeat = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?locationId={masters.LocationId}&sort=title&direction=asc&page=1&pageSize=10",
            null))
        {
            var (body, _) = await ReadAsync(repeat);
            Assert.Equal(pagedIds.Take(10).ToArray(),
                body.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("jobId").GetInt64()).ToArray());
        }

        // Search by title, location and skill; filters combine with search.
        using (var titleSearch = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?search={Uri.EscapeDataString($"{suffix} Senior Backend")}", null))
        {
            var (body, _) = await ReadAsync(titleSearch);
            Assert.Equal(1, body.GetProperty("totalRecords").GetInt32());
            Assert.Equal($"{suffix} Senior Backend Engineer",
                body.GetProperty("items")[0].GetProperty("title").GetString());
        }

        using (var locationSearch = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?search={Uri.EscapeDataString(masters.LocationName)}&pageSize=100", null))
        {
            var (body, _) = await ReadAsync(locationSearch);
            Assert.Equal(25, body.GetProperty("totalRecords").GetInt32());
        }

        using (var skillSearch = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?search={Uri.EscapeDataString(masters.SkillAName)}&pageSize=100", null))
        {
            var (body, _) = await ReadAsync(skillSearch);
            Assert.Equal(13, body.GetProperty("totalRecords").GetInt32());
        }

        using (var skillFilter = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?locationId={masters.LocationId}&skillId={masters.SkillAId}&pageSize=100", null))
        {
            var (body, _) = await ReadAsync(skillFilter);
            Assert.Equal(13, body.GetProperty("totalRecords").GetInt32());
        }

        using (var workModeFilter = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?locationId={masters.LocationId}&workModeId={masters.WorkModeId}&pageSize=100",
            null))
        {
            var (body, _) = await ReadAsync(workModeFilter);
            Assert.Equal(25, body.GetProperty("totalRecords").GetInt32());
        }

        // Hold job 7: it disappears from the public list and detail while the remaining 24 stay deterministic.
        var heldJob = createdJobs[6];
        using (var detail = await SendAsync(client, HttpMethod.Get, $"/api/v1/jobs/{heldJob.JobId}", recruiter.Token))
        {
            var (_, etag) = await ReadAsync(detail);
            using var hold = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{heldJob.JobId}/hold",
                recruiter.Token, new { reason = "TC-14 hold check" }, etag);
            Assert.Equal(HttpStatusCode.OK, hold.StatusCode);
        }

        using (var afterHold = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?locationId={masters.LocationId}&sort=title&direction=asc&pageSize=100", null))
        {
            var (body, _) = await ReadAsync(afterHold);
            Assert.Equal(24, body.GetProperty("totalRecords").GetInt32());
            var ids = body.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("jobId").GetInt64()).ToArray();
            Assert.DoesNotContain(heldJob.JobId, ids);
            Assert.Equal(24, ids.Distinct().Count());
        }

        using (var heldDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs/{heldJob.Slug}", null))
        {
            await AssertProblemAsync(heldDetail, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var heldSearch = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?search={Uri.EscapeDataString($"{suffix} Senior Backend")}", null))
        {
            var (body, _) = await ReadAsync(heldSearch);
            Assert.Equal(0, body.GetProperty("totalRecords").GetInt32());
        }

        using (var filters = await SendAsync(client, HttpMethod.Get, "/api/v1/public/jobs/filters", null))
        {
            Assert.Equal(HttpStatusCode.OK, filters.StatusCode);
            var (body, _) = await ReadAsync(filters);
            Assert.Contains(body.GetProperty("locations").EnumerateArray(),
                item => item.GetProperty("id").GetInt64() == masters.LocationId);
            Assert.Contains(body.GetProperty("workModes").EnumerateArray(),
                item => item.GetProperty("id").GetInt64() == masters.WorkModeId);
            Assert.Contains(body.GetProperty("skills").EnumerateArray(),
                item => item.GetProperty("id").GetInt64() == masters.SkillAId);
        }
    }

    [Fact]
    public async Task TC08_unsafe_sort_and_filter_input_is_rejected_and_search_metacharacters_are_parameterized()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Recruiter",
            AppRoles.Recruiter);
        var approved = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 2);
        var (job, etag) = await CreateJobAsync(client, recruiter.Token,
            JobBody(masters, approved.RequisitionId, $"tc08-{suffix}", $"{suffix} Injection Safe",
                allocatedVacancies: 1, recruiterIds: [recruiter.EmployeeId]));
        var jobId = job.GetProperty("jobId").GetInt64();
        using (var publish = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{jobId}/publish",
            recruiter.Token, etag: etag))
        {
            Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        }

        // Public sort allowlist rejects injected field names and directions.
        using (var injectedSort = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?sort={Uri.EscapeDataString("title;DROP TABLE JobOpenings")}", null))
        {
            await AssertProblemAsync(injectedSort, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "sort");
        }

        using (var shortInjectedSort = await SendAsync(client, HttpMethod.Get,
            "/api/v1/public/jobs?sort=title--", null))
        {
            await AssertProblemAsync(shortInjectedSort, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "sort");
        }

        using (var invalidDirection = await SendAsync(client, HttpMethod.Get,
            "/api/v1/public/jobs?direction=side", null))
        {
            await AssertProblemAsync(invalidDirection, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "direction");
        }

        using (var injectedDirection = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?direction={Uri.EscapeDataString("asc;DELETE")}", null))
        {
            await AssertProblemAsync(injectedDirection, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        }

        // Internal list uses the same allowlists.
        using (var internalInjectedSort = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/jobs?sort={Uri.EscapeDataString("title;DROP TABLE JobOpenings")}", recruiter.Token))
        {
            await AssertProblemAsync(internalInjectedSort, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "sort");
        }

        using (var internalInjectedStatus = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/jobs?status={Uri.EscapeDataString("' OR 1=1--")}", recruiter.Token))
        {
            await AssertProblemAsync(internalInjectedStatus, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "status");
        }

        // SQL metacharacters in search strings are parameterized, not interpreted.
        foreach (var payload in new[] { "' OR 1=1 --", "%' OR '1'='1", "O'Brien" })
        {
            using var publicSearch = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/public/jobs?search={Uri.EscapeDataString(payload)}", null);
            Assert.Equal(HttpStatusCode.OK, publicSearch.StatusCode);
            var (body, _) = await ReadAsync(publicSearch);
            Assert.Equal(0, body.GetProperty("totalRecords").GetInt32());
            Assert.Equal(0, body.GetProperty("items").GetArrayLength());

            using var internalSearch = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/jobs?search={Uri.EscapeDataString(payload)}", recruiter.Token);
            Assert.Equal(HttpStatusCode.OK, internalSearch.StatusCode);
            var (internalBody, _) = await ReadAsync(internalSearch);
            Assert.Equal(0, internalBody.GetProperty("totalRecords").GetInt32());
        }

        using (var injectedSlug = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs/{Uri.EscapeDataString("' OR 1=1 --")}", null))
        {
            await AssertProblemAsync(injectedSlug, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        }

        using (var malformedFilter = await SendAsync(client, HttpMethod.Get,
            "/api/v1/public/jobs?locationId=not-a-number", null))
        {
            await AssertProblemAsync(malformedFilter, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        }

        // The database and published job remain intact after all injection attempts.
        using var sanity = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/public/jobs?locationId={masters.LocationId}&pageSize=100", null);
        Assert.Equal(HttpStatusCode.OK, sanity.StatusCode);
        var (sanityBody, _) = await ReadAsync(sanity);
        Assert.Equal(1, sanityBody.GetProperty("totalRecords").GetInt32());
        Assert.Equal(jobId, sanityBody.GetProperty("items")[0].GetProperty("jobId").GetInt64());

        using var scope = sql.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        Assert.Equal(1, await database.JobOpenings.CountAsync(item => item.JobId == jobId));
    }

    [Fact]
    public async Task Approved_requisition_cancel_is_blocked_by_active_jobs_and_allowed_after_close_or_cancel()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Recruiter",
            AppRoles.Recruiter);

        var first = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 2);
        var (firstJob, firstJobEtag) = await CreateJobAsync(client, recruiter.Token,
            JobBody(masters, first.RequisitionId, $"cancel-check-{suffix}", "Cancel Check",
                allocatedVacancies: 1, recruiterIds: [recruiter.EmployeeId]));
        var firstJobId = firstJob.GetProperty("jobId").GetInt64();
        using var firstRequisitionDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{first.RequisitionId}", hrHead.Token);
        var (_, firstRequisitionEtag) = await ReadAsync(firstRequisitionDetail);

        using (var blockedDraft = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{first.RequisitionId}/cancel", hrHead.Token,
            new { reason = "Headcount withdrawn" }, firstRequisitionEtag))
        {
            await AssertProblemAsync(blockedDraft, HttpStatusCode.Conflict, "REQUISITION_HAS_ACTIVE_JOBS");
        }

        using (var cancelJob = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{firstJobId}/cancel",
            recruiter.Token, new { reason = "No longer needed" }, firstJobEtag))
        {
            Assert.Equal(HttpStatusCode.OK, cancelJob.StatusCode);
        }

        using (var afterJobCancel = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{first.RequisitionId}/cancel", hrHead.Token,
            new { reason = "Headcount withdrawn" }, firstRequisitionEtag))
        {
            Assert.Equal(HttpStatusCode.OK, afterJobCancel.StatusCode);
            var (body, _) = await ReadAsync(afterJobCancel);
            Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        }

        var second = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 2);
        var (secondJob, secondJobEtag) = await CreateJobAsync(client, recruiter.Token,
            JobBody(masters, second.RequisitionId, $"close-check-{suffix}", "Close Check",
                allocatedVacancies: 1, recruiterIds: [recruiter.EmployeeId]));
        var secondJobId = secondJob.GetProperty("jobId").GetInt64();
        using var secondRequisitionDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{second.RequisitionId}", hrHead.Token);
        var (_, secondRequisitionEtag) = await ReadAsync(secondRequisitionDetail);
        using (var publish = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{secondJobId}/publish",
            recruiter.Token, etag: secondJobEtag))
        {
            Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
            var (_, publishedEtag) = await ReadAsync(publish);
            using var blockedPublished = await SendAsync(client, HttpMethod.Post,
                $"/api/v1/requisitions/{second.RequisitionId}/cancel", hrHead.Token,
                new { reason = "Headcount withdrawn" }, secondRequisitionEtag);
            await AssertProblemAsync(blockedPublished, HttpStatusCode.Conflict, "REQUISITION_HAS_ACTIVE_JOBS");
            using var close = await SendAsync(client, HttpMethod.Post, $"/api/v1/jobs/{secondJobId}/close",
                recruiter.Token, new { reason = "Closed after hiring" }, publishedEtag);
            Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        }

        using (var afterClose = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{second.RequisitionId}/cancel", hrHead.Token,
            new { reason = "Headcount withdrawn" }, secondRequisitionEtag))
        {
            Assert.Equal(HttpStatusCode.OK, afterClose.StatusCode);
        }
    }

    [Fact]
    public async Task Concurrent_job_creates_never_exceed_requisition_vacancy_capacity()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager",
            AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head",
            AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Recruiter",
            AppRoles.Recruiter);
        var approved = await CreateApprovedRequisitionAsync(client, manager, hrHead, masters, vacancyCount: 1);

        var firstTask = SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiter.Token,
            JobBody(masters, approved.RequisitionId, $"race-one-{suffix}", "Race One",
                allocatedVacancies: 1, recruiterIds: [recruiter.EmployeeId]));
        var secondTask = SendAsync(client, HttpMethod.Post, "/api/v1/jobs", recruiter.Token,
            JobBody(masters, approved.RequisitionId, $"race-two-{suffix}", "Race Two",
                allocatedVacancies: 1, recruiterIds: [recruiter.EmployeeId]));
        var responses = await Task.WhenAll(firstTask, secondTask);
        try
        {
            var created = responses.Where(response => response.StatusCode == HttpStatusCode.Created).ToArray();
            var conflicts = responses.Where(response => response.StatusCode == HttpStatusCode.Conflict).ToArray();
            Assert.Single(created);
            Assert.Single(conflicts);
            await AssertProblemAsync(conflicts[0], HttpStatusCode.Conflict, "JOB_ALLOCATION_EXCEEDED");

            using var scope = sql.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var allocated = await database.JobOpenings.AsNoTracking()
                .Where(job => job.RequisitionId == approved.RequisitionId && job.Status != JobStatuses.Cancelled)
                .SumAsync(job => job.AllocatedVacancies);
            Assert.Equal(1, allocated);
            Assert.Equal(1, await database.JobOpenings.CountAsync(job =>
                job.RequisitionId == approved.RequisitionId));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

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
        var inactiveLocation = new Location { Name = $"Closed Site {suffix}", IsActive = false };
        var workMode = new WorkMode { Code = $"HY{suffix}", Name = $"Hybrid {suffix}" };
        var inactiveWorkMode = new WorkMode { Code = $"XX{suffix}", Name = $"Retired {suffix}", IsActive = false };
        var skillA = new Skill { Name = $"C# {suffix}", NormalizedName = $"c# {suffix}" };
        var skillB = new Skill { Name = $"SQL {suffix}", NormalizedName = $"sql {suffix}" };
        var inactiveSkill = new Skill
        {
            Name = $"Legacy {suffix}", NormalizedName = $"legacy {suffix}", IsActive = false,
        };
        database.AddRange(it, sales, designation, employmentType, location, inactiveLocation, workMode,
            inactiveWorkMode, skillA, skillB, inactiveSkill);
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
            inactiveLocation.LocationId,
            workMode.WorkModeId,
            inactiveWorkMode.WorkModeId,
            skillA.SkillId,
            skillA.Name,
            skillB.SkillId,
            inactiveSkill.SkillId);
    }

    private async Task<Staff> CreateStaffAsync(HttpClient client, long departmentId, long designationId,
        string fullName, params string[] roles)
    {
        var email = $"job-{Guid.NewGuid():N}@example.test";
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

    private static object RequisitionBody(Masters masters, long departmentId, int vacancyCount, string reason) => new
    {
        departmentId,
        designationId = masters.DesignationId,
        employmentTypeId = masters.EmploymentTypeId,
        vacancyCount,
        minExperienceMonths = 24,
        maxExperienceMonths = 48,
        salaryMin = 600000m,
        salaryMax = 1000000m,
        currency = "INR",
        priority = "High",
        reason,
        expectedJoiningDate = new DateOnly(2027, 6, 1),
        skillIds = new[] { masters.SkillAId },
    };

    private async Task<(long RequisitionId, string ETag)> CreateRequisitionAsync(HttpClient client, Staff manager,
        Masters masters, long departmentId, int vacancyCount, string reason)
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", manager.Token,
            RequisitionBody(masters, departmentId, vacancyCount, reason));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var (body, etag) = await ReadAsync(response);
        return (body.GetProperty("requisitionId").GetInt64(), etag);
    }

    private async Task<(long RequisitionId, string RequestNo)> CreateApprovedRequisitionAsync(HttpClient client,
        Staff manager, Staff hrHead, Masters masters, int vacancyCount)
    {
        var created = await CreateRequisitionAsync(client, manager, masters, manager.DepartmentId, vacancyCount,
            $"Job funding {Guid.NewGuid():N}"[..40]);
        using var submitted = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{created.RequisitionId}/submit", manager.Token, etag: created.ETag);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var (_, submittedEtag) = await ReadAsync(submitted);
        using var approved = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{created.RequisitionId}/approve", hrHead.Token,
            new { comment = "Approved for job posting" }, submittedEtag);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var (approvedBody, _) = await ReadAsync(approved);
        return (created.RequisitionId, approvedBody.GetProperty("requestNo").GetString()!);
    }

    private static object JobBody(
        Masters masters,
        long requisitionId,
        string slug,
        string title,
        long[] recruiterIds,
        int allocatedVacancies = 1,
        DateTime? deadlineUtc = null,
        long[]? skillIds = null,
        long? locationId = null,
        long? workModeId = null,
        string? description = null) => new
    {
        requisitionId,
        title,
        slug,
        description = description ?? $"Description for {title}",
        locationId = locationId ?? masters.LocationId,
        workModeId = workModeId ?? masters.WorkModeId,
        allocatedVacancies,
        deadlineUtc = deadlineUtc ?? DateTime.UtcNow.AddDays(30),
        skillIds = skillIds ?? new[] { masters.SkillAId },
        recruiterIds,
    };

    private static async Task<(JsonElement Body, string ETag)> CreateJobAsync(HttpClient client, string token,
        object body)
    {
        using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/jobs", token, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync(response);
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
        long InactiveLocationId,
        long WorkModeId,
        long InactiveWorkModeId,
        long SkillAId,
        string SkillAName,
        long SkillBId,
        long InactiveSkillId);

    private sealed record Staff(Guid UserId, string Email, string Token, long EmployeeId, long DepartmentId);
}
