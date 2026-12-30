using HireFlow.Application.Common.Exceptions;
using HireFlow.Application.Requisitions;
using HireFlow.Domain.Requisitions;

namespace HireFlow.UnitTests.Requisitions;

public sealed class RequisitionRulesTests
{
    private static RequisitionContent ValidContent() => new(
        DepartmentId: 1,
        DesignationId: 2,
        EmploymentTypeId: 3,
        VacancyCount: 3,
        MinExperienceMonths: 24,
        MaxExperienceMonths: 48,
        SalaryMin: 600000,
        SalaryMax: 1000000,
        Currency: "inr",
        Priority: "High",
        Reason: "  Team expansion  ",
        ExpectedJoiningDate: new DateOnly(2027, 6, 1),
        SkillIds: [3, 1, 2]);

    [Fact]
    public void Valid_content_normalizes_currency_reason_and_skills()
    {
        var normalized = RequisitionRules.NormalizeAndValidate(ValidContent());

        Assert.Equal("INR", normalized.Currency);
        Assert.Equal("Team expansion", normalized.Reason);
        Assert.Equal([1, 2, 3], normalized.SkillIds);
        Assert.True(RequisitionRules.IsValidCurrency("USD"));
        Assert.False(RequisitionRules.IsValidCurrency("ZZZ"));
    }

    [Theory]
    [InlineData("vacancyCount")]
    [InlineData("maxExperienceMonths")]
    [InlineData("salaryMax")]
    [InlineData("currency")]
    [InlineData("priority")]
    [InlineData("reason")]
    [InlineData("skillIds")]
    public void Invalid_fields_are_rejected_with_field_errors(string field)
    {
        var content = field switch
        {
            "vacancyCount" => ValidContent() with { VacancyCount = 0 },
            "maxExperienceMonths" => ValidContent() with { MinExperienceMonths = 48, MaxExperienceMonths = 24 },
            "salaryMax" => ValidContent() with { SalaryMin = 1000000, SalaryMax = 600000 },
            "currency" => ValidContent() with { Currency = "ZZZ" },
            "priority" => ValidContent() with { Priority = "Whenever" },
            "reason" => ValidContent() with { Reason = "   " },
            "skillIds" => ValidContent() with { SkillIds = [1, 1] },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        var exception = Assert.Throws<ValidationAppException>(() =>
            RequisitionRules.NormalizeAndValidate(content));

        Assert.Equal("REQUISITION_INVALID", exception.Code);
        Assert.True(exception.Errors?.ContainsKey(field));
    }

    [Fact]
    public void Transition_reasons_are_required_and_bounded()
    {
        var required = Assert.Throws<ValidationAppException>(() => RequisitionRules.NormalizeReason(" "));
        Assert.Equal("REQUISITION_REASON_REQUIRED", required.Code);
        Assert.True(required.Errors?.ContainsKey("reason"));

        var tooLong = Assert.Throws<ValidationAppException>(() =>
            RequisitionRules.NormalizeReason(new string('a', RequisitionRules.MaxReasonLength + 1)));
        Assert.Equal("REQUISITION_REASON_REQUIRED", tooLong.Code);

        Assert.Null(RequisitionRules.NormalizeComment("  "));
        Assert.Equal("Looks good", RequisitionRules.NormalizeComment("  Looks good  "));
    }

    [Fact]
    public void Domain_state_machine_allows_only_br01_transitions()
    {
        var requisition = new HiringRequisition
        {
            RequestNo = "REQ-2027-0001",
            DepartmentId = 1,
            DesignationId = 2,
            EmploymentTypeId = 3,
            RequestedByEmployeeId = 4,
            VacancyCount = 3,
            MinExperienceMonths = 24,
            MaxExperienceMonths = 48,
            SalaryMin = 600000,
            SalaryMax = 1000000,
            Currency = "INR",
            Priority = "High",
            Reason = "Team expansion",
            ExpectedJoiningDate = new DateOnly(2027, 6, 1),
        };

        Assert.Equal(RequisitionStatuses.Draft, requisition.Status);
        Assert.True(requisition.IsEditable);

        requisition.Submit();
        Assert.Equal(RequisitionStatuses.Submitted, requisition.Status);
        Assert.False(requisition.IsEditable);
        Assert.Throws<RequisitionStateException>(() => requisition.Submit());
        Assert.Throws<RequisitionStateException>(() => requisition.Revise(1, 2, 3, 3, 24, 48, 600000, 1000000,
            "INR", "High", "Team expansion", new DateOnly(2027, 6, 1)));
        var approved = new HiringRequisition
        {
            RequestNo = "REQ-2027-0002",
            DepartmentId = 1,
            DesignationId = 2,
            EmploymentTypeId = 3,
            RequestedByEmployeeId = 4,
            VacancyCount = 1,
            MinExperienceMonths = 0,
            MaxExperienceMonths = 12,
            SalaryMin = 1,
            SalaryMax = 2,
            Currency = "USD",
            Priority = "Low",
            Reason = "Backfill",
            ExpectedJoiningDate = new DateOnly(2027, 7, 1),
        };
        approved.Submit();
        var approvalTime = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        approved.Approve(approvalTime);
        Assert.Equal(RequisitionStatuses.Approved, approved.Status);
        Assert.Equal(approvalTime, approved.ApprovedAtUtc);
        Assert.Throws<RequisitionStateException>(() => approved.Revise(1, 2, 3, 1, 0, 12, 1, 2, "USD",
            "Low", "Backfill", new DateOnly(2027, 7, 1)));
        Assert.Throws<RequisitionStateException>(() => approved.Return());
        Assert.Throws<RequisitionStateException>(() => approved.Reject());
        approved.Cancel();
        Assert.Equal(RequisitionStatuses.Cancelled, approved.Status);
        Assert.True(RequisitionStatuses.IsTerminal(approved.Status));
        Assert.Throws<RequisitionStateException>(() => approved.Cancel());

        var rejected = new HiringRequisition
        {
            RequestNo = "REQ-2027-0003",
            DepartmentId = 1,
            DesignationId = 2,
            EmploymentTypeId = 3,
            RequestedByEmployeeId = 4,
            VacancyCount = 1,
            MinExperienceMonths = 0,
            MaxExperienceMonths = 12,
            SalaryMin = 1,
            SalaryMax = 2,
            Currency = "USD",
            Priority = "Low",
            Reason = "Backfill",
            ExpectedJoiningDate = new DateOnly(2027, 7, 1),
        };
        rejected.Submit();
        rejected.Reject();
        Assert.Equal(RequisitionStatuses.Rejected, rejected.Status);
        Assert.True(RequisitionStatuses.IsTerminal(rejected.Status));
        Assert.Throws<RequisitionStateException>(() => rejected.Cancel());
        Assert.Throws<RequisitionStateException>(() => rejected.Submit());
    }
}
