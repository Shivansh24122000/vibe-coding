using System.Text.Json;
using HireFlow.Application.Applications;
using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Jobs;
using HireFlow.Domain.Applications;

namespace HireFlow.UnitTests.Applications;

public sealed class ApplicationRulesTests
{
    private static JobApplication NewApplication() => new()
    {
        JobId = 10,
        CandidateId = 20,
        ResumeDocumentId = 30,
        ApplicationNo = "APP-2027-0001",
        ProfileSnapshotJson = "{}",
        JobRequirementsSnapshotJson = "{}",
        AppliedAtUtc = new DateTime(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc),
    };

    [Theory]
    [InlineData(ApplicationStatuses.Applied, "Submitted")]
    [InlineData(ApplicationStatuses.Screening, "Under review")]
    [InlineData(ApplicationStatuses.Shortlisted, "Shortlisted")]
    [InlineData(ApplicationStatuses.Interviewing, "Interview")]
    [InlineData(ApplicationStatuses.Selected, "Under consideration")]
    [InlineData(ApplicationStatuses.Offered, "Offer available")]
    [InlineData(ApplicationStatuses.OfferAccepted, "Offer accepted")]
    [InlineData(ApplicationStatuses.Joined, "Joined")]
    [InlineData(ApplicationStatuses.NotJoined, "Not joined")]
    [InlineData(ApplicationStatuses.Rejected, "Not proceeding")]
    [InlineData(ApplicationStatuses.Withdrawn, "Withdrawn")]
    public void Candidate_visible_status_mapping_matches_BR03(string internalStatus, string expected)
    {
        Assert.Equal(expected, ApplicationStatuses.ToCandidateStatus(internalStatus));
    }

    [Fact]
    public void Unknown_status_is_rejected_by_candidate_mapping()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ApplicationStatuses.ToCandidateStatus("MadeUp"));
    }

    [Theory]
    [InlineData(ApplicationStatuses.Applied, true)]
    [InlineData(ApplicationStatuses.Screening, true)]
    [InlineData(ApplicationStatuses.Shortlisted, true)]
    [InlineData(ApplicationStatuses.Interviewing, true)]
    [InlineData(ApplicationStatuses.Selected, true)]
    [InlineData(ApplicationStatuses.Offered, true)]
    [InlineData(ApplicationStatuses.OfferAccepted, false)]
    [InlineData(ApplicationStatuses.Joined, false)]
    [InlineData(ApplicationStatuses.NotJoined, false)]
    [InlineData(ApplicationStatuses.Rejected, false)]
    [InlineData(ApplicationStatuses.Withdrawn, false)]
    public void Withdraw_is_only_allowed_before_offer_acceptance(string status, bool expected)
    {
        Assert.Equal(expected, ApplicationStatuses.CanWithdraw(status));
    }

    [Theory]
    [InlineData(ApplicationStatuses.Rejected, true)]
    [InlineData(ApplicationStatuses.Withdrawn, true)]
    [InlineData(ApplicationStatuses.Joined, true)]
    [InlineData(ApplicationStatuses.NotJoined, true)]
    [InlineData(ApplicationStatuses.Applied, false)]
    [InlineData(ApplicationStatuses.OfferAccepted, false)]
    public void Terminal_states_match_BR03(string status, bool expected)
    {
        Assert.Equal(expected, ApplicationStatuses.IsTerminal(status));
    }

    [Theory]
    [InlineData(ApplicationStatuses.Applied, true)]
    [InlineData(ApplicationStatuses.Selected, true)]
    [InlineData(ApplicationStatuses.OfferAccepted, true)]
    [InlineData(ApplicationStatuses.Joined, true)]
    [InlineData(ApplicationStatuses.Rejected, false)]
    [InlineData(ApplicationStatuses.Withdrawn, false)]
    [InlineData(ApplicationStatuses.NotJoined, false)]
    public void Live_commitment_excludes_rejected_withdrawn_and_no_show(string status, bool expected)
    {
        Assert.Equal(expected, ApplicationStatuses.IsLiveCommitment(status));
    }

    [Fact]
    public void Screening_shortlist_selection_and_joining_follow_BR03_order()
    {
        var application = NewApplication();
        var selectedAt = new DateTime(2027, 2, 1, 9, 30, 0, DateTimeKind.Utc);

        application.StartScreening();
        Assert.Equal(ApplicationStatuses.Screening, application.Status);
        application.Shortlist();
        Assert.Equal(ApplicationStatuses.Shortlisted, application.Status);
        application.StartInterviewing();
        Assert.Equal(ApplicationStatuses.Interviewing, application.Status);
        application.Select(selectedAt);
        Assert.Equal(ApplicationStatuses.Selected, application.Status);
        Assert.Equal(selectedAt, application.SelectedAtUtc);
        application.MarkOffered();
        application.AcceptOffer();
        Assert.Equal(ApplicationStatuses.OfferAccepted, application.Status);
        application.ConfirmJoining(new DateOnly(2027, 3, 1), selectedAt);
        Assert.Equal(ApplicationStatuses.Joined, application.Status);
        Assert.Equal(new DateOnly(2027, 3, 1), application.ActualJoiningDate);
        Assert.Equal(selectedAt, application.JoinedAtUtc);
        Assert.True(ApplicationStatuses.IsTerminal(application.Status));
    }

    [Fact]
    public void Out_of_order_transitions_raise_domain_state_exceptions()
    {
        var application = NewApplication();
        Assert.Throws<ApplicationStateException>(() => application.Shortlist());
        Assert.Throws<ApplicationStateException>(() => application.Select(DateTime.UtcNow));
        Assert.Throws<ApplicationStateException>(() => application.MarkOffered());
        Assert.Throws<ApplicationStateException>(() => application.AcceptOffer());
        Assert.Throws<ApplicationStateException>(() => application.ConfirmJoining(DateOnly.FromDateTime(DateTime.UtcNow),
            DateTime.UtcNow));
    }

    [Fact]
    public void Rejecting_selected_application_requires_explicit_selection_reversal()
    {
        var application = NewApplication();
        application.StartScreening();
        application.Shortlist();
        application.StartInterviewing();
        application.Select(DateTime.UtcNow);

        Assert.Throws<ApplicationStateException>(() => application.Reject());

        application.Reject(reversingSelection: true);
        Assert.Equal(ApplicationStatuses.Rejected, application.Status);
        Assert.True(ApplicationStatuses.IsTerminal(application.Status));
        Assert.Throws<ApplicationStateException>(() => application.Withdraw());
        Assert.Throws<ApplicationStateException>(() => application.StartScreening());
    }

    [Fact]
    public void Accepted_offer_blocks_withdrawal_and_no_show_is_terminal()
    {
        var application = NewApplication();
        application.StartScreening();
        application.Shortlist();
        application.StartInterviewing();
        application.Select(DateTime.UtcNow);
        application.MarkOffered();
        application.AcceptOffer();

        Assert.Throws<ApplicationStateException>(() => application.Withdraw());

        application.MarkNoShow();
        Assert.Equal(ApplicationStatuses.NotJoined, application.Status);
        Assert.Throws<ApplicationStateException>(() => application.Withdraw());
    }

    [Fact]
    public void Declined_offer_returns_selected_and_can_be_withdrawn()
    {
        var application = NewApplication();
        application.StartScreening();
        application.Shortlist();
        application.StartInterviewing();
        application.Select(DateTime.UtcNow);
        application.MarkOffered();

        application.ReturnToSelectedAfterOffer();
        Assert.Equal(ApplicationStatuses.Selected, application.Status);
        application.Withdraw();
        Assert.Equal(ApplicationStatuses.Withdrawn, application.Status);
    }

    [Fact]
    public void Apply_command_defaults_source_and_normalizes_known_values()
    {
        var defaulted = ApplicationRules.NormalizeApply(new ApplyCommand(55, null));
        Assert.Equal(ApplicationSources.CareerPortal, defaulted.Source);
        Assert.Equal(55, defaulted.ResumeDocumentId);

        var referral = ApplicationRules.NormalizeApply(new ApplyCommand(55, "  Referral "));
        Assert.Equal(ApplicationSources.Referral, referral.Source);
    }

    [Theory]
    [InlineData(0, null, "resumeDocumentId", "APPLICATION_INVALID")]
    [InlineData(55, "WalkIn", "source", "APPLICATION_INVALID")]
    public void Invalid_apply_fields_are_rejected(long resumeDocumentId, string? source, string field, string code)
    {
        var exception = Assert.Throws<ValidationAppException>(() =>
            ApplicationRules.NormalizeApply(new ApplyCommand(resumeDocumentId, source)));

        Assert.Equal(code, exception.Code);
        Assert.True(exception.Errors?.ContainsKey(field));
    }

    [Fact]
    public void Reasons_and_notes_are_trimmed_bounded_and_required_where_needed()
    {
        Assert.Null(ApplicationRules.NormalizeOptionalReason("   "));
        Assert.Equal("Strong fit", ApplicationRules.NormalizeOptionalReason("  Strong fit  "));
        Assert.Equal("Not a fit", ApplicationRules.NormalizeRequiredReason("  Not a fit "));

        var missing = Assert.Throws<ValidationAppException>(() =>
            ApplicationRules.NormalizeRequiredReason("  "));
        Assert.Equal("APPLICATION_REASON_REQUIRED", missing.Code);
        Assert.True(missing.Errors?.ContainsKey("reason"));

        var tooLong = Assert.Throws<ValidationAppException>(() =>
            ApplicationRules.NormalizeOptionalReason(new string('x', ApplicationRules.MaxReasonLength + 1)));
        Assert.Equal("APPLICATION_INVALID", tooLong.Code);

        var control = Assert.Throws<ValidationAppException>(() =>
            ApplicationRules.NormalizeNoteBody("bad\u0001note"));
        Assert.Equal("APPLICATION_NOTE_INVALID", control.Code);

        var emptyNote = Assert.Throws<ValidationAppException>(() => ApplicationRules.NormalizeNoteBody("  "));
        Assert.Equal("APPLICATION_NOTE_INVALID", emptyNote.Code);
        Assert.Equal("Good communication", ApplicationRules.NormalizeNoteBody("  Good communication  "));
    }

    [Fact]
    public void Profile_and_job_requirement_snapshots_round_trip_without_salary_data()
    {
        var snapshot = new ApplicationProfileSnapshot(
            Version: 1,
            FullName: "Synthetic Candidate",
            Phone: "+91-0000000000",
            Location: "Pune",
            CurrentDesignation: "Engineer",
            ExperienceMonths: 36,
            NoticeDays: 30,
            PortfolioUrl: "https://example.invalid/portfolio",
            LinkedInUrl: "https://example.invalid/linkedin",
            Education: [new ApplicationEducationSnapshot("B.Tech", "Synthetic Institute", 2022)],
            Experience:
            [
                new ApplicationExperienceSnapshot("Synthetic Corp", "Engineer",
                    new DateOnly(2022, 7, 1), null),
            ],
            Skills: [new ApplicationSkillSnapshot(4, "C#")]);

        var profileJson = ApplicationRules.CreateProfileSnapshot(snapshot);
        var restoredProfile = ApplicationRules.DeserializeProfileSnapshot(profileJson);
        Assert.Equal(snapshot.Version, restoredProfile.Version);
        Assert.Equal(snapshot.FullName, restoredProfile.FullName);
        Assert.Equal(snapshot.ExperienceMonths, restoredProfile.ExperienceMonths);
        Assert.Equal(snapshot.NoticeDays, restoredProfile.NoticeDays);
        Assert.Equal(snapshot.Education, restoredProfile.Education);
        Assert.Equal(snapshot.Experience, restoredProfile.Experience);
        Assert.Equal(snapshot.Skills, restoredProfile.Skills);
        Assert.Equal(profileJson, ApplicationRules.CreateProfileSnapshot(restoredProfile));
        Assert.DoesNotContain("ExpectedSalary", profileJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Currency", profileJson, StringComparison.OrdinalIgnoreCase);

        var requirementsJson = JobRules.CreateRequirementsSnapshot(
            "Engineer", "Build things.", 1, "Pune", 2, "Hybrid", 12, 60,
            [new JobSkillSnapshotItem(4, "C#", true)]);
        var requirements = ApplicationRules.DeserializeJobRequirementsSnapshot(requirementsJson);
        Assert.Equal(1, requirements.Version);
        Assert.Equal("Engineer", requirements.Title);
        Assert.Equal("Pune", requirements.LocationName);
        Assert.Equal("Hybrid", requirements.WorkModeName);
        Assert.Equal(12, requirements.MinExperienceMonths);
        Assert.Equal(60, requirements.MaxExperienceMonths);
        Assert.Single(requirements.Skills);
        Assert.True(requirements.Skills[0].Required);
    }

    [Fact]
    public void List_sort_and_direction_are_allowlisted()
    {
        ApplicationRules.ValidateListSort("status", "asc");
        ApplicationRules.ValidateListSort(null, null);
        ApplicationRules.ValidateCandidateSort("applicationNo", "desc");

        var badSort = Assert.Throws<ValidationAppException>(() => ApplicationRules.ValidateListSort("candidateName", "asc"));
        Assert.True(badSort.Errors?.ContainsKey("sort"));

        var badDirection = Assert.Throws<ValidationAppException>(() =>
            ApplicationRules.ValidateCandidateSort("applicationNo", "sideways"));
        Assert.True(badDirection.Errors?.ContainsKey("direction"));

        var badCandidateSort = Assert.Throws<ValidationAppException>(() =>
            ApplicationRules.ValidateCandidateSort("updatedAtUtc", "asc"));
        Assert.True(badCandidateSort.Errors?.ContainsKey("sort"));
    }

    [Fact]
    public void Snapshot_json_options_use_camel_case()
    {
        var json = ApplicationRules.CreateProfileSnapshot(new ApplicationProfileSnapshot(
            1, "Name", null, null, null, 0, null, null, null, [], [], []));
        using var document = JsonDocument.Parse(json);
        Assert.True(document.RootElement.TryGetProperty("fullName", out _));
        Assert.True(document.RootElement.TryGetProperty("experienceMonths", out _));
    }
}
