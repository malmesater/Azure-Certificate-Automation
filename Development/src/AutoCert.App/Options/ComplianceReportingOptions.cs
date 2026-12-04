namespace AutoCert.App.Options;

/// <summary>
/// Where to publish structured compliance events (see <c>Models.ComplianceEvent</c>) — the Data
/// Collection Endpoint/Rule created by <c>deploy/bot/modules/compliance_reporting.bicep</c>. Set
/// entirely by that module's outputs (see azuredeploy.bicep's
/// <c>AutoCert__ComplianceReporting__*</c> app settings); there is nothing to configure via
/// the web UI. Null (the default before this feature existed, and on any deployment that hasn't
/// redeployed since) means compliance reporting is off — <see cref="AutoCert.App.Services.ComplianceReportingService"/>
/// no-ops rather than throwing.
/// </summary>
public class ComplianceReportingOptions
{
    public string? DataCollectionEndpoint { get; set; }

    public string? DataCollectionRuleId { get; set; }

    public string? StreamName { get; set; }
}
