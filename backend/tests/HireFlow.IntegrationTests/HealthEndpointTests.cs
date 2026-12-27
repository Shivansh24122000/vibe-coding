using System.Net;

namespace HireFlow.IntegrationTests;

[Collection(SqlServerCollection.Name)]
public sealed class HealthEndpointTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Live_and_ready_return_ok_when_database_is_available()
    {
        var client = fixture.Factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        var readyBody = await ready.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Healthy\"", readyBody);
        Assert.Contains("\"database\":\"Healthy\"", readyBody);
        Assert.True(ready.Headers.Contains("X-Trace-Id"));
    }

    [Fact]
    public async Task Ready_fails_while_live_stays_healthy_when_database_is_unreachable()
    {
        const string unavailableConnection =
            "Server=127.0.0.1,1;Database=HireFlow_Unavailable;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1;Pooling=False";

        await using var factory = new HireFlowWebApplicationFactory(unavailableConnection);
        var client = factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);

        var readyBody = await ready.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Unhealthy\"", readyBody);
        Assert.DoesNotContain("Exception", readyBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", readyBody, StringComparison.OrdinalIgnoreCase);
    }
}
