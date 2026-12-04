
using Azure;
using Azure.Core;
using Azure.ResourceManager.Network;
using Azure.ResourceManager.Network.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureApplicationGatewayDistributor
{
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var sslCertificateName = target.Parameters[SslCertificateNameParameter];
        var usePfx = IsPfxCertificateSource(target);
        var steps = new List<DistributionStep>();

        var gatewayResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.Network/applicationGateways/{target.ResourceName}");

        ApplicationGatewayResource gateway;

        try
        {
            gateway = (await armClient.GetApplicationGatewayResource(gatewayResourceId).GetAsync(cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (Exception ex)
        {
            LogGatewayFetchFailed(logger, target.Id, target.ResourceName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to fetch Application Gateway '{target.ResourceName}' in resource group '{target.ResourceGroup}': {ex.Message}");
        }

        var gatewayData = gateway.Data;

        // Only the keyVaultReference source needs the gateway to read Key Vault under its own
        // identity — the pfx source embeds the certificate bytes directly, so no gateway-side
        // identity is required at all.
        if (!usePfx && (gatewayData.Identity is null || gatewayData.Identity.UserAssignedIdentities.Count == 0))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Application Gateway '{target.ResourceName}' has no user-assigned managed identity. Assign one and grant it 'Key Vault Secrets User' on the certificate's Key Vault so the gateway can read the linked secret, or set this target's 'certificateSource' parameter to 'pfx' to embed the certificate directly instead.");
        }

        var existingCertificate = gatewayData.SslCertificates
            .FirstOrDefault(cert => string.Equals(cert.Name, sslCertificateName, StringComparison.OrdinalIgnoreCase));

        if (usePfx)
        {
            var pfxOutcome = await ApplyPfxCertificateAsync(context, target, sslCertificateName, gatewayData, existingCertificate, steps, startedAt, cancellationToken)
                .ConfigureAwait(false);

            // A non-null result here means either a failure or an up-to-date skip — return
            // immediately without issuing a PUT.
            if (pfxOutcome is not null)
            {
                return pfxOutcome;
            }
        }
        else
        {
            if (context.KeyVaultUri is null)
            {
                return DistributionResult.Failure(
                    target,
                    startedAt,
                    "The Key Vault URI could not be determined from the distribution context — cannot build the Key Vault secret reference for Application Gateway.");
            }

            // Versionless secret URI: lets Application Gateway auto-poll Key Vault for new
            // versions instead of pinning to the version active at distribution time.
            var expectedSecretId = new Uri(context.KeyVaultUri, $"/secrets/{context.CertificateName}").ToString();

            if (existingCertificate is null)
            {
                gatewayData.SslCertificates.Add(new ApplicationGatewaySslCertificate
                {
                    Name = sslCertificateName,
                    KeyVaultSecretId = expectedSecretId
                });

                steps.Add(new DistributionStep(
                    "link-keyvault-secret",
                    DistributionOutcome.Succeeded,
                    $"Added SSL certificate '{sslCertificateName}' linked to Key Vault secret '{expectedSecretId}'."));
            }
            else if (!string.Equals(existingCertificate.KeyVaultSecretId, expectedSecretId, StringComparison.OrdinalIgnoreCase))
            {
                existingCertificate.KeyVaultSecretId = expectedSecretId;
                existingCertificate.Data = null;
                existingCertificate.Password = null;

                steps.Add(new DistributionStep(
                    "link-keyvault-secret",
                    DistributionOutcome.Succeeded,
                    $"Updated SSL certificate '{sslCertificateName}' to reference Key Vault secret '{expectedSecretId}'."));
            }
            else
            {
                steps.Add(new DistributionStep(
                    "link-keyvault-secret",
                    DistributionOutcome.Skipped,
                    $"SSL certificate '{sslCertificateName}' already references the expected Key Vault secret '{expectedSecretId}'."));
            }
        }

        // Always PUT — even when the keyVaultReference didn't change — to force Application
        // Gateway to refresh immediately from Key Vault rather than waiting for its own poll
        // interval. (The pfx source only reaches here when the certificate actually changed,
        // since the up-to-date case already returned above.)
        var resourceGroup = armClient.GetResourceGroupResource(new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}"));

        await resourceGroup.GetApplicationGateways()
            .CreateOrUpdateAsync(WaitUntil.Completed, target.ResourceName, gatewayData, cancellationToken)
            .ConfigureAwait(false);

        steps.Add(new DistributionStep(
            "refresh-gateway",
            DistributionOutcome.Succeeded,
            usePfx
                ? $"Applied the PFX certificate update to Application Gateway '{target.ResourceName}'."
                : $"Applied update to Application Gateway '{target.ResourceName}' to force an immediate Key Vault refresh."));

        // Non-blocking verification: warn (don't fail) if no listener referencing this
        // certificate serves one of the certificate's DNS names.
        var certificateBound = gatewayData.SslCertificates
            .FirstOrDefault(cert => string.Equals(cert.Name, sslCertificateName, StringComparison.OrdinalIgnoreCase));

        var listenersUsingCertificate = gatewayData.HttpListeners
            .Where(listener => certificateBound is not null && listener.SslCertificateId == certificateBound.Id)
            .ToArray();

        var boundHostNames = listenersUsingCertificate
            .Select(listener => listener.HostName)
            .Where(hostName => !string.IsNullOrWhiteSpace(hostName))
            .ToArray();

        var hasMatchingHostName = boundHostNames.Any(hostName =>
            context.DnsNames.Any(dns => string.Equals(dns, hostName, StringComparison.OrdinalIgnoreCase)));

        if (listenersUsingCertificate.Length == 0 || !hasMatchingHostName)
        {
            LogNoMatchingListener(logger, target.Id, target.ResourceName, sslCertificateName, string.Join(", ", context.DnsNames));
        }

        LogDistributed(logger, target.Id, target.ResourceName, sslCertificateName);
        return DistributionResult.Success(target, startedAt, steps);
    }
}
