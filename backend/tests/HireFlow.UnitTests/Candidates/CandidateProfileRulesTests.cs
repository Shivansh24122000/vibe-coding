using HireFlow.Application.Candidates;
using HireFlow.Application.Common.Exceptions;

namespace HireFlow.UnitTests.Candidates;

public sealed class CandidateProfileRulesTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);

    private static CandidateProfileContent ValidContent() => new(
        "  Ada Candidate  ",
        " +91 1234567890 ",
        " Bengaluru ",
        " Software Engineer ",
        36,
        1200000.12345m,
        "inr",
        30,
        "https://portfolio.example.test/ada",
        "https://www.linkedin.com/in/ada",
        [new(" BSc ", " Example University ", 2020)],
        [new(" Example Ltd ", " Engineer ", new DateOnly(2021, 1, 1), new DateOnly(2024, 6, 30))],
        [5, 2, 5]);

    [Fact]
    public void Valid_profile_normalizes_text_currency_salary_and_sections()
    {
        var normalized = CandidateProfileRules.NormalizeAndValidate(ValidContent(), Today);

        Assert.Equal("Ada Candidate", normalized.FullName);
        Assert.Equal("+91 1234567890", normalized.Phone);
        Assert.Equal("Bengaluru", normalized.Location);
        Assert.Equal("Software Engineer", normalized.CurrentDesignation);
        Assert.Equal(1200000.1235m, normalized.ExpectedSalary);
        Assert.Equal("INR", normalized.Currency);
        Assert.Equal("BSc", Assert.Single(normalized.Education).Degree);
        Assert.Equal("Example University", normalized.Education[0].Institution);
        Assert.Equal("Example Ltd", Assert.Single(normalized.Experience).Company);
        Assert.Equal([2, 5], normalized.SkillIds);
    }

    [Fact]
    public void Invalid_fields_are_rejected_with_field_errors()
    {
        var invalid = new CandidateProfileContent(
            " ",
            new string('1', 41),
            new string('1', 151),
            new string('1', 151),
            721,
            -1,
            "IN",
            366,
            "not-a-url",
            "ftp://example.test",
            [new("", new string('1', 151), 1949)],
            [new("", "", new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 1))],
            [0, 1, 1]);

        var exception = Assert.Throws<ValidationAppException>(() =>
            CandidateProfileRules.NormalizeAndValidate(invalid, Today));

        Assert.Equal(CandidateProfileRules.ValidationCode, exception.Code);
        foreach (var field in new[]
                 {
                     "fullName", "phone", "location", "currentDesignation", "experienceMonths",
                     "expectedSalary", "noticeDays", "portfolioUrl", "linkedinUrl", "education",
                     "experience", "skillIds",
                 })
        {
            Assert.True(exception.Errors!.ContainsKey(field), $"Expected an error for {field}.");
        }
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(1000, null, true)]
    [InlineData(1000, "US", true)]
    [InlineData(null, "USD", true)]
    [InlineData(0, "usd", false)]
    public void Salary_currency_pair_is_validated_together(int? salary, string? currency, bool invalid)
    {
        var content = ValidContent() with { ExpectedSalary = (decimal?)salary, Currency = currency };

        if (invalid)
        {
            var exception = Assert.Throws<ValidationAppException>(() =>
                CandidateProfileRules.NormalizeAndValidate(content, Today));
            Assert.True(exception.Errors!.ContainsKey("currency"));
        }
        else
        {
            var normalized = CandidateProfileRules.NormalizeAndValidate(content, Today);
            Assert.Equal(currency?.ToUpperInvariant(), normalized.Currency);
        }
    }

    [Fact]
    public void Education_experience_and_skill_counts_and_dates_are_bounded()
    {
        var futureStart = new CandidateExperienceInput("Co", "Role", new DateOnly(2027, 1, 2), null);
        var futureEnd = new CandidateExperienceInput("Co", "Role", new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 2));
        var tooManyEducation = Enumerable.Range(0, 21)
            .Select(index => new CandidateEducationInput("Degree", "School", 2020 + index % 2)).ToArray();
        var tooManySkills = Enumerable.Range(1, 51).Select(index => (long)index).ToArray();
        var content = ValidContent() with
        {
            Education = tooManyEducation,
            Experience = [futureStart, futureEnd],
            SkillIds = tooManySkills,
        };

        var exception = Assert.Throws<ValidationAppException>(() =>
            CandidateProfileRules.NormalizeAndValidate(content, Today));

        Assert.True(exception.Errors!.ContainsKey("education"));
        Assert.True(exception.Errors.ContainsKey("experience"));
        Assert.True(exception.Errors.ContainsKey("skillIds"));
    }

    [Theory]
    [InlineData("resume.pdf", "resume.pdf")]
    [InlineData("../../evil/resume.pdf", "resume.pdf")]
    [InlineData("..\\..\\evil\\resume.pdf", "resume.pdf")]
    [InlineData("C:\\fakepath\\resume.pdf", "resume.pdf")]
    [InlineData("  bad<name>:?.pdf  ", "badname.pdf")]
    [InlineData("...", "resume.pdf")]
    [InlineData("", "resume.pdf")]
    [InlineData(null, "resume.pdf")]
    [InlineData("tab\there.pdf", "tabhere.pdf")]
    public void File_names_are_sanitized_without_path_or_control_characters(string? input, string expected)
    {
        Assert.Equal(expected, CandidateProfileRules.SanitizeFileName(input));
    }

    [Fact]
    public void Long_file_names_are_capped_and_keep_the_extension()
    {
        var sanitized = CandidateProfileRules.SanitizeFileName(new string('a', 300) + ".pdf");

        Assert.Equal(255, sanitized.Length);
        Assert.EndsWith(".pdf", sanitized);
    }

    [Fact]
    public void Pdf_signature_and_content_type_checks_are_strict()
    {
        Assert.True(CandidateProfileRules.HasPdfSignature("%PDF-1.7\n"u8));
        Assert.False(CandidateProfileRules.HasPdfSignature("MZ\u0090"u8));
        Assert.False(CandidateProfileRules.HasPdfSignature("%PDF"u8));
        Assert.True(CandidateProfileRules.IsPdfContentType("application/pdf"));
        Assert.True(CandidateProfileRules.IsPdfContentType(" Application/PDF; charset=binary "));
        Assert.False(CandidateProfileRules.IsPdfContentType("application/octet-stream"));
        Assert.False(CandidateProfileRules.IsPdfContentType(null));
    }
}
