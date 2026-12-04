using Azure;
using Azure.Core;
using Azure.ResourceManager.AppService;
using Azure.ResourceManager.AppService.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureAppServiceDistributor
{
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var siteResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.Web/sites/{target.ResourceName}");
        var site = armClient.GetWebSiteResource(siteResourceId);
        var siteData = (await site.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Value.Data;
        var steps = new List<DistributionStep>();

        // 1. Enumerate the site's *existing* hostname bindings and intersect with the
        // certificate's DNS names.
        var existingHostNames = new List<string>();
        var bindingsByHostName = new Dictionary<string, SiteHostNameBindingResource>(StringComparer.OrdinalIgnoreCase);

        await foreach (var binding in site.GetSiteHostNameBindings().GetAllAsync(cancellationToken: cancellationToken))
        {
            // Prefer the resource ID's own name segment over Data.Name: Azure's hostNameBindings
            // list response reports "name" in the compound "{siteName}/{hostname}" form, which
            // would never match a bare certificate DNS name. Id.Name is always just the last
            // path segment (the hostname itself), regardless of how the JSON body represents it.
            var hostName = binding.Id.Name;
            existingHostNames.Add(hostName);
            bindingsByHostName[hostName] = binding;
        }

        var candidateHosts = IntersectHostNames(context.DnsNames, existingHostNames);

        // 1b. Try to auto-bind any of the certificate's concrete (non-wildcard) DNS names that
        // aren't bound to the site yet, before giving up and asking for a manual bind.
        var unboundDnsNames = context.DnsNames
            .Where(dns => !dns.StartsWith("*.", StringComparison.Ordinal))
            .Where(dns => !candidateHosts.Contains(dns, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        foreach (var dnsName in unboundDnsNames)
        {
            TimeSpan propagationDelay;

            // Azure's App Service domain-ownership convention: a "asuid.<hostName>" TXT record
            // containing the site's CustomDomainVerificationId, plus a CNAME pointing the
            // hostname at the site's own default hostname.
            var records = new DnsRecordSpec[]
            {
                new("asuid.", DnsRecordKind.Txt, siteData.CustomDomainVerificationId),
                new("", DnsRecordKind.Cname, siteData.DefaultHostName)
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

            var newBindingData = new HostNameBindingData
            {
                SiteName = target.ResourceName,
                CustomHostNameDnsRecordType = CustomHostNameDnsRecordType.CName,
                HostNameType = AppServiceHostNameType.Verified
            };

            var newBinding = await site.GetSiteHostNameBindings()
                .CreateOrUpdateAsync(WaitUntil.Completed, dnsName, newBindingData, cancellationToken)
                .ConfigureAwait(false);

            existingHostNames.Add(dnsName);
            bindingsByHostName[dnsName] = newBinding.Value;
            steps.Add(new DistributionStep($"auto-bind-{dnsName}", DistributionOutcome.Succeeded, $"Created custom domain binding for '{dnsName}' via automatic DNS provisioning."));
        }

        if (unboundDnsNames.Length > 0)
        {
            candidateHosts = IntersectHostNames(context.DnsNames, existingHostNames);
        }

        if (candidateHosts.Count == 0)
        {
            // Surface exactly what we enumerated on the site (not just what we expected) — the
            // previous version of this message left the actual mismatch a mystery, forcing a
            // trip to the logs (or worse, a guess) to see what Azure actually reported.
            var existingHostNamesDisplay = existingHostNames.Count == 0 ? "(none found)" : string.Join(", ", existingHostNames);
            LogNoMatchingHostNames(logger, target.Id, target.ResourceName, string.Join(", ", context.DnsNames), existingHostNamesDisplay);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"None of the certificate's DNS names ({string.Join(", ", context.DnsNames)}) are bound to site '{target.ResourceName}' as custom domains, and automatic binding could not bind any of them either. Site's existing hostname bindings, as read from Azure: [{existingHostNamesDisplay}]. Bind the domain to the site manually.",
                steps);
        }

        // 2. Idempotency short-circuit: skip entirely if every candidate binding already
        // references the current thumbprint — avoids a needless Key Vault import on every poll.
        var pendingHosts = candidateHosts.Where(host => !IsUpToDate(bindingsByHostName[host].Data, context.Thumbprint)).ToArray();

        if (pendingHosts.Length == 0)
        {
            return DistributionResult.Skip(target, startedAt, "All bound hostnames already reference the current certificate thumbprint.");
        }

        if (string.IsNullOrWhiteSpace(context.KeyVaultResourceId))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                "The bot's Key Vault ARM resource ID is not configured (AutoCert__KeyVaultResourceId app setting missing) — redeploy the bot to pick it up.");
        }

        // 3. Import/refresh the Microsoft.Web/certificates resource in the target's own
        // resource group, referencing the bot's Key Vault secret directly.
        var resourceGroup = armClient.GetResourceGroupResource(new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}"));
        var certificateResourceName = $"{context.CertificateName}-{target.ResourceName}";

        var certificateData = new AppCertificateData(siteData.Location)
        {
            KeyVaultId = new ResourceIdentifier(context.KeyVaultResourceId),
            KeyVaultSecretName = context.CertificateName,
            ServerFarmId = siteData.AppServicePlanId
        };

        await resourceGroup.GetAppCertificates()
            .CreateOrUpdateAsync(WaitUntil.Completed, certificateResourceName, certificateData, cancellationToken)
            .ConfigureAwait(false);

        steps.Add(new DistributionStep(
            "import-certificate",
            DistributionOutcome.Succeeded,
            $"Imported/refreshed certificate resource '{certificateResourceName}' from Key Vault secret '{context.CertificateName}'."));

        // Key Vault import can complete asynchronously from ARM's perspective — poll for the
        // certificate resource's thumbprint to converge before binding a possibly-stale one.
        string? importedThumbprint = null;

        for (var attempt = 0; attempt < CertificateImportPollAttempts; attempt++)
        {
            var certificateResource = await resourceGroup.GetAppCertificateAsync(certificateResourceName, cancellationToken).ConfigureAwait(false);
            importedThumbprint = certificateResource.Value.Data.ThumbprintString;

            if (string.Equals(importedThumbprint, context.Thumbprint, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            await Task.Delay(s_certificateImportPollDelay, cancellationToken).ConfigureAwait(false);
        }

        if (!string.Equals(importedThumbprint, context.Thumbprint, StringComparison.OrdinalIgnoreCase))
        {
            LogImportDidNotConverge(logger, target.Id, context.Thumbprint, importedThumbprint ?? "(none)");
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Certificate import from Key Vault did not converge to the expected thumbprint after {CertificateImportPollAttempts} attempts (found '{importedThumbprint ?? "(none)"}', expected '{context.Thumbprint}').",
                steps);
        }

        // 4. Update the SSL binding on every hostname that wasn't already current.
        foreach (var hostName in pendingHosts)
        {
            var bindingData = bindingsByHostName[hostName].Data;
            bindingData.SslState = HostNameBindingSslState.SniEnabled;
            bindingData.ThumbprintString = context.Thumbprint;

            await site.GetSiteHostNameBindings()
                .CreateOrUpdateAsync(WaitUntil.Completed, hostName, bindingData, cancellationToken)
                .ConfigureAwait(false);

            steps.Add(new DistributionStep($"bind-{hostName}", DistributionOutcome.Succeeded, $"Updated SSL binding for '{hostName}' to thumbprint '{context.Thumbprint}'."));
        }

        LogDistributed(logger, target.Id, pendingHosts.Length);
        return DistributionResult.Success(target, startedAt, steps);
    }
}
