namespace AutoCert.App.Options;

public class AzurePrivateDnsOptions
{
    public string? ManagedIdentityClientId { get; set; }

    public required string SubscriptionId { get; set; }

    // Pins ListZonesAsync to these specific zones instead of listing every zone the
    // identity can see in SubscriptionId. Format: "resourceGroup/zoneName", comma- or
    // newline-separated. See AzureDnsZoneReference.Parse.
    public string? Zones { get; set; }
}
