namespace Portal.Api.Http;

/// <summary>The headers of every file the Portal hands out.</summary>
public static class DownloadHeaders
{
    /// <summary>Never interpreted by the browser as anything but the content type that is sent: no sniffing, no scripts, nothing loaded from it.</summary>
    public static void Harden(this HttpResponse response)
    {
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
    }

    /// <summary>A file that only certain people may see: in addition, neither the browser nor a proxy keeps it.</summary>
    public static void HardenPrivate(this HttpResponse response)
    {
        response.Harden();
        response.Headers.CacheControl = "private, no-store";
    }
}
