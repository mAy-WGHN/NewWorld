namespace Portal.Core.StoreFolders;

/// <summary>What a link to the OneDrive/SharePoint folder of a store must look like. The portal only shows the link; who may open the folder is decided by the share setting there.</summary>
public static class StoreFolderRules
{
    public const int MaxUrlLength = 2000;

    /// <summary>The problem text, or <c>null</c> if the link is fine: an absolute <c>https</c> address without blanks and without a user name or password in it.</summary>
    public static string? UrlProblem(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return "Bitte den Freigabelink des Ordners eintragen.";
        }

        var text = url.Trim();
        if (text.Length > MaxUrlLength)
        {
            return $"Der Link ist zu lang (höchstens {MaxUrlLength} Zeichen).";
        }

        if (text.Any(char.IsWhiteSpace) || !Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0)
        {
            return "Bitte einen vollständigen Link angeben, der mit https:// beginnt.";
        }

        return uri.UserInfo.Length > 0 ? "Der Link darf keinen Benutzernamen oder kein Kennwort enthalten." : null;
    }
}
