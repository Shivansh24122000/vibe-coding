using System.Text.Json;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Jobs;
using HireFlow.Domain.Jobs;

namespace HireFlow.UnitTests.Jobs;

public sealed class JobRulesTests
{
    private static JobContent ValidContent() => new(
        RequisitionId: 10,
        Title: "  Senior Software Engineer  ",
        Slug: "  Senior-Software-Engineer  ",
        Description: "  Build and operate the hiring platform.  ",
        LocationId: 2,
        WorkModeId: 3,
        AllocatedVacancies: 2,
        DeadlineUtc: new DateTime(2027, 3, 31, 23, 59, 0, DateTimeKind.Unspecified),
        SkillIds: [3, 1, 2],
        RecruiterIds: [9, 7]);

    [Fact]
    public void Valid_content_normalizes_slug_text_deadline_and_ordered_lists()
    {
        var normalized = JobRules.NormalizeAndValidate(ValidContent());

        Assert.Equal("senior-software-engineer", normalized.Slug);
        Assert.Equal("Senior Software Engineer", normalized.Title);
        Assert.Equal("Build and operate the hiring platform.", normalized.Description);
        Assert.Equal(DateTimeKind.Utc, normalized.DeadlineUtc.Kind);
        Assert.Equal(new DateTime(2027, 3, 31, 23, 59, 0, DateTimeKind.Utc), normalized.DeadlineUtc);
        Assert.Equal([1, 2, 3], normalized.SkillIds);
        Assert.Equal([7, 9], normalized.RecruiterIds);
    }

    [Theory]
    [InlineData("requisitionId")]
    [InlineData("title")]
    [InlineData("slug")]
    [InlineData("description")]
    [InlineData("locationId")]
    [InlineData("workModeId")]
    [InlineData("allocatedVacancies")]
    [InlineData("deadlineUtc")]
    [InlineData("skillIds")]
    [InlineData("recruiterIds")]
    public void Invalid_fields_are_rejected_with_field_errors(string field)
    {
        var content = field switch
        {
            "requisitionId" => ValidContent() with { RequisitionId = 0 },
            "title" => ValidContent() with { Title = "   " },
            "slug" => ValidContent() with { Slug = "Bad Slug!" },
            "description" => ValidContent() with { Description = "   " },
            "locationId" => ValidContent() with { LocationId = 0 },
            "workModeId" => ValidContent() with { WorkModeId = 0 },
            "allocatedVacancies" => ValidContent() with { AllocatedVacancies = 0 },
            "deadlineUtc" => ValidContent() with { DeadlineUtc = default },
            "skillIds" => ValidContent() with { SkillIds = [1, 1] },
            "recruiterIds" => ValidContent() with { RecruiterIds = [] },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        var exception = Assert.Throws<ValidationAppException>(() =>
            JobRules.NormalizeAndValidate(content));

        Assert.Equal("JOB_INVALID", exception.Code);
        Assert.True(exception.Errors?.ContainsKey(field));
    }

    [Fact]
    public void Duplicate_slugs_and_too_long_text_are_rejected()
    {
        var badSlug = Assert.Throws<ValidationAppException>(() =>
            JobRules.NormalizeAndValidate(ValidContent() with { Slug = "double--hyphen" }));
        Assert.True(badSlug.Errors?.ContainsKey("slug"));

        var longTitle = Assert.Throws<ValidationAppException>(() =>
            JobRules.NormalizeAndValidate(ValidContent() with
            {
                Title = new string('a', JobRules.MaxTitleLength + 1),
            }));
        Assert.True(longTitle.Errors?.ContainsKey("title"));

        var duplicateSkills = Assert.Throws<ValidationAppException>(() =>
            JobRules.NormalizeAndValidate(ValidContent() with { SkillIds = [2, 2, 3] }));
        Assert.True(duplicateSkills.Errors?.ContainsKey("skillIds"));
    }

    [Fact]
    public void Transition_reasons_are_required_and_bounded()
    {
        var required = Assert.Throws<ValidationAppException>(() => JobRules.NormalizeReason("  "));
        Assert.Equal("JOB_REASON_REQUIRED", required.Code);
        Assert.True(required.Errors?.ContainsKey("reason"));

        var tooLong = Assert.Throws<ValidationAppException>(() =>
            JobRules.NormalizeReason(new string('r', JobRules.MaxReasonLength + 1)));
        Assert.Equal("JOB_REASON_REQUIRED", tooLong.Code);

        Assert.Equal("Headcount paused", JobRules.NormalizeReason("  Headcount paused  "));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("publishedAtUtc", "asc")]
    [InlineData("deadlineUtc", "desc")]
    [InlineData("title", "asc")]
    public void Public_sort_allowlist_accepts_known_fields_and_directions(string? sort, string? direction)
    {
        var exception = Record.Exception(() => JobRules.ValidatePublicSort(sort, direction));
        Assert.Null(exception);
    }

    [Theory]
    [InlineData("salaryMin", "asc")]
    [InlineData("title;DROP TABLE JobOpenings", "asc")]
    [InlineData("publishedAtUtc", "asc; DELETE FROM JobOpenings")]
    [InlineData("updatedAtUtc", "up")]
    public void Public_sort_allowlist_rejects_unknown_or_injected_values(string sort, string direction)
    {
        var exception = Assert.Throws<ValidationAppException>(() => JobRules.ValidatePublicSort(sort, direction));
        Assert.Equal("VALIDATION_FAILED", exception.Code);
        Assert.True(exception.Errors?.Keys.Any(key => key is "sort" or "direction"));
    }

    [Fact]
    public void Domain_state_machine_allows_only_br02_transitions()
    {
        var job = NewJob();
        Assert.Equal(JobStatuses.Draft, job.Status);
        Assert.True(job.IsEditable);
        Assert.Throws<JobStateException>(() => job.Hold());
        Assert.Throws<JobStateException>(() => job.Resume(Now()));
        Assert.Throws<JobStateException>(() => job.Close());

        var publishedAt = Now();
        job.Publish(publishedAt);
        Assert.Equal(JobStatuses.Published, job.Status);
        Assert.Equal(publishedAt, job.PublishedAtUtc);
        Assert.Throws<JobStateException>(() => job.Publish(Now()));
        Assert.Throws<JobStateException>(() => job.Resume(Now()));

        job.Hold();
        Assert.Equal(JobStatuses.OnHold, job.Status);
        Assert.Throws<JobStateException>(() => job.Hold());
        job.Resume(Now().AddMinutes(5));
        Assert.Equal(JobStatuses.Published, job.Status);
        Assert.Equal(publishedAt, job.PublishedAtUtc);

        job.Close();
        Assert.Equal(JobStatuses.Closed, job.Status);
        Assert.False(job.IsEditable);
        Assert.Throws<JobStateException>(() => job.Revise("Title", "title", "Description", 1, 1, 1, Now()));
        Assert.Throws<JobStateException>(() => job.Cancel());
        Assert.Throws<JobStateException>(() => job.Publish(Now()));
        Assert.Throws<JobStateException>(() => job.Hold());
        Assert.Throws<JobStateException>(() => job.Resume(Now()));
        Assert.Throws<JobStateException>(() => job.Close());
    }

    [Fact]
    public void Draft_and_active_jobs_can_be_cancelled_and_cancelled_is_terminal()
    {
        var draft = NewJob();
        draft.Cancel();
        Assert.Equal(JobStatuses.Cancelled, draft.Status);
        Assert.True(JobStatuses.IsTerminal(draft.Status));
        Assert.Throws<JobStateException>(() => draft.Publish(Now()));
        Assert.Throws<JobStateException>(() => draft.Cancel());

        var onHold = NewJob();
        onHold.Publish(Now());
        onHold.Hold();
        onHold.Cancel();
        Assert.Equal(JobStatuses.Cancelled, onHold.Status);
        Assert.Throws<JobStateException>(() => onHold.Resume(Now()));
    }

    [Fact]
    public void Requirements_snapshot_is_self_contained_deterministic_and_sorted()
    {
        var snapshot = JobRules.CreateRequirementsSnapshot(
            "Senior Engineer",
            "Build systems.",
            2,
            "Pune",
            3,
            "Hybrid",
            24,
            60,
            [
                new JobSkillSnapshotItem(9, "SQL", true),
                new JobSkillSnapshotItem(2, "C#", true),
            ]);

        Assert.Equal(snapshot, JobRules.CreateRequirementsSnapshot(
            "Senior Engineer",
            "Build systems.",
            2,
            "Pune",
            3,
            "Hybrid",
            24,
            60,
            [
                new JobSkillSnapshotItem(2, "C#", true),
                new JobSkillSnapshotItem(9, "SQL", true),
            ]));

        using var document = JsonDocument.Parse(snapshot);
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal("Senior Engineer", root.GetProperty("title").GetString());
        Assert.Equal(24, root.GetProperty("minExperienceMonths").GetInt32());
        Assert.Equal(60, root.GetProperty("maxExperienceMonths").GetInt32());
        var skills = root.GetProperty("skills").EnumerateArray().ToArray();
        Assert.Equal(2, skills.Length);
        Assert.Equal(2, skills[0].GetProperty("skillId").GetInt64());
        Assert.Equal("C#", skills[0].GetProperty("name").GetString());
        Assert.Equal(9, skills[1].GetProperty("skillId").GetInt64());
        Assert.True(skills[1].GetProperty("required").GetBoolean());
    }

    private static DateTime Now() => new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    private static JobOpening NewJob() => new()
    {
        RequisitionId = 10,
        JobNo = "JOB-2026-0001",
        Slug = "senior-engineer",
        Title = "Senior Engineer",
        Description = "Build systems.",
        LocationId = 2,
        WorkModeId = 3,
        AllocatedVacancies = 2,
        DeadlineUtc = Now().AddDays(30),
        Status = JobStatuses.Draft,
    };
}
