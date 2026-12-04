using AutoCert.App.Models;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    // Generous for an SVG or small PNG at nav-icon size, comfortably inside Azure App Settings'
    // practical per-value ceiling — see Options/BrandingOptions.cs.
    private const int MaxCustomLogoDataUriLength = 32 * 1024;

    /// <summary>Applies the branding block of an <see cref="UpdateSettingsRequest"/> to the app settings being written.</summary>
    private static void ApplyBrandingSettings(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.Branding is null)
        {
            return;
        }

        var customLogoDataUri = request.Branding.CustomLogoDataUri;

        if (string.IsNullOrWhiteSpace(customLogoDataUri))
        {
            properties.Remove("AutoCert__Branding__CustomLogoDataUri");
            return;
        }

        if (!customLogoDataUri.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Custom logo must be an image data URI (data:image/...).", nameof(request));
        }

        if (customLogoDataUri.Length > MaxCustomLogoDataUriLength)
        {
            throw new ArgumentException($"Custom logo is too large — keep it under {MaxCustomLogoDataUriLength / 1024} KB (an SVG works well at this size).", nameof(request));
        }

        properties["AutoCert__Branding__CustomLogoDataUri"] = customLogoDataUri;
    }
}
