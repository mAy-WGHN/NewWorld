using System.Net.Http.Headers;
using Azure.Core;

namespace BcIntegration.Infrastructure.BusinessCentral;

/// <summary>Replaces the token of requests below the SOAP root by one of the SOAP credential. The credential caches its tokens itself.</summary>
internal sealed class BcSoapTokenHandler(TokenCredential credential, string scope, Uri? soapBaseUrl) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (soapBaseUrl is not null && request.RequestUri is { } uri && soapBaseUrl.IsBaseOf(uri))
        {
            var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), cancellationToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
