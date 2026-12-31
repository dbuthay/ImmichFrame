
using ImmichFrame.Core.Models;
using Microsoft.Extensions.Logging;

public static class ImmichFrameExtensionMethods
{
    /// <summary>The text without line breaks, so a value from outside cannot forge log entries.</summary>
    public static string ForLog(this string? input)
        => (input ?? string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty);

    public static string SanitizeString(this string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        string removeChars = "'\"?&^$#@!()+-,:;<>’\'-_*/\\|`~{}[]";

        input = input.Trim();

        foreach (char c in removeChars)
        {
            input = input.Replace(c.ToString(), string.Empty);
        }

        input = input.Replace(Environment.NewLine, string.Empty);
        input = input.Replace("\r", string.Empty);
        input = input.Replace("\n", string.Empty);

        return input;
    }
}

