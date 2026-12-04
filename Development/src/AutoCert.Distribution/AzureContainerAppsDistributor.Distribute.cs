using Azure;
using Azure.Core;
using Azure.ResourceManager.AppContainers;
using Azure.ResourceManager.AppContainers.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureContainerAppsDistributor
{
    /// <inheritdoc />
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var environmentName = target.Parameters[EnvironmentNameParameter];
        var environmentResourceGroup = ResolveEnvironmentResourceGroup(target);
        var usePfx = IsPfxCertificateSource(target);
        var identity = ResolveIdentity(target);
        var steps = new List<DistributionStep>();

        var appResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.App/containerApps/{target.ResourceName}");
        var app = armClient.GetContainerAppResource(appResourceId);
        ContainerAppData appData;

        try
        {
            appData = (await app.GetAsync(cancellationToken).ConfigureAwait(false)).Value.Data;
        }
        catch (Exception ex)
        {
            LogAppFetchFailed(logger, target.Id, target.ResourceName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to fetch Container App '{target.ResourceName}' in resource group '{target.ResourceGroup}': {ex.Message}");
        }

        var ingress = appData.Configuration?.Ingress;

        if (ingress is null)
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Container App '{target.ResourceName}' has no ingress configured — enable ingress before registering a custom-domain-certificate target.");
        }

        var environmentResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{environmentResourceGroup}/providers/Microsoft.App/managedEnvironments/{environmentName}");
        var environment = armClient.GetContainerAppManagedEnvironmentResource(environmentResourceId);
        AzureLocation environmentLocation;

        try
        {
            environmentLocation = (await environment.GetAsync(cancellationToken).ConfigureAwait(false)).Value.Data.Location;
        }
        catch (Exception ex)
        {
            LogEnvironmentFetchFailed(logger, target.Id, environmentName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to fetch Managed Environment '{environmentName}' in resource group '{environmentResourceGroup}': {ex.Message}");
        }

        // 1. Enumerate the app's *existing* custom domains and intersect with the certificate's
        // DNS names.
        var existingHostNames = ingress.CustomDomains.Select(domain => domain.Name).ToList();
        var domainsByHostName = ingress.CustomDomains.ToDictionary(domain => domain.Name, StringComparer.OrdinalIgnoreCase);

        var candidateHosts = AzureAppServiceDistributor.IntersectHostNames(context.DnsNames, existingHostNames);

        // 1b. Try to auto-bind any of the certificate's concrete (non-wildcard) DNS names that
        // aren't a custom domain on the app yet, before giving up and asking for a manual bind.
        var unboundDnsNames = context.DnsNames
            .Where(dns => !dns.StartsWith("*.", StringComparison.Ordinal))
            .Where(dns => !candidateHosts.Contains(dns, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        foreach (var dnsName in unboundDnsNames)
        {
            TimeSpan propagationDelay;

            var records = new DnsRecordSpec[]
            {
                new("asuid.", DnsRecordKind.Txt, appData.CustomDomainVerificationId),
                new("", DnsRecordKind.Cname, ingress.Fqdn)
            };

            try
            {
                propagationDelay = await dnsProvisioner.ProvisionAsync(dnsName, records, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                // Not auto-bindable (no matching zone, apex domain, or no capable provider
                // configured) — leave it unbound; the failure message below lists it as such.
                LogAutoBindSkipped(logger, target.Id, dnsName, ex.Message);
                continue;
            }

            await Task.Delay(propagationDelay, cancellationToken).ConfigureAwait(false);

            // Added without a certificate yet — the pendingHosts loop below attaches the current
            // certificate to it in the same pass as every other candidate host.
            var newDomain = new ContainerAppCustomDomain(dnsName);
            ingress.CustomDomains.Add(newDomain);
            existingHostNames.Add(dnsName);
            domainsByHostName[dnsName] = newDomain;
            steps.Add(new DistributionStep($"auto-bind-{dnsName}", DistributionOutcome.Succeeded, $"Added custom domain '{dnsName}' via automatic DNS provisioning; certificate binding follows."));
        }

        if (unboundDnsNames.Length > 0)
        {
            candidateHosts = AzureAppServiceDistributor.IntersectHostNames(context.DnsNames, existingHostNames);
        }

        if (candidateHosts.Count == 0)
        {
            var existingHostNamesDisplay = existingHostNames.Count == 0 ? "(none found)" : string.Join(", ", existingHostNames);
            LogNoMatchingCustomDomains(logger, target.Id, target.ResourceName, string.Join(", ", context.DnsNames), existingHostNamesDisplay);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"None of the certificate's DNS names ({string.Join(", ", context.DnsNames)}) are custom domains on Container App '{target.ResourceName}', and automatic binding could not bind any of them either. App's existing custom domains, as read from Azure: [{existingHostNamesDisplay}]. Bind the domain to the app manually.",
                steps);
        }

        // 2. Create/refresh the Managed Environment certificate resource — named after the Key
        // Vault certificate so every Container App target sharing it reuses the same resource,
        // same as AzureFrontDoorDistributor's per-profile secret.
        var certificateResourceName = context.CertificateName;
        var certificateResourceId = new ResourceIdentifier($"{environmentResourceId}/certificates/{certificateResourceName}");

        var (certificateModified, certificateFailure) = usePfx
            ? await ApplyPfxCertificateAsync(environment, environmentLocation, context, target, certificateResourceName, steps, startedAt, cancellationToken).ConfigureAwait(false)
            : await ApplyKeyVaultReferenceCertificateAsync(environment, environmentLocation, context, target, certificateResourceName, identity, steps, startedAt, cancellationToken).ConfigureAwait(false);

        if (certificateFailure is not null)
        {
            return certificateFailure;
        }

        // 3. Idempotency short-circuit: skip entirely if every candidate domain already
        // references the current certificate resource and the certificate resource itself didn't
        // just change.
        var pendingHosts = candidateHosts
            .Where(host => !IsUpToDate(domainsByHostName[host], certificateResourceId))
            .ToArray();

        if (pendingHosts.Length == 0 && !certificateModified)
        {
            return DistributionResult.Skip(target, startedAt, "All bound custom domains already reference the current certificate, and the certificate itself is already up to date.");
        }

        if (pendingHosts.Length > 0)
        {
            foreach (var hostName in pendingHosts)
            {
                var domain = domainsByHostName[hostName];
                domain.BindingType = ContainerAppCustomDomainBindingType.SniEnabled;
                domain.CertificateId = certificateResourceId;

                steps.Add(new DistributionStep($"bind-{hostName}", DistributionOutcome.Succeeded, $"Bound custom domain '{hostName}' to certificate '{certificateResourceName}'."));
            }

            await app.UpdateAsync(WaitUntil.Completed, appData, cancellationToken).ConfigureAwait(false);
        }

        LogDistributed(logger, target.Id, target.ResourceName, pendingHosts.Length);
        return DistributionResult.Success(target, startedAt, steps);
    }
}
