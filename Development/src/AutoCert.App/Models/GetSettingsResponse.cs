using System.Text.Json.Serialization;

namespace AutoCert.App.Models;

public class GetSettingsResponse
{
    [JsonPropertyName("catalog")]
    public required SettingsCatalog Catalog { get; set; }

    [JsonPropertyName("current")]
    public required SettingsSnapshot Current { get; set; }
}
