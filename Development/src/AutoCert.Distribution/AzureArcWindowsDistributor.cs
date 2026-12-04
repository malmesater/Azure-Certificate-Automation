using Azure.ResourceManager;
using Azure.ResourceManager.HybridCompute.Models;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Delivers a renewed certificate to an Azure Arc-enabled Windows server via the Azure Key Vault VM
/// extension (<c>Microsoft.Azure.KeyVault</c>/<c>KeyVaultForWindows</c>,
/// <c>Microsoft.HybridCompute/machines/extensions</c>), then — only when the target has an IIS site
/// configured — triggers a <c>Microsoft.HybridCompute/machines/runCommands</c> invocation purely to
/// rebind that site to the certificate the extension already placed in the store. Same ARM
/// mechanics as <see cref="AzureArcLinuxDistributor"/> for the run-command call itself — Arc's
/// run-command API doesn't distinguish Linux from Windows, and the RBAC grants in
/// <c>deploy/bot/modules/arcmachine_rbac.bicep</c> / <c>arcmachine_keyvault_access.bicep</c> are
/// equally OS-agnostic, so Windows machines are registered in the very same
/// <c>deploy/settings/default.settings.json</c> <c>arcMachines</c> array as the Linux ones. Kept as
/// a separate class rather than folded into <see cref="AzureArcLinuxDistributor"/> because the
/// binding script is PowerShell, not bash, and IIS needs an explicit certificate-to-binding rebind
/// once the extension has placed the certificate in the store — genuinely different mechanics, not
/// just a different template.
/// </summary>
/// <remarks>
/// <para>
/// The extension and <c>runCommand</c> are two deliberately separate mechanisms, not one blended
/// pipeline: the extension is the only thing that ever installs the certificate into
/// <c>Cert:\LocalMachine\My</c> — this distributor never fetches or transmits certificate bytes
/// itself, ARM control plane included. <c>runCommand</c> is only ever used afterward, and only to
/// rebind IIS; a target with no <c>siteName</c> configured (this works even when the machine isn't
/// running IIS at all) never touches <c>runCommand</c>.
/// </para>
/// <para>
/// Unlike Nginx/Apache2 (which just re-read a certificate file from disk on reload), IIS binds a
/// site to a certificate by thumbprint, not by path — so the binding script also needs to know
/// which site to rebind. That's carried in <see cref="DistributionTarget.Parameters"/>'s
/// <c>siteName</c> key, the same free-form-parameter mechanism <see cref="AzureFrontDoorDistributor"/>
/// uses for its endpoint/route names.
/// </para>
/// <para>
/// Ensuring the extension is idempotent and additive: the same fixed
/// <see cref="KeyVaultExtensionSettings.WindowsExtensionName"/> resource is reused across every
/// distribution run, and a machine's existing observed-certificates list is merged with (never
/// replaced by) this target's certificate, since one machine can host several certificates — but
/// any entry that no longer resolves in Key Vault (deleted/renamed/revoked) is pruned first, since
/// <c>KeyVaultForWindows</c> fails its entire provisioning when even one observed certificate is
/// unreachable, not just that entry (observed live). See
/// <see cref="KeyVaultExtensionSettings.PruneUnreachableObservedCertificatesAsync"/>. A fresh
/// <c>forceUpdateTag</c> is set on every run so the extension re-syncs promptly after a rotation
/// instead of waiting for its own <c>pollingIntervalInS</c> — see
/// <see cref="KeyVaultExtensionSettings.NewForceUpdateTag"/>'s remarks for why that's flagged as an
/// unverified assumption.
/// </para>
/// <para>
/// Bind-script rendering/wrapping and result mapping delegate to the shared
/// <see cref="RunCommandScripts"/>/<see cref="RunCommandResultMapper"/> helpers, which
/// <see cref="AzureVirtualMachineWindowsDistributor"/> (native Azure VM equivalent) also uses — this
/// class's own methods are thin wrappers kept for API/test-compatibility. HybridCompute shapes an
/// extension resource's <c>settings</c> payload differently than Compute does — see
/// <see cref="KeyVaultExtensionSettings"/>'s remarks.
/// </para>
/// </remarks>
public sealed partial class AzureArcWindowsDistributor(
    ArmClient armClient,
    SecretClient secretClient,
    IOptions<AzureDistributorOptions> options,
    ILogger<AzureArcWindowsDistributor> logger) : ICertificateDistributor
{
    /// <summary>
    /// The exact line <c>agents/windows-iis/Bind-Cert.ps1</c> logs when the certificate is already
    /// bound everywhere it needs to be — used to distinguish <see cref="DistributionOutcome.Skipped"/>
    /// from <see cref="DistributionOutcome.Succeeded"/> without re-implementing the script's own
    /// diff check in C#.
    /// </summary>
    internal const string NoChangeMarker = "No new certificate detected - no action needed.";

    /// <summary>
    /// Key into <see cref="DistributionTarget.Parameters"/> for the IIS site to rebind. Presence of
    /// a non-blank value is what signals "this Windows machine runs IIS, also rebind it" — a target
    /// with this key absent/blank only ever gets the Key Vault extension, never a
    /// <c>runCommand</c> call.
    /// </summary>
    internal const string SiteNameParameter = "siteName";

    /// <summary>
    /// Key into <see cref="DistributionTarget.Parameters"/> for the specific host header to scope
    /// the IIS rebind to. Blank/absent means "rebind every HTTPS binding on the site regardless of
    /// host header" — the historical default behavior.
    /// </summary>
    internal const string HostNameParameter = "hostName";

    private const int RunCommandTimeoutSeconds = 900;
    private const int MaxErrorDetailLength = 2000;
    private const string ScriptDirectory = "C:\\ProgramData\\AutoCert";

    private static readonly string s_bindTemplate = RunCommandScripts.LoadTemplate(typeof(AzureArcWindowsDistributor).Assembly, "AutoCert.Distribution.Templates.iis-bind.ps1");

    private static readonly string s_apacheTemplate = RunCommandScripts.LoadTemplate(typeof(AzureArcWindowsDistributor).Assembly, "AutoCert.Distribution.Templates.apache2-windows-reload.ps1");

    private static readonly string s_rdGatewayTemplate = RunCommandScripts.LoadTemplate(typeof(AzureArcWindowsDistributor).Assembly, "AutoCert.Distribution.Templates.rdgateway-windows-update.ps1");

    private static readonly string s_rdsTemplate = RunCommandScripts.LoadTemplate(typeof(AzureArcWindowsDistributor).Assembly, "AutoCert.Distribution.Templates.rds-windows-update.ps1");

    /// <inheritdoc />
    /// <remarks>
    /// Accepts the legacy <see cref="WellKnownTargetTypes.ArcWindowsIis"/> alongside the unified
    /// <see cref="WellKnownTargetTypes.ArcWindows"/> — which services a target actually updates is
    /// <see cref="WindowsServices.ResolveServices"/>'s business, not the type string's.
    /// </remarks>
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && (string.Equals(target.TargetType, WellKnownTargetTypes.ArcWindows, StringComparison.OrdinalIgnoreCase)
               || string.Equals(target.TargetType, WellKnownTargetTypes.ArcWindowsIis, StringComparison.OrdinalIgnoreCase))
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName);

    /// <inheritdoc />
    /// <summary>
    /// Maps a completed run command's exit code and output to a <see cref="DistributionResult"/>.
    /// Delegates to the shared <see cref="RunCommandResultMapper"/> — kept as its own method
    /// (rather than inlined at the call site) so <c>AzureArcWindowsDistributorTests</c> keeps
    /// compiling and passing unmodified.
    /// </summary>
    /// <param name="successMessage">
    /// What actually happened on the machine, which differs per service — IIS rebinds a site, Apache
    /// writes PEM files and restarts. Defaults to the IIS wording, which is what every caller meant
    /// before this distributor handled more than one service.
    /// </param>
    internal static DistributionResult MapRunCommandResult(
        DistributionTarget target,
        DateTimeOffset startedAt,
        MachineRunCommandInstanceView? instanceView,
        string? expectedThumbprint = null,
        string successMessage = "Certificate binding verified/refreshed on IIS.")
        => RunCommandResultMapper.Map(
            target,
            startedAt,
            instanceView?.ExitCode,
            instanceView?.Output,
            instanceView?.Error,
            "Arc machine",
            NoChangeMarker,
            successMessage,
            expectedThumbprint,
            MaxErrorDetailLength);

    /// <summary>
    /// Substitutes the two placeholder tokens <c>agents/windows-iis/Bind-Cert.ps1</c>'s
    /// "CONFIGURATION - UPDATE THESE VALUES" block uses. Delegates to
    /// <see cref="RunCommandScripts.RenderWindowsBindScript"/>.
    /// </summary>
    internal static string RenderScript(string template, string siteName, string expectedThumbprint, string hostName = "")
        => RunCommandScripts.RenderWindowsBindScript(template, siteName, expectedThumbprint, hostName);

    /// <summary>
    /// On-machine path for a target's binding script. Per-certificate (not per-machine) — one Arc
    /// machine can host several certificates (e.g. several IIS sites) without collisions.
    /// Delegates to <see cref="RunCommandScripts.BuildWindowsScriptPath"/>.
    /// </summary>
    internal static string BuildBindScriptPath(string certificateName)
        => RunCommandScripts.BuildWindowsScriptPath(ScriptDirectory, certificateName, "bind");

    [LoggerMessage(LogLevel.Warning, "Failed to delete the run-command resource after use — it will be left on the machine. TargetId: {TargetId}. RunCommandName: {RunCommandName}")]
    private static partial void LogRunCommandCleanupFailed(ILogger logger, Exception exception, string targetId, string runCommandName);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure Arc Windows machine. TargetId: {TargetId}")]
    private static partial void LogDistributed(ILogger logger, string targetId);
}
