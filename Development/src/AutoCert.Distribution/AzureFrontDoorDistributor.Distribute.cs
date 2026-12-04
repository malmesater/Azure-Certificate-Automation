using Azure;
using Azure.Core;
using Azure.ResourceManager.Cdn;
using Azure.ResourceManager.Cdn.Models;
using Azure.ResourceManager.Resources.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureFrontDoorDistributor
{
    /// <inheritdoc />
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var endpointName = target.Parameters["endpointName"];
        var routeName = target.Parameters["routeName"];

        var profileResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.Cdn/profiles/{target.ResourceName}");
        var profile = armClient.GetProfileResource(profileResourceId);
        var endpoint = (await profile.GetFrontDoorEndpointAsync(endpointName, cancellationToken).ConfigureAwait(false)).Value;
        var steps = new List<DistributionStep>();

        // 1. Enumerate the profile's *existing* custom domains and intersect with the
        // certificate's DNS names.
        var existingHostNames = new List<string>();
        var domainsByHostName = new Dictionary<string, FrontDoorCustomDomainResource>(StringComparer.OrdinalIgnoreCase);

        await foreach (var domain in profile.GetFrontDoorCustomDomains().GetAllAsync(cancellationToken: cancellationToken))
        {
            var hostName = domain.Data.HostName;
            existingHostNames.Add(hostName);
            domainsByHostName[hostName] = domain;
        }

        var candidateHosts = AzureAppServiceDistributor.IntersectHostNames(context.DnsNames, existingHostNames);

        // 1b. Try to auto-bind any of the certificate's concrete (non-wildcard) DNS names that
        // aren't a custom domain on the profile yet, before giving up and asking for a manual bind.
        var unboundDnsNames = context.DnsNames
            .Where(dns => !dns.StartsWith("*.", StringComparison.Ordinal))
            .Where(dns => !candidateHosts.Contains(dns, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        foreach (var dnsName in unboundDnsNames)
        {
            var domainResourceName = ToCustomDomainResourceName(dnsName);

            var customDomainData = new FrontDoorCustomDomainData
            {
                HostName = dnsName,
                TlsSettings = new FrontDoorCustomDomainHttpsContent(FrontDoorCertificateType.ManagedCertificate)
            };

            var domainOperation = await profile.GetFrontDoorCustomDomains()
                .CreateOrUpdateAsync(WaitUntil.Completed, domainResourceName, customDomainData, cancellationToken)
                .ConfigureAwait(false);
            var domain = domainOperation.Value;

            // Front Door requires proving domain ownership with a "_dnsauth.<hostName>" TXT
            // record containing the validation token it just generated, plus a CNAME pointing
            // the hostname at the endpoint's own default hostname to actually route traffic.
            var validationToken = domain.Data.ValidationProperties.ValidationToken;

            var records = new DnsRecordSpec[]
            {
                new("_dnsauth.", DnsRecordKind.Txt, validationToken),
                new("", DnsRecordKind.Cname, endpoint.Data.HostName)
            };

            TimeSpan propagationDelay;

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

            // Poll until Front Door has picked up the validation record and approved the domain.
            for (var attempt = 0; attempt < DomainValidationPollAttempts; attempt++)
            {
                domain = (await domain.GetAsync(cancellationToken).ConfigureAwait(false)).Value;

                if (domain.Data.DomainValidationState == DomainValidationState.Approved)
                {
                    break;
                }

                await Task.Delay(s_domainValidationPollDelay, cancellationToken).ConfigureAwait(false);
            }

            if (domain.Data.DomainValidationState != DomainValidationState.Approved)
            {
                LogDomainValidationDidNotConverge(logger, target.Id, dnsName, domain.Data.DomainValidationState?.ToString() ?? "(none)");
                continue;
            }

            existingHostNames.Add(dnsName);
            domainsByHostName[dnsName] = domain;
            steps.Add(new DistributionStep($"auto-bind-{dnsName}", DistributionOutcome.Succeeded, $"Created and validated custom domain '{dnsName}' via automatic DNS provisioning."));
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
                $"None of the certificate's DNS names ({string.Join(", ", context.DnsNames)}) are custom domains on Front Door profile '{target.ResourceName}', and automatic binding could not bind any of them either. Profile's existing custom domains, as read from Azure: [{existingHostNamesDisplay}]. Bind the domain manually.",
                steps);
        }

        if (string.IsNullOrWhiteSpace(context.KeyVaultResourceId))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                "The bot's Key Vault ARM resource ID is not configured (AutoCert__KeyVaultResourceId app setting missing) — redeploy the bot to pick it up.");
        }

        // 2. Create/refresh a Microsoft.Cdn/profiles/secrets resource referencing the bot's Key
        // Vault certificate directly, named after the certificate so every target sharing it
        // reuses the same secret resource.
        var certificateResourceId = new ResourceIdentifier($"{context.KeyVaultResourceId}/certificates/{context.CertificateName}");
        var secretData = new FrontDoorSecretData
        {
            Properties = new CustomerCertificateProperties(new WritableSubResource { Id = certificateResourceId })
        };

        var secretOperation = await profile.GetFrontDoorSecrets()
            .CreateOrUpdateAsync(WaitUntil.Completed, context.CertificateName, secretData, cancellationToken)
            .ConfigureAwait(false);
        var secret = secretOperation.Value;

        steps.Add(new DistributionStep(
            "import-certificate",
            DistributionOutcome.Succeeded,
            $"Imported/refreshed Front Door secret '{context.CertificateName}' from Key Vault certificate '{context.CertificateName}'."));

        // 3. Idempotency short-circuit: skip if every candidate domain already references this
        // secret and it's already reflecting the current thumbprint.
        var pendingHosts = candidateHosts
            .Where(host => !IsUpToDate(domainsByHostName[host], secret, context.Thumbprint))
            .ToArray();

        if (pendingHosts.Length == 0)
        {
            return DistributionResult.Skip(target, startedAt, "All custom domains already reference the current certificate thumbprint.");
        }

        // 4. Point each pending custom domain's TLS settings at the refreshed secret, and make
        // sure it's associated with the target route so traffic actually serves through it.
        var route = (await endpoint.GetFrontDoorRoutes().GetAsync(routeName, cancellationToken).ConfigureAwait(false)).Value;
        var routeData = route.Data;
        var routeNeedsUpdate = false;

        foreach (var hostName in pendingHosts)
        {
            var domain = domainsByHostName[hostName];

            var updateData = new FrontDoorCustomDomainPatch
            {
                TlsSettings = new FrontDoorCustomDomainHttpsContent(FrontDoorCertificateType.CustomerCertificate)
                {
                    SecretId = secret.Id
                }
            };

            await domain.UpdateAsync(WaitUntil.Completed, updateData, cancellationToken).ConfigureAwait(false);

            if (!routeData.CustomDomains.Any(reference => reference.Id == domain.Id))
            {
                routeData.CustomDomains.Add(new FrontDoorActivatedResourceInfo { Id = domain.Id });
                routeNeedsUpdate = true;
            }

            steps.Add(new DistributionStep($"bind-{hostName}", DistributionOutcome.Succeeded, $"Updated custom domain '{hostName}' to certificate thumbprint '{context.Thumbprint}'."));
        }

        if (routeNeedsUpdate)
        {
            await endpoint.GetFrontDoorRoutes()
                .CreateOrUpdateAsync(WaitUntil.Completed, routeName, routeData, cancellationToken)
                .ConfigureAwait(false);
        }

        LogDistributed(logger, target.Id, pendingHosts.Length);
        return DistributionResult.Success(target, startedAt, steps);
    }
}
