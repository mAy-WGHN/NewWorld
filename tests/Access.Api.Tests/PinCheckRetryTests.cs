using System.Net;
using Access.Core.Login;
using Access.Infrastructure.Login;
using Microsoft.Extensions.DependencyInjection;
using Shared.Authorization;
using Shared.Testing;

namespace Access.Api.Tests;

/// <summary>A wrong PIN counts in BC: the check through BC Integration is sent once and never repeated on its own.</summary>
public sealed class PinCheckRetryTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private sealed class Unavailable : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }

    [Fact]
    public async Task A_failed_pin_check_is_not_retried()
    {
        using var bc = new Unavailable();
        var key = ServiceKeys.Generate();
        await using var api = await AccessApi.StartAsync(
            postgres,
            configure: services => services.AddHttpClient(nameof(IBcLoginGateway)).ConfigurePrimaryHttpMessageHandler(() => bc),
            settings: new Dictionary<string, string> { ["ServiceAuth:Name"] = "access", ["ServiceAuth:PrivateKey"] = key.PrivateKey });
        using var scope = api.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IBcLoginGateway>();

        await Should.ThrowAsync<BcLoginUnavailableException>(() => gateway.VerifyAsync("10042", "4711", CancellationToken.None));

        bc.Calls.ShouldBe(1);
    }
}
