using System.Net.Http.Headers;
using Azure.Core;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>Replaces the token of requests below the given roots (SOAP, own root of the extension) by one of the SOAP credential. The credential caches its tokens itself.</summary>
internal sealed class BcSoapTokenHandler(TokenCredential credential, string scope, params Uri?[] roots) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is { } uri && roots.Any(root => root?.IsBaseOf(uri) == true))
        {
            var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), cancellationToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
