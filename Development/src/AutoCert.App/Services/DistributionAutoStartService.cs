using AutoCert.App.Extensions;
using AutoCert.App.Infrastructure;
using AutoCert.Distribution;

using Azure;

namespace AutoCert.App.Services;

/// <summary>
/// Decides when saving an automation should immediately start pushing the certificate, instead of
/// waiting for the next renewal. Shared by the add and edit endpoints so both follow the same rules.
/// </summary>
public sealed class DistributionAutoStartService(KeyVaultRegistry keyVaultRegistry, IHostNameDnsProvisioner dnsProvisioner)
{
    // Only these target types resolve a certificate's DNS names to a custom domain/hostname
    // binding that might need a manual DNS bind first — every other target type (Arc/VM machines,
    // NullDistributor, anything future that isn't DNS-binding-based) has no such prerequisite to
    // wait on, so it should always auto-distribute once the certificate exists.
    private static readonly string[] s_dnsBindingAwareTargetTypes =
    [
        WellKnownTargetTypes.AzureAppService,
        WellKnownTargetTypes.AzureFrontDoor,
        WellKnownTargetTypes.AzureContainerApps
    ];

    /// <summary>
    /// True when a newly added <paramref name="target"/> should be pushed to right away. For a
    /// DNS-binding-aware target type (App Service, Front Door, Container Apps) every one of its
    /// DNS names may be known to need a manual bind (a zone apex, or no matching DNS zone), in which
    /// case attempting now would just be a doomed run — it stays "Waiting" until the user triggers
    /// Redistribute once they have bound the domain themselves.
    /// </summary>
    public async Task<bool> ShouldAutoDistributeAsync(DistributionTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (!s_dnsBindingAwareTargetTypes.Contains(target.TargetType, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        var certificate = await GetCertificateAsync(target, cancellationToken).ConfigureAwait(false);

        if (certificate is null)
        {
            return false;
        }

        var concreteDnsNames = certificate.ToCertificateItem(ResolveVault(target).Name).DnsNames.Where(dns => !dns.StartsWith("*.", StringComparison.Ordinal));

        foreach (var dnsName in concreteDnsNames)
        {
            if (!await dnsProvisioner.RequiresManualBindingAsync(dnsName, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when saving an edit to <paramref name="before"/>, giving <paramref name="after"/>, should
    /// start a push: the edit changed something that decides WHAT gets pushed WHERE (see
    /// <see cref="ChangesWhatIsPushed"/>), the certificate already exists to push, and the
    /// auto-distribute rules for a new target would also allow it. Without this, a service ticked
    /// afterwards (say Remote Desktop Gateway) only took effect at the next renewal.
    /// </summary>
    public async Task<bool> ShouldDistributeAfterEditAsync(DistributionTarget before, DistributionTarget after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        if (!ChangesWhatIsPushed(before, after))
        {
            return false;
        }

        // The orchestration reads the certificate first and fails if it was never issued, which
        // would only leave a failed instance nobody sees — a target registered ahead of its
        // certificate gets pushed to by the issuance itself.
        if (await GetCertificateAsync(after, cancellationToken).ConfigureAwait(false) is null)
        {
            return false;
        }

        return await ShouldAutoDistributeAsync(after, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// True when <paramref name="after"/> is enabled and differs from <paramref name="before"/> in a
    /// way that changes the push itself: the resource, any parameter (services, site name, paths, ...),
    /// or the automation being switched back on. Owners, tags and scope do not.
    /// </summary>
    public static bool ChangesWhatIsPushed(DistributionTarget before, DistributionTarget after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        if (!after.Enabled)
        {
            return false;
        }

        if (!before.Enabled)
        {
            return true;
        }

        return !string.Equals(before.SubscriptionId, after.SubscriptionId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(before.ResourceGroup, after.ResourceGroup, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(before.ResourceName, after.ResourceName, StringComparison.OrdinalIgnoreCase)
            || !SameParameters(before.Parameters, after.Parameters);
    }

    // Blank values count as absent: the web form sends an empty string for a field left empty, and an
    // untouched optional field must not read as an edit.
    private static bool SameParameters(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right)
    {
        var leftValues = left.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value.Trim(), StringComparer.OrdinalIgnoreCase);
        var rightValues = right.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value.Trim(), StringComparer.OrdinalIgnoreCase);

        return leftValues.Count == rightValues.Count
            && leftValues.All(pair => rightValues.TryGetValue(pair.Key, out var value) && string.Equals(value, pair.Value, StringComparison.Ordinal));
    }

    // A blank vault name is the home vault, same as every other reader of DistributionTarget.VaultName.
    private KeyVaultReference ResolveVault(DistributionTarget target)
        => (string.IsNullOrWhiteSpace(target.VaultName) ? null : keyVaultRegistry.Find(target.VaultName)) ?? keyVaultRegistry.Home;

    private async Task<Azure.Security.KeyVault.Certificates.KeyVaultCertificateWithPolicy?> GetCertificateAsync(DistributionTarget target, CancellationToken cancellationToken)
    {
        try
        {
            return (await keyVaultRegistry.GetClients(ResolveVault(target).Name).Certificates.GetCertificateAsync(target.CertificateName, cancellationToken).ConfigureAwait(false)).Value;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }
}
