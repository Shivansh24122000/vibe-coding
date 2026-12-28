using HireFlow.Application.Common.Exceptions;
using HireFlow.Domain.Common;
using HireFlow.Infrastructure.Persistence;

namespace HireFlow.ArchitectureTests;

/// <summary>
/// Enforces Architecture §1 (NFR-06): Domain depends on nothing; Application depends on Domain and
/// owns ports; Infrastructure implements ports and depends on Application + Domain; API is the
/// composition root depending on Application + Infrastructure.
/// </summary>
public sealed class LayerDependencyTests
{
    private static readonly ProjectInfo Domain = ProjectGraph.Load("src/HireFlow.Domain/HireFlow.Domain.csproj");
    private static readonly ProjectInfo Application = ProjectGraph.Load("src/HireFlow.Application/HireFlow.Application.csproj");
    private static readonly ProjectInfo Infrastructure = ProjectGraph.Load("src/HireFlow.Infrastructure/HireFlow.Infrastructure.csproj");
    private static readonly ProjectInfo Api = ProjectGraph.Load("src/HireFlow.API/HireFlow.API.csproj");
    private static readonly ProjectInfo UnitTests = ProjectGraph.Load("tests/HireFlow.UnitTests/HireFlow.UnitTests.csproj");
    private static readonly ProjectInfo IntegrationTests = ProjectGraph.Load("tests/HireFlow.IntegrationTests/HireFlow.IntegrationTests.csproj");
    private static readonly ProjectInfo ArchitectureTests = ProjectGraph.Load("tests/HireFlow.ArchitectureTests/HireFlow.ArchitectureTests.csproj");

    [Fact]
    public void Domain_has_no_project_or_package_references()
    {
        Assert.Empty(Domain.ProjectReferences);
        Assert.Empty(Domain.PackageReferences);
    }

    [Fact]
    public void Application_references_only_domain_and_no_external_packages()
    {
        Assert.Equal(["HireFlow.Domain"], Application.ProjectReferences.Order());
        Assert.Empty(Application.PackageReferences);
    }

    [Fact]
    public void Infrastructure_references_only_application_and_domain()
    {
        Assert.Equal(["HireFlow.Application", "HireFlow.Domain"], Infrastructure.ProjectReferences.Order());
        Assert.DoesNotContain("HireFlow.API", Infrastructure.ProjectReferences);
    }

    [Fact]
    public void Api_is_the_composition_root_referencing_application_and_infrastructure_only()
    {
        Assert.Equal(["HireFlow.Application", "HireFlow.Infrastructure"], Api.ProjectReferences.Order());
        Assert.DoesNotContain("HireFlow.Domain", Api.ProjectReferences);
    }

    [Fact]
    public void Test_projects_reference_the_expected_projects()
    {
        Assert.Equal(["HireFlow.Application", "HireFlow.Domain"], UnitTests.ProjectReferences.Order());
        Assert.Equal(["HireFlow.API"], IntegrationTests.ProjectReferences.Order());
        Assert.Equal(
            ["HireFlow.API", "HireFlow.Application", "HireFlow.Domain", "HireFlow.Infrastructure"],
            ArchitectureTests.ProjectReferences.Order());
    }

    [Fact]
    public void Domain_assembly_has_no_forbidden_dependencies_and_all_types_are_in_domain_namespace()
    {
        var assembly = typeof(AuditLog).Assembly;
        var forbidden = new[]
        {
            "HireFlow.Application", "HireFlow.Infrastructure", "HireFlow.API",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Microsoft.Data.SqlClient", "MediatR",
        };

        var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain(references, name => forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)));
        Assert.All(
            assembly.GetExportedTypes(),
            type => Assert.StartsWith("HireFlow.Domain", type.Namespace, StringComparison.Ordinal));
    }

    [Fact]
    public void Application_assembly_does_not_reference_infrastructure_api_or_framework_persistence()
    {
        var assembly = typeof(AppException).Assembly;
        var forbidden = new[]
        {
            "HireFlow.Infrastructure", "HireFlow.API",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Microsoft.Data.SqlClient",
        };

        var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain(references, name => forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)));
        Assert.All(
            assembly.GetExportedTypes(),
            type => Assert.StartsWith("HireFlow.Application", type.Namespace, StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_assembly_references_only_the_identity_store_from_aspnetcore()
    {
        var assembly = typeof(HireFlowDbContext).Assembly;
        var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty).ToArray();
        Assert.DoesNotContain(references, name => name.StartsWith("HireFlow.API", StringComparison.Ordinal));
        Assert.Contains("HireFlow.Application", references);
        Assert.Contains("HireFlow.Domain", references);
        Assert.Equal(["Microsoft.AspNetCore.Identity.EntityFrameworkCore"],
            references.Where(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)));
    }

    [Fact]
    public void Api_assembly_does_not_reference_domain_directly()
    {
        var assembly = typeof(Program).Assembly;
        var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty).ToArray();

        Assert.Contains("HireFlow.Application", references);
        Assert.Contains("HireFlow.Infrastructure", references);
        Assert.DoesNotContain("HireFlow.Domain", references);
    }
}
