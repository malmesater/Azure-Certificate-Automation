using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class BrandingSettings
{
    // A data: URI (customer-uploaded via the Settings > Branding panel), rendered in the web UI's
    // top nav. Null means no custom logo has been configured — the default UI is unchanged.
    [JsonPropertyName("customLogoDataUri")]
    public string? CustomLogoDataUri { get; set; }
}
