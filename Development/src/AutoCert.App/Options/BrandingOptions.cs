namespace AutoCert.App.Options;

public class BrandingOptions
{
    // A data: URI (customer-uploaded via the Settings > Branding panel), rendered in the web UI's
    // top nav. Size-capped well under Azure App Settings' practical limits — see
    // AppSettingsService.Branding.cs's MaxCustomLogoDataUriLength.
    public string? CustomLogoDataUri { get; set; }
}
