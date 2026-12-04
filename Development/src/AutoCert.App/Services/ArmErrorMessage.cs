using System.Text.Json;

using Azure;

namespace AutoCert.App.Services;

/// <summary>
/// Turns a failed Azure Resource Manager call into one sentence the Settings page can show.
/// Without it a rejected write came back as a bare HTTP 500 and the reason was only in the logs.
/// </summary>
internal static class ArmErrorMessage
{
    public static string Describe(RequestFailedException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return Describe(exception.Status, exception.GetRawResponse()?.Content?.ToString(), exception.Message);
    }

    /// <summary>Split out from the overload above so it can be tested without building an Azure response.</summary>
    internal static string Describe(int status, string? rawContent, string fallbackMessage)
    {
        var reason = ReadReason(rawContent) ?? FirstLine(fallbackMessage);

        var hint = status switch
        {
            401 or 403 => " The app's managed identity needs the Website Contributor role on the Function App.",
            409 or 429 => " Azure is busy with another change. Wait a minute and try again.",
            _ => string.Empty
        };

        return $"Azure rejected the change (HTTP {status}): {reason}{hint}";
    }

    // App Service answers {"Code":"BadRequest","Message":"…"}; most other ARM resource providers
    // answer {"error":{"code":"…","message":"…"}}. Anything else falls back to the exception text.
    private static string? ReadReason(string? rawContent)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(rawContent);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (TryGetString(root, "Message") is { } message)
            {
                return message;
            }

            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                return TryGetString(error, "message") ?? TryGetString(error, "Message");
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string? TryGetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', 2)[0].Trim();

        return line.Length > 0 ? line : "Service request failed.";
    }
}
