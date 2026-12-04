using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

/// <summary>Which saved notification target the Settings page's "Send test" button should exercise.</summary>
public class NotificationTestRequest
{
    /// <summary><c>webhook</c>, <c>serviceDesk</c> or <c>email</c>.</summary>
    [JsonPropertyName("channel")]
    public string Channel { get; set; } = string.Empty;

    /// <summary>Id of the webhook target / service desk target / e-mail recipient group. Blank for e-mail means every group.</summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }
}

/// <summary>The outcome of a test. A failed test is a normal answer (HTTP 200, <c>ok: false</c>), not an error.</summary>
public sealed record NotificationTestResult(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("message")] string Message);
