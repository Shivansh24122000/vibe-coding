using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HireFlow.Application.Authorization;
using HireFlow.Domain.Organization;
using HireFlow.Domain.Requisitions;
using HireFlow.Infrastructure.Identity;
using HireFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class RequisitionTests(SqlServerFixture sql)
{
    private const string DefaultPassword = "integration requisition passphrase";

    [Fact]
    public async Task Requisition_validation_and_self_approval_are_denied()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager", AppRoles.Manager);
        var salesManager = await CreateStaffAsync(client, masters.SalesDepartmentId, masters.DesignationId, "Sales Manager", AppRoles.Manager);
        var dualRole = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Manager",
            AppRoles.HrHead, AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head", AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Recruiter", AppRoles.Recruiter);

        // TC-11: invalid salary/count and other invalid fields are rejected with Problem Details (400).
        (object Body, string Field)[] invalidCases =
        [
            (Body(masters, manager.DepartmentId, vacancyCount: 0), "vacancyCount"),
            (Body(masters, manager.DepartmentId, salaryMin: 1000000m, salaryMax: 600000m), "salaryMax"),
            (Body(masters, manager.DepartmentId, salaryMin: -1m), "salaryMin"),
            (Body(masters, manager.DepartmentId, minExperienceMonths: 48, maxExperienceMonths: 24),
                "maxExperienceMonths"),
            (Body(masters, manager.DepartmentId, currency: "ZZZ"), "currency"),
            (Body(masters, manager.DepartmentId, priority: "Whenever"), "priority"),
            (Body(masters, manager.DepartmentId, reason: "   "), "reason"),
            (Body(masters, manager.DepartmentId, skillIds: []), "skillIds"),
            (Body(masters, manager.DepartmentId, skillIds: [masters.SkillAId, masters.SkillAId]), "skillIds"),
            (Body(masters, manager.DepartmentId, skillIds: [masters.InactiveSkillId]), "skillIds"),
        ];

        foreach (var (body, field) in invalidCases)
        {
            using var response = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", manager.Token, body);
            await AssertProblemAsync(response, HttpStatusCode.BadRequest, "REQUISITION_INVALID", field);
        }

        using (var createOtherDepartment = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions",
            salesManager.Token, Body(masters, manager.DepartmentId)))
        {
            await AssertProblemAsync(createOtherDepartment, HttpStatusCode.Forbidden, "REQUISITION_DEPARTMENT_SCOPE");
        }

        using (var createAsRecruiter = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions",
            recruiter.Token, Body(masters, manager.DepartmentId)))
        {
            await AssertProblemAsync(createAsRecruiter, HttpStatusCode.Forbidden, "FORBIDDEN");
        }

        using (var createAsHr = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions",
            hrHead.Token, Body(masters, manager.DepartmentId)))
        {
            await AssertProblemAsync(createAsHr, HttpStatusCode.Forbidden, "FORBIDDEN");
        }

        // A manager cannot approve their own request even if they also hold HR Head.
        using var created = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", dualRole.Token,
            Body(masters, dualRole.DepartmentId, reason: "Own request"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var (createdBody, createEtag) = await ReadAsync(created);
        var requisitionId = createdBody.GetProperty("requisitionId").GetInt64();
        Assert.Equal("Draft", createdBody.GetProperty("status").GetString());

        using var submitted = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/submit", dualRole.Token, etag: createEtag);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var (submittedBody, submittedEtag) = await ReadAsync(submitted);
        Assert.Equal("Submitted", submittedBody.GetProperty("status").GetString());

        using (var selfApprove = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/approve", dualRole.Token,
            new { comment = "Self approval attempt" }, submittedEtag))
        {
            await AssertProblemAsync(selfApprove, HttpStatusCode.Forbidden, "REQUISITION_SELF_APPROVAL");
        }

        using (var selfReturn = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/return", dualRole.Token,
            new { reason = "Self return attempt" }, submittedEtag))
        {
            await AssertProblemAsync(selfReturn, HttpStatusCode.Forbidden, "REQUISITION_SELF_APPROVAL");
        }

        using (var managerApprove = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/approve", manager.Token,
            new { comment = "Not an HR Head" }, submittedEtag))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerApprove.StatusCode);
        }

        // Self-approval attempts must not mutate status, history or the outbox.
        using (var historyResponse = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{requisitionId}/history", hrHead.Token))
        {
            Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);
            var (history, _) = await ReadAsync(historyResponse);
            Assert.Single(history.GetProperty("items").EnumerateArray());
            Assert.Equal("Submitted", history.GetProperty("items")[0].GetProperty("decision").GetString());
        }

        using var scope = sql.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        Assert.Equal("Submitted", (await database.HiringRequisitions.AsNoTracking()
            .SingleAsync(item => item.RequisitionId == requisitionId)).Status);
        Assert.False(await database.RequisitionApprovals.AsNoTracking()
            .AnyAsync(item => item.RequisitionId == requisitionId && item.Decision == RequisitionDecisions.Approved));
    }

    [Fact]
    public async Task Requisition_workflow_maintains_history_etags_and_approved_immutability()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var manager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager", AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head", AppRoles.HrHead);

        using var createdResponse = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", manager.Token,
            Body(masters, manager.DepartmentId));
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var (created, etag1) = await ReadAsync(createdResponse);
        Assert.False(string.IsNullOrWhiteSpace(createdResponse.Headers.ETag?.Tag));
        Assert.NotNull(createdResponse.Headers.Location);
        var requisitionId = created.GetProperty("requisitionId").GetInt64();
        var requestNo = created.GetProperty("requestNo").GetString()!;
        Assert.StartsWith("REQ-", requestNo, StringComparison.Ordinal);
        Assert.Equal("Draft", created.GetProperty("status").GetString());
        Assert.Equal(1, created.GetProperty("requestVersion").GetInt32());
        Assert.Equal(3, created.GetProperty("vacancyCount").GetInt32());
        Assert.Equal("INR", created.GetProperty("currency").GetString());
        Assert.True(created.GetProperty("actions").GetProperty("canEdit").GetBoolean());
        Assert.True(created.GetProperty("actions").GetProperty("canSubmit").GetBoolean());
        Assert.False(created.GetProperty("actions").GetProperty("canReview").GetBoolean());
        Assert.Equal(2, created.GetProperty("skills").GetArrayLength());
        Assert.True(DateTime.TryParse(created.GetProperty("createdAtUtc").GetString(), out _));

        // Request numbers are unique across drafts.
        using var secondDraftResponse = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", manager.Token,
            Body(masters, manager.DepartmentId, reason: "Second draft"));
        Assert.Equal(HttpStatusCode.Created, secondDraftResponse.StatusCode);
        var (secondDraft, _) = await ReadAsync(secondDraftResponse);
        Assert.NotEqual(requestNo, secondDraft.GetProperty("requestNo").GetString());

        // Update requires If-Match and a current version.
        using (var missingIfMatch = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{requisitionId}",
            manager.Token, Body(masters, manager.DepartmentId, vacancyCount: 4)))
        {
            await AssertProblemAsync(missingIfMatch, HttpStatusCode.PreconditionRequired, "PRECONDITION_REQUIRED");
        }

        using (var malformedIfMatch = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{requisitionId}",
            manager.Token, Body(masters, manager.DepartmentId, vacancyCount: 4), "\"not-an-etag\""))
        {
            await AssertProblemAsync(malformedIfMatch, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        using var updatedResponse = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{requisitionId}",
            manager.Token, Body(masters, manager.DepartmentId, vacancyCount: 4, salaryMax: 1200000m,
                reason: "Expanded team", skillIds: [masters.SkillAId]), etag1);
        Assert.Equal(HttpStatusCode.OK, updatedResponse.StatusCode);
        var (updated, etag2) = await ReadAsync(updatedResponse);
        Assert.NotEqual(etag1, etag2);
        Assert.Equal(4, updated.GetProperty("vacancyCount").GetInt32());
        Assert.Equal(1200000m, updated.GetProperty("salaryMax").GetDecimal());
        Assert.Equal(2, updated.GetProperty("requestVersion").GetInt32());
        Assert.Equal("Expanded team", updated.GetProperty("reason").GetString());
        Assert.Equal(1, updated.GetProperty("skills").GetArrayLength());

        using (var staleUpdate = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{requisitionId}",
            manager.Token, Body(masters, manager.DepartmentId, vacancyCount: 5), etag1))
        {
            await AssertProblemAsync(staleUpdate, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        // Submit requires the current ETag.
        using (var missingSubmitIfMatch = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/submit", manager.Token))
        {
            await AssertProblemAsync(missingSubmitIfMatch, HttpStatusCode.PreconditionRequired, "PRECONDITION_REQUIRED");
        }

        using (var staleSubmit = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/submit", manager.Token, etag: etag1))
        {
            await AssertProblemAsync(staleSubmit, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        using var submittedResponse = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/submit", manager.Token, etag: etag2);
        Assert.Equal(HttpStatusCode.OK, submittedResponse.StatusCode);
        var (submitted, etag3) = await ReadAsync(submittedResponse);
        Assert.NotEqual(etag2, etag3);
        Assert.Equal("Submitted", submitted.GetProperty("status").GetString());
        Assert.NotNull(submitted.GetProperty("submittedAtUtc").GetString());
        Assert.False(submitted.GetProperty("actions").GetProperty("canEdit").GetBoolean());
        Assert.False(submitted.GetProperty("actions").GetProperty("canSubmit").GetBoolean());

        using (var historyAfterSubmit = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{requisitionId}/history", manager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, historyAfterSubmit.StatusCode);
            var (history, _) = await ReadAsync(historyAfterSubmit);
            var items = history.GetProperty("items").EnumerateArray().ToArray();
            Assert.Single(items);
            Assert.Equal("Submitted", items[0].GetProperty("decision").GetString());
            Assert.Equal(manager.UserId, items[0].GetProperty("actorUserId").GetGuid());
            Assert.Equal("IT Manager", items[0].GetProperty("actorName").GetString());
            Assert.True(DateTime.TryParse(items[0].GetProperty("actedAtUtc").GetString(), out _));
        }

        // Return requires a reason and records it in history.
        using (var returnWithoutReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/return", hrHead.Token, new { }, etag3))
        {
            await AssertProblemAsync(returnWithoutReason, HttpStatusCode.BadRequest, "REQUISITION_REASON_REQUIRED",
                "reason");
        }

        using var returnedResponse = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/return", hrHead.Token,
            new { reason = "Clarify the salary band" }, etag3);
        Assert.Equal(HttpStatusCode.OK, returnedResponse.StatusCode);
        var (returned, etag4) = await ReadAsync(returnedResponse);
        Assert.Equal("Returned", returned.GetProperty("status").GetString());

        // Returned is editable again by the owner manager.
        using var revisedResponse = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{requisitionId}",
            manager.Token, Body(masters, manager.DepartmentId, vacancyCount: 5, salaryMax: 1500000m,
                reason: "Clarified band"), etag4);
        Assert.Equal(HttpStatusCode.OK, revisedResponse.StatusCode);
        var (revised, etag5) = await ReadAsync(revisedResponse);
        Assert.Equal(3, revised.GetProperty("requestVersion").GetInt32());
        Assert.Equal("Returned", revised.GetProperty("status").GetString());

        using var resubmittedResponse = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/submit", manager.Token, etag: etag5);
        Assert.Equal(HttpStatusCode.OK, resubmittedResponse.StatusCode);
        var (_, etag6) = await ReadAsync(resubmittedResponse);

        using (var approveStale = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/approve", hrHead.Token, new { comment = "Stale" }, etag5))
        {
            await AssertProblemAsync(approveStale, HttpStatusCode.PreconditionFailed, "PRECONDITION_FAILED");
        }

        using var approvedResponse = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/approve", hrHead.Token, new { comment = "Approved for hiring" }, etag6);
        Assert.Equal(HttpStatusCode.OK, approvedResponse.StatusCode);
        var (approved, etag7) = await ReadAsync(approvedResponse);
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        var approvedAt = approved.GetProperty("approvedAtUtc").GetDateTime();
        Assert.Equal("Clarified band", approved.GetProperty("reason").GetString());

        using (var approvedHistory = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{requisitionId}/history", manager.Token))
        {
            var (history, _) = await ReadAsync(approvedHistory);
            var items = history.GetProperty("items").EnumerateArray().ToArray();
            Assert.Equal(["Submitted", "Returned", "Submitted", "Approved"],
                items.Select(item => item.GetProperty("decision").GetString() ?? string.Empty).ToArray());
            Assert.Equal("Clarify the salary band", items[1].GetProperty("reason").GetString());
            Assert.Equal("Approved for hiring", items[3].GetProperty("reason").GetString());
            Assert.Equal(hrHead.UserId, items[3].GetProperty("actorUserId").GetGuid());
            Assert.Equal(approvedAt, items[3].GetProperty("actedAtUtc").GetDateTime());
        }

        // TC-12: approved records are immutable in MVP.
        using (var editApproved = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{requisitionId}",
            manager.Token, Body(masters, manager.DepartmentId, vacancyCount: 99), etag7))
        {
            await AssertProblemAsync(editApproved, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        using (var resubmitApproved = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/submit", manager.Token, etag: etag7))
        {
            await AssertProblemAsync(resubmitApproved, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        using (var returnApproved = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/return", hrHead.Token, new { reason = "Too late" }, etag7))
        {
            await AssertProblemAsync(returnApproved, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        using (var rejectApproved = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/reject", hrHead.Token, new { reason = "Too late" }, etag7))
        {
            await AssertProblemAsync(rejectApproved, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        // HR Head can cancel an approved requisition with a reason per BR-01; cancelled is terminal.
        using (var cancelApprovedWithoutReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/cancel", hrHead.Token, new { }, etag7))
        {
            await AssertProblemAsync(cancelApprovedWithoutReason, HttpStatusCode.BadRequest,
                "REQUISITION_REASON_REQUIRED", "reason");
        }

        using var cancelledApproved = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/cancel", hrHead.Token,
            new { reason = "Headcount withdrawn" }, etag7);
        Assert.Equal(HttpStatusCode.OK, cancelledApproved.StatusCode);
        var (cancelled, etag8) = await ReadAsync(cancelledApproved);
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());

        using (var editCancelled = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{requisitionId}",
            manager.Token, Body(masters, manager.DepartmentId), etag8))
        {
            await AssertProblemAsync(editCancelled, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        using (var cancelAgain = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{requisitionId}/cancel", hrHead.Token,
            new { reason = "Again" }, etag8))
        {
            await AssertProblemAsync(cancelAgain, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        // Reject flow and draft cancellation are terminal too.
        using var rejectTargetResponse = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions",
            manager.Token, Body(masters, manager.DepartmentId, reason: "Reject target"));
        var (rejectTarget, rejectEtag1) = await ReadAsync(rejectTargetResponse);
        var rejectId = rejectTarget.GetProperty("requisitionId").GetInt64();
        using var rejectSubmitted = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{rejectId}/submit", manager.Token, etag: rejectEtag1);
        var (_, rejectEtag2) = await ReadAsync(rejectSubmitted);

        using (var rejectWithoutReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{rejectId}/reject", hrHead.Token, new { }, rejectEtag2))
        {
            await AssertProblemAsync(rejectWithoutReason, HttpStatusCode.BadRequest, "REQUISITION_REASON_REQUIRED",
                "reason");
        }

        using var rejectedResponse = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{rejectId}/reject", hrHead.Token, new { reason = "No budget" }, rejectEtag2);
        Assert.Equal(HttpStatusCode.OK, rejectedResponse.StatusCode);
        var (rejected, rejectEtag3) = await ReadAsync(rejectedResponse);
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());

        using (var cancelRejected = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{rejectId}/cancel", hrHead.Token, new { reason = "Terminal" }, rejectEtag3))
        {
            await AssertProblemAsync(cancelRejected, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        using (var submitRejected = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{rejectId}/submit", manager.Token, etag: rejectEtag3))
        {
            await AssertProblemAsync(submitRejected, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        using var draftToCancelResponse = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions",
            manager.Token, Body(masters, manager.DepartmentId, reason: "Draft cancel target"));
        var (draftToCancel, draftEtag1) = await ReadAsync(draftToCancelResponse);
        var draftId = draftToCancel.GetProperty("requisitionId").GetInt64();
        using (var cancelDraftWithoutReason = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{draftId}/cancel", manager.Token, new { }, draftEtag1))
        {
            await AssertProblemAsync(cancelDraftWithoutReason, HttpStatusCode.BadRequest,
                "REQUISITION_REASON_REQUIRED", "reason");
        }

        using var cancelledDraft = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{draftId}/cancel", manager.Token, new { reason = "No longer needed" }, draftEtag1);
        Assert.Equal(HttpStatusCode.OK, cancelledDraft.StatusCode);
        var (cancelledDraftBody, draftEtag2) = await ReadAsync(cancelledDraft);
        Assert.Equal("Cancelled", cancelledDraftBody.GetProperty("status").GetString());
        using (var submitCancelledDraft = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{draftId}/submit", manager.Token, etag: draftEtag2))
        {
            await AssertProblemAsync(submitCancelledDraft, HttpStatusCode.Conflict, "INVALID_REQUISITION_TRANSITION");
        }

        // Audit, history and outbox rows were written in the same transactions.
        using var scope = sql.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<HireFlowDbContext>();
        var persisted = await database.HiringRequisitions.AsNoTracking()
            .SingleAsync(item => item.RequisitionId == requisitionId);
        Assert.Equal("Cancelled", persisted.Status);
        Assert.Equal(5, persisted.VacancyCount);
        Assert.NotNull(persisted.ApprovedAtUtc);
        Assert.Equal(5, await database.RequisitionApprovals.CountAsync(item => item.RequisitionId == requisitionId));
        Assert.True(await database.RequisitionApprovals.AsNoTracking().AnyAsync(item =>
            item.RequisitionId == requisitionId && item.Decision == RequisitionDecisions.Approved
            && item.Reason == "Approved for hiring"));
        var actions = await database.AuditLogs.AsNoTracking()
            .Where(entry => entry.ObjectType == "HiringRequisition" && entry.ObjectId == requisitionId.ToString())
            .Select(entry => entry.Action).ToListAsync();
        Assert.Contains("RequisitionCreated", actions);
        Assert.Contains("RequisitionUpdated", actions);
        Assert.Contains("RequisitionSubmitted", actions);
        Assert.Contains("RequisitionReturned", actions);
        Assert.Contains("RequisitionApproved", actions);
        Assert.Contains("RequisitionCancelled", actions);
        var outbox = await database.OutboxMessages.AsNoTracking()
            .Where(message => message.EntityId == requisitionId.ToString())
            .ToListAsync();
        Assert.Contains(outbox, message => message.EventType == "RequisitionSubmitted");
        Assert.Contains(outbox, message => message.EventType == "RequisitionReturned");
        Assert.Contains(outbox, message => message.EventType == "RequisitionApproved");
        Assert.Contains(outbox, message => message.EventType == "RequisitionCancelled");
        Assert.All(outbox, message =>
        {
            Assert.DoesNotContain("600000", message.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Clarified band", message.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Approved for hiring", message.PayloadJson, StringComparison.Ordinal);
        });

        // An inactive master blocks submission rather than silently allowing stale references.
        using var staleSkillDraft = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions",
            manager.Token, Body(masters, manager.DepartmentId, reason: "Stale skill draft",
                skillIds: [masters.SkillBId]));
        var (staleDraftBody, staleDraftEtag) = await ReadAsync(staleSkillDraft);
        var staleDraftId = staleDraftBody.GetProperty("requisitionId").GetInt64();
        using (var scope2 = sql.CreateScope())
        {
            var db = scope2.ServiceProvider.GetRequiredService<HireFlowDbContext>();
            var skill = await db.Set<Skill>().SingleAsync(item => item.SkillId == masters.SkillBId);
            skill.IsActive = false;
            await db.SaveChangesAsync();
        }

        using (var submitStaleDraft = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{staleDraftId}/submit", manager.Token, etag: staleDraftEtag))
        {
            await AssertProblemAsync(submitStaleDraft, HttpStatusCode.BadRequest, "REQUISITION_INVALID", "skillIds");
        }
    }

    [Fact]
    public async Task Requisition_scope_conceals_other_departments_and_limits_manager_mutations()
    {
        using var client = sql.Factory.CreateClient();
        var masters = await CreateMastersAsync();
        var itManager = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager", AppRoles.Manager);
        var itManager2 = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "IT Manager Two", AppRoles.Manager);
        var salesManager = await CreateStaffAsync(client, masters.SalesDepartmentId, masters.DesignationId, "Sales Manager", AppRoles.Manager);
        var hrHead = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "HR Head", AppRoles.HrHead);
        var recruiter = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Recruiter", AppRoles.Recruiter);

        using var itCreated = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", itManager.Token,
            Body(masters, masters.ItDepartmentId, reason: "IT expansion"));
        Assert.Equal(HttpStatusCode.Created, itCreated.StatusCode);
        var (itBody, itEtag) = await ReadAsync(itCreated);
        var itId = itBody.GetProperty("requisitionId").GetInt64();

        using var salesCreated = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions", salesManager.Token,
            Body(masters, masters.SalesDepartmentId, reason: "Sales expansion"));
        Assert.Equal(HttpStatusCode.Created, salesCreated.StatusCode);
        var (salesBody, _) = await ReadAsync(salesCreated);
        var salesId = salesBody.GetProperty("requisitionId").GetInt64();

        // TC-05 (requisition part): M2 from Sales is denied/concealed on the IT request.
        using (var otherDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{itId}", salesManager.Token))
        {
            await AssertProblemAsync(otherDetail, HttpStatusCode.NotFound, "REQUISITION_NOT_FOUND");
        }

        using (var otherHistory = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{itId}/history", salesManager.Token))
        {
            await AssertProblemAsync(otherHistory, HttpStatusCode.NotFound, "REQUISITION_NOT_FOUND");
        }

        using (var otherUpdate = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{itId}",
            salesManager.Token, Body(masters, masters.ItDepartmentId), itEtag))
        {
            await AssertProblemAsync(otherUpdate, HttpStatusCode.NotFound, "REQUISITION_NOT_FOUND");
        }

        using (var otherSubmit = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{itId}/submit", salesManager.Token, etag: itEtag))
        {
            await AssertProblemAsync(otherSubmit, HttpStatusCode.NotFound, "REQUISITION_NOT_FOUND");
        }

        using (var otherCancel = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{itId}/cancel", salesManager.Token, new { reason = "Cross department" }, itEtag))
        {
            await AssertProblemAsync(otherCancel, HttpStatusCode.NotFound, "REQUISITION_NOT_FOUND");
        }

        using (var otherCreate = await SendAsync(client, HttpMethod.Post, "/api/v1/requisitions",
            salesManager.Token, Body(masters, masters.ItDepartmentId)))
        {
            await AssertProblemAsync(otherCreate, HttpStatusCode.Forbidden, "REQUISITION_DEPARTMENT_SCOPE");
        }

        using (var salesList = await SendAsync(client, HttpMethod.Get,
            "/api/v1/requisitions?pageSize=100", salesManager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, salesList.StatusCode);
            var (list, _) = await ReadAsync(salesList);
            var ids = list.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("requisitionId").GetInt64()).ToArray();
            Assert.Contains(salesId, ids);
            Assert.DoesNotContain(itId, ids);
            Assert.Equal(ids.Length, list.GetProperty("totalRecords").GetInt32());
        }

        using (var scopedFilter = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions?departmentId={masters.ItDepartmentId}&pageSize=100", salesManager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, scopedFilter.StatusCode);
            var (list, _) = await ReadAsync(scopedFilter);
            Assert.Equal(0, list.GetProperty("totalRecords").GetInt32());
            Assert.Equal(0, list.GetProperty("items").GetArrayLength());
        }

        using (var itList = await SendAsync(client, HttpMethod.Get,
            "/api/v1/requisitions?pageSize=100", itManager.Token))
        {
            Assert.Equal(HttpStatusCode.OK, itList.StatusCode);
            var (list, _) = await ReadAsync(itList);
            var ids = list.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("requisitionId").GetInt64()).ToArray();
            Assert.Contains(itId, ids);
            Assert.DoesNotContain(salesId, ids);
        }

        // HR Head and Recruiter can read requisitions across departments.
        foreach (var reader in new[] { hrHead, recruiter })
        {
            using var detail = await SendAsync(client, HttpMethod.Get, $"/api/v1/requisitions/{itId}", reader.Token);
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            using var history = await SendAsync(client, HttpMethod.Get,
                $"/api/v1/requisitions/{itId}/history", reader.Token);
            Assert.Equal(HttpStatusCode.OK, history.StatusCode);
            using var list = await SendAsync(client, HttpMethod.Get,
                "/api/v1/requisitions?pageSize=100", reader.Token);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var (listBody, _) = await ReadAsync(list);
            var ids = listBody.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("requisitionId").GetInt64()).ToArray();
            Assert.Contains(itId, ids);
            Assert.Contains(salesId, ids);
        }

        // A different manager in the same department can read but not mutate another manager's request.
        using (var sameDepartmentDetail = await SendAsync(client, HttpMethod.Get,
            $"/api/v1/requisitions/{itId}", itManager2.Token))
        {
            Assert.Equal(HttpStatusCode.OK, sameDepartmentDetail.StatusCode);
        }

        using (var nonOwnerUpdate = await SendAsync(client, HttpMethod.Put, $"/api/v1/requisitions/{itId}",
            itManager2.Token, Body(masters, masters.ItDepartmentId), itEtag))
        {
            await AssertProblemAsync(nonOwnerUpdate, HttpStatusCode.Forbidden, "REQUISITION_OWNER_REQUIRED");
        }

        using (var nonOwnerSubmit = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{itId}/submit", itManager2.Token, etag: itEtag))
        {
            await AssertProblemAsync(nonOwnerSubmit, HttpStatusCode.Forbidden, "REQUISITION_OWNER_REQUIRED");
        }

        using (var nonOwnerCancel = await SendAsync(client, HttpMethod.Post,
            $"/api/v1/requisitions/{itId}/cancel", itManager2.Token,
            new { reason = "Not mine" }, itEtag))
        {
            await AssertProblemAsync(nonOwnerCancel, HttpStatusCode.Forbidden, "REQUISITION_CANCEL_FORBIDDEN");
        }

        // Query allowlists reject invalid sort/filter input.
        using (var badSort = await SendAsync(client, HttpMethod.Get,
            "/api/v1/requisitions?sort=salaryMin", hrHead.Token))
        {
            await AssertProblemAsync(badSort, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "sort");
        }

        using (var badStatus = await SendAsync(client, HttpMethod.Get,
            "/api/v1/requisitions?status=Pending", hrHead.Token))
        {
            await AssertProblemAsync(badStatus, HttpStatusCode.BadRequest, "VALIDATION_FAILED", "status");
        }

        using (var tooLargePage = await SendAsync(client, HttpMethod.Get,
            "/api/v1/requisitions?pageSize=101", hrHead.Token))
        {
            Assert.Equal(HttpStatusCode.BadRequest, tooLargePage.StatusCode);
        }

        // Admin has no implicit requisition access.
        var admin = await CreateStaffAsync(client, masters.ItDepartmentId, masters.DesignationId, "Admin", AppRoles.Admin);
        using (var adminList = await SendAsync(client, HttpMethod.Get, "/api/v1/requisitions", admin.Token))
        {
            Assert.Equal(HttpStatusCode.Forbidden, adminList.StatusCode);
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
        var skillA = new Skill { Name = $"C# {suffix}", NormalizedName = $"c# {suffix}" };
        var skillB = new Skill { Name = $"SQL {suffix}", NormalizedName = $"sql {suffix}" };
        var inactiveSkill = new Skill
        {
            Name = $"Legacy {suffix}", NormalizedName = $"legacy {suffix}", IsActive = false,
        };
        database.AddRange(it, sales, designation, employmentType, skillA, skillB, inactiveSkill);
        await database.SaveChangesAsync();
        return new Masters(it.DepartmentId, sales.DepartmentId, designation.DesignationId,
            employmentType.EmploymentTypeId, skillA.SkillId, skillB.SkillId, inactiveSkill.SkillId);
    }

    private async Task<Staff> CreateStaffAsync(HttpClient client, long departmentId, long designationId,
        string fullName, params string[] roles)
    {
        var email = $"requisition-{Guid.NewGuid():N}@example.test";
        Guid userId;
        using (var scope = sql.CreateScope())
        {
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
            userId = user.Id;
            var employeeId = profile.EmployeeId;
            using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = DefaultPassword });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            var token = loginBody.RootElement.GetProperty("accessToken").GetString()!;
            return new Staff(userId, email, token, employeeId, departmentId);
        }
    }

    private static object Body(Masters masters, long departmentId, long[]? skillIds = null,
        int vacancyCount = 3, int minExperienceMonths = 24, int maxExperienceMonths = 48,
        decimal salaryMin = 600000m, decimal salaryMax = 1000000m, string currency = "INR",
        string priority = "High", string reason = "Team expansion", DateOnly? expectedJoiningDate = null) => new
    {
        departmentId,
        designationId = masters.DesignationId,
        employmentTypeId = masters.EmploymentTypeId,
        vacancyCount,
        minExperienceMonths,
        maxExperienceMonths,
        salaryMin,
        salaryMax,
        currency,
        priority,
        reason,
        expectedJoiningDate = expectedJoiningDate ?? new DateOnly(2027, 6, 1),
        skillIds = skillIds ?? [masters.SkillAId, masters.SkillBId],
    };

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

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status,
        string code, string? field = null)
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

    private sealed record Masters(long ItDepartmentId, long SalesDepartmentId, long DesignationId,
        long EmploymentTypeId, long SkillAId, long SkillBId, long InactiveSkillId);

    private sealed record Staff(Guid UserId, string Email, string Token, long EmployeeId, long DepartmentId);
}
