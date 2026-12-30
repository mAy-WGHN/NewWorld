using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shared.Testing;

namespace Services.Health.Tests;

/// <summary>
/// Every route of every service demands a signed-in caller, except the ones listed here on purpose. A new endpoint without authorization fails this
/// test; so does a listed one that no longer exists or is protected now.
/// </summary>
public sealed class EndpointProtectionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly string[] Always = ["* /health/live", "* /health/ready"];

    // Why each one is open: the audit log answers 404 to everybody without the privilege; sign-in, refresh, the keys and the Entra callback
    // come before there is a token; FAQ, the report form and its list of stores are public in the portal.
    private static readonly Dictionary<string, string[]> Open = new()
    {
        ["bcintegration"] = [],
        ["access"] =
        [
            "GET /.well-known/jwks.json", "GET /.well-known/openid-configuration", "GET /api/audit", "GET /api/auth/step-up/callback",
            "POST /api/auth/login", "POST /api/auth/refresh",
        ],
        ["notifications"] = ["GET /api/audit"],
        ["workforce"] = ["GET /api/audit"],
        ["portal"] = ["GET /api/audit", "GET /api/faqs", "GET /api/faqs/images/{id:guid}", "GET /api/locations", "POST /api/reports"],
    };

    public static TheoryData<string> Services => ["bcintegration", "access", "notifications", "workforce", "portal"];

    private static List<string> AnonymousRoutes<TMarker>(string connectionName, string connectionString) where TMarker : class
    {
        using var factory = new WebApplicationFactory<TMarker>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting($"ConnectionStrings:{connectionName}", connectionString);
        });
        return
        [
            .. factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null || e.Metadata.GetMetadata<IAuthorizeData>() is null && e.Metadata.GetMetadata<AuthorizationPolicy>() is null)
                .Select(e => $"{string.Join(",", e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])} {e.RoutePattern.RawText}")
                .Order(StringComparer.Ordinal),
        ];
    }

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Only_the_listed_routes_are_open(string service)
    {
        var connectionString = await postgres.CreateDatabaseAsync();

        var open = service switch
        {
            "bcintegration" => AnonymousRoutes<BcIntegration.Api.ApiMarker>(service, connectionString),
            "access" => AnonymousRoutes<Access.Api.ApiMarker>(service, connectionString),
            "notifications" => AnonymousRoutes<Notifications.Api.ApiMarker>(service, connectionString),
            "workforce" => AnonymousRoutes<Workforce.Api.ApiMarker>(service, connectionString),
            _ => AnonymousRoutes<Portal.Api.ApiMarker>(service, connectionString),
        };

        open.ShouldBe([.. Always.Concat(Open[service]).Order(StringComparer.Ordinal)], string.Join(Environment.NewLine, open));
    }
}
