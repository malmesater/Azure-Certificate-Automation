
using Azure.Core;
using Azure.ResourceManager.ApiManagement;

namespace AutoCert.Distribution;

public sealed partial class AzureApiManagementDistributor
{
    /// <inheritdoc />
    public async Task<DistributionResult> CheckStatusAsync(
        DistributionContext context,
        DistributionTarget target,
        string resumeToken,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(resumeToken);

        ApiManagementServiceResource service;

        try
        {
            service = (await armClient.GetApiManagementServiceResource(new ResourceIdentifier(resumeToken)).GetAsync(cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (Exception ex)
        {
            LogServiceUpdateFailed(logger, target.Id, target.ResourceName, ex.Message);
            return DistributionResult.Failure(
                target,
                startedAtUtc,
                $"Failed to check API Management service '{target.ResourceName}' update status: {ex.Message}");
        }

        var provisioningState = service.Data.ProvisioningState;

        if (string.Equals(provisioningState, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            LogServiceUpdateFailed(logger, target.Id, target.ResourceName, "API Management reported provisioning state 'Failed'.");
            return DistributionResult.Failure(
                target,
                startedAtUtc,
                $"API Management hostname configuration update failed for '{target.ResourceName}' (provisioning state: Failed).");
        }

        if (!string.Equals(provisioningState, "Succeeded", StringComparison.OrdinalIgnoreCase))
        {
            return DistributionResult.Waiting(target, startedAtUtc, resumeToken);
        }

        LogDistributed(logger, target.Id, target.ResourceName, target.Parameters[HostNameParameter]);
        return DistributionResult.Success(target, startedAtUtc);
    }
}
