
using Azure;
using Azure.Core;
using Azure.ResourceManager.ApiManagement;
using Azure.ResourceManager.ApiManagement.Models;

namespace AutoCert.Distribution;

public sealed partial class AzureApiManagementDistributor
{
    /// <inheritdoc />
    public async Task<DistributionResult> DistributeAsync(DistributionContext context, DistributionTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);

        var startedAt = DateTimeOffset.UtcNow;
        var subscriptionId = AzureAppServiceDistributor.ResolveSubscriptionId(target.SubscriptionId, options.Value.SelfResourceId);
        var hostName = target.Parameters[HostNameParameter];
        var hostnameType = ResolveHostnameType(target);
        var usePfx = IsPfxCertificateSource(target);
        var defaultSslBinding = ResolveBoolParameter(target, DefaultSslBindingParameter);
        var negotiateClientCertificate = ResolveBoolParameter(target, NegotiateClientCertificateParameter);
        var steps = new List<DistributionStep>();

        var serviceResourceId = new ResourceIdentifier($"/subscriptions/{subscriptionId}/resourceGroups/{target.ResourceGroup}/providers/Microsoft.ApiManagement/service/{target.ResourceName}");

        ApiManagementServiceResource service;

        try
        {
            service = (await armClient.GetApiManagementServiceResource(serviceResourceId).GetAsync(cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (Exception ex)
        {
            LogServiceFetchFailed(logger, target.Id, target.ResourceName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Failed to fetch API Management service '{target.ResourceName}' in resource group '{target.ResourceGroup}': {ex.Message}");
        }

        var serviceData = service.Data;

        if (!usePfx && serviceData.Identity is null)
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"API Management service '{target.ResourceName}' has no managed identity assigned. Enable a system-assigned or user-assigned identity and grant it 'Key Vault Secrets User' (or Get+List secret permissions) on the certificate's Key Vault, or set this target's 'certificateSource' parameter to 'pfx' to embed the certificate directly instead.");
        }

        var existingConfiguration = serviceData.HostnameConfigurations
            .FirstOrDefault(hc => hc.HostnameType == hostnameType && string.Equals(hc.HostName, hostName, StringComparison.OrdinalIgnoreCase));

        if (existingConfiguration is null)
        {
            // First bind of this hostname: API Management only accepts a custom hostname once a
            // CNAME from it to the service's own default hostname for that endpoint exists
            // (CustomHostnameOwnershipCheckFailed otherwise), so create it first when the
            // hostname's zone is one the bot manages — same auto-bind as the App Service and
            // Container Apps distributors.
            await TryProvisionHostnameCnameAsync(target, hostName, hostnameType, serviceData, steps, cancellationToken).ConfigureAwait(false);
        }

        if (usePfx)
        {
            var pfxOutcome = await ApplyPfxCertificateAsync(context, target, hostName, hostnameType, serviceData, existingConfiguration, defaultSslBinding, negotiateClientCertificate, steps, startedAt, cancellationToken)
                .ConfigureAwait(false);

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
                    "The Key Vault URI could not be determined from the distribution context — cannot build the Key Vault secret reference for API Management.");
            }

            // Versionless secret URI: lets API Management poll Key Vault for new versions on its
            // own schedule instead of pinning to the version active at distribution time.
            var expectedSecretUri = new Uri(context.KeyVaultUri, $"/secrets/{context.CertificateName}");
            var expectedIdentityClientId = ResolveIdentityClientId(target);

            var upToDate = existingConfiguration is not null
                           && existingConfiguration.CertificateSource == CertificateSource.KeyVault
                           && existingConfiguration.KeyVaultSecretUri == expectedSecretUri
                           && string.Equals(existingConfiguration.IdentityClientId, expectedIdentityClientId, StringComparison.OrdinalIgnoreCase)
                           && (existingConfiguration.IsDefaultSslBindingEnabled ?? false) == defaultSslBinding
                           && (existingConfiguration.IsClientCertificateNegotiationEnabled ?? false) == negotiateClientCertificate;

            if (upToDate)
            {
                // The deliberate no-op: the hostname configuration already references the
                // current (versionless) Key Vault secret, so there is nothing for us to push.
                // API Management's own background sync picks up the new certificate version
                // without an ARM operation — and without the infrastructure-lockout PATCH this
                // distributor would otherwise trigger.
                return DistributionResult.Skip(target, startedAt, $"Hostname configuration '{hostName}' already references the current Key Vault secret — no update needed; API Management will sync the new certificate version on its own.");
            }

            var wasNew = existingConfiguration is null;

            if (existingConfiguration is null)
            {
                existingConfiguration = new HostnameConfiguration(hostnameType, hostName);
                serviceData.HostnameConfigurations.Add(existingConfiguration);
            }

            existingConfiguration.CertificateSource = CertificateSource.KeyVault;
            existingConfiguration.KeyVaultSecretUri = expectedSecretUri;
            existingConfiguration.IdentityClientId = expectedIdentityClientId;
            existingConfiguration.IsDefaultSslBindingEnabled = defaultSslBinding;
            existingConfiguration.IsClientCertificateNegotiationEnabled = negotiateClientCertificate;
            existingConfiguration.EncodedCertificate = null;
            existingConfiguration.CertificatePassword = null;

            steps.Add(new DistributionStep(
                "link-keyvault-secret",
                DistributionOutcome.Succeeded,
                $"{(wasNew ? "Added" : "Updated")} hostname configuration '{hostName}' to reference Key Vault secret '{expectedSecretUri}'."));
        }

        // Full replace of the array is required — API Management's PATCH treats
        // hostnameConfigurations as a whole-array property, so every existing entry must be
        // resubmitted alongside the one that actually changed.
        var patch = new ApiManagementServicePatch();

        foreach (var configuration in serviceData.HostnameConfigurations)
        {
            patch.HostnameConfigurations.Add(configuration);
        }

        // WaitUntil.Started, not Completed: this PATCH is the "infrastructure lockout" operation
        // described in the class remarks above — observed up to ~80 minutes. Blocking here would
        // tie up this Activity function for that whole time (risking the Function App's own
        // execution timeout) instead of letting CertificateDistributionOrchestrator poll it via a
        // durable timer, which holds no worker while waiting. See CheckStatusAsync below for the
        // resume half of this.
        var operation = await service.UpdateAsync(WaitUntil.Started, patch, cancellationToken).ConfigureAwait(false);

        var applyStepDetail = usePfx
            ? $"Applied the PFX certificate update to API Management '{target.ResourceName}' hostname '{hostName}'."
            : $"Applied the hostname configuration update to API Management '{target.ResourceName}' for hostname '{hostName}'.";

        if (operation.HasCompleted)
        {
            steps.Add(new DistributionStep("apply-hostname-configuration", DistributionOutcome.Succeeded, applyStepDetail));
            LogDistributed(logger, target.Id, target.ResourceName, hostName);
            return DistributionResult.Success(target, startedAt, steps);
        }

        steps.Add(new DistributionStep(
            "apply-hostname-configuration",
            DistributionOutcome.InProgress,
            $"{applyStepDetail} API Management is still applying it — this can take up to ~80 minutes; will check back periodically."));

        LogDistributionInProgress(logger, target.Id, target.ResourceName, hostName);
        return DistributionResult.Waiting(target, startedAt, serviceResourceId.ToString(), steps);
    }
}
