using Azure.ResourceManager;
using Azure.ResourceManager.HybridCompute.Models;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Delivers a renewed certificate to an Azure Arc-enabled Linux server via the Azure Key Vault VM
/// extension (<c>Microsoft.Azure.KeyVault</c>/<c>KeyVaultForLinux</c>,
/// <c>Microsoft.HybridCompute/machines/extensions</c>), then triggers a
/// <c>Microsoft.HybridCompute/machines/runCommands</c> invocation purely to reload the web server
/// so it actually picks up the certificate the extension already placed on disk. Handles
/// <see cref="WellKnownTargetTypes.ArcLinux"/> targets (plus the legacy per-webserver
/// <see cref="WellKnownTargetTypes.ArcLinuxNginx"/>/<see cref="WellKnownTargetTypes.ArcLinuxApache2"/>
/// types, for rows persisted before services became a <see cref="DistributionTarget.Parameters"/>
/// list) — see <see cref="LinuxServices.ResolveServices"/> for which service(s), if any, actually
/// get a reload <c>runCommand</c> for a given target.
/// </summary>
/// <remarks>
/// <para>
/// Mirrors <see cref="AzureArcWindowsDistributor"/>'s split almost exactly: the extension and
/// <c>runCommand</c> are two deliberately separate mechanisms, not one blended pipeline. The
/// extension is the only thing that ever writes the certificate to disk (a stable symlink under
/// <see cref="KeyVaultExtensionSettings.DefaultLinuxCertificateStoreLocation"/>) — this distributor
/// never fetches or transmits certificate bytes itself, ARM control plane included.
/// <c>runCommand</c> only ever reloads the web server afterward, which the extension has no
/// built-in mechanism to do on its own (nginx/apache2 both cache the loaded certificate in memory
/// until reloaded, even though the file path never changes across renewals).
/// </para>
/// <para>
/// One thing genuinely simpler than the Windows/IIS path: there is no equivalent of
/// <c>siteName</c>/<c>hostName</c> here. The nginx/apache2 vhost config is set up once, manually,
/// by the operator, pointing directly at the extension's stable symlink path — see
/// <c>docs/setup/azure-arc-machines/installation.md</c>. The one Linux-specific parameter this
/// distributor <em>does</em> read is <see cref="ServiceUserParameter"/> — the OS user/group the web
/// server runs as, used to grant that user read access to the private key via the extension's own
/// <c>acls</c> mechanism (the private key is root-only by default, which silently breaks a web
/// server that isn't running as root).
/// </para>
/// <para>
/// This distributor replaced an earlier design (through <c>[3.0.0.4]</c>) where the bot rewrote and
/// pushed a full fetch-from-Key-Vault-and-install script
/// (<c>agents/nginx/renew-cert.sh</c>/<c>agents/apache2/renew-cert.sh</c>) on every renewal. Those
/// scripts still exist, unreferenced by this class, as an optional manual pull-fallback.
/// </para>
/// <para>
/// Bind-script rendering/wrapping and result mapping delegate to the shared
/// <see cref="RunCommandScripts"/>/<see cref="RunCommandResultMapper"/> helpers, which
/// <see cref="AzureVirtualMachineLinuxDistributor"/> (native Azure VM equivalent) also uses.
/// </para>
/// </remarks>
public sealed partial class AzureArcLinuxDistributor(
    ArmClient armClient,
    SecretClient secretClient,
    IOptions<AzureDistributorOptions> options,
    ILogger<AzureArcLinuxDistributor> logger) : ICertificateDistributor
{
    /// <summary>
    /// The exact line <c>agents/nginx/Reload-Cert.sh</c>/<c>agents/apache2/Reload-Cert.sh</c> log
    /// when the web server is already serving the expected certificate — used to distinguish
    /// <see cref="DistributionOutcome.Skipped"/> from <see cref="DistributionOutcome.Succeeded"/>
    /// without re-implementing the script's own idempotency check in C#.
    /// </summary>
    internal const string NoChangeMarker = "No new certificate detected - no action needed.";

    /// <summary>
    /// Key into <see cref="DistributionTarget.Parameters"/> for the OS user (or group) the web
    /// server runs as. Optional — left blank, the extension applies no ACL to the private key, it
    /// stays root-only, and the reload script fails loudly with a permission error rather than the
    /// bot guessing a default that's wrong for 2 of the 3 distros this mechanism supports (Ubuntu
    /// uses <c>www-data</c>; RHEL-family typically uses <c>nginx</c>/<c>apache</c>).
    /// </summary>
    internal const string ServiceUserParameter = "serviceUser";

    // Matches AzureArcWindowsDistributor's Bind-Cert.ps1 budget — the extension's own sync isn't
    // instant even when force-triggered by the distributor updating its ARM resource, and the
    // reload script's own wait loop needs headroom inside the run command's overall timeout.
    private const int RunCommandTimeoutSeconds = 900;
    private const int MaxErrorDetailLength = 2000;
    private const string ScriptDirectory = "/opt/autocert";

    private static readonly string s_nginxTemplate = RunCommandScripts.LoadTemplate(typeof(AzureArcLinuxDistributor).Assembly, "AutoCert.Distribution.Templates.nginx-reload.sh", normalizeToLf: true);
    private static readonly string s_apache2Template = RunCommandScripts.LoadTemplate(typeof(AzureArcLinuxDistributor).Assembly, "AutoCert.Distribution.Templates.apache2-reload.sh", normalizeToLf: true);

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && (string.Equals(target.TargetType, WellKnownTargetTypes.ArcLinux, StringComparison.OrdinalIgnoreCase)
               || string.Equals(target.TargetType, WellKnownTargetTypes.ArcLinuxNginx, StringComparison.OrdinalIgnoreCase)
               || string.Equals(target.TargetType, WellKnownTargetTypes.ArcLinuxApache2, StringComparison.OrdinalIgnoreCase))
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName);

    /// <summary>
    /// Maps a completed run command's exit code and output to a <see cref="DistributionResult"/>.
    /// Delegates to the shared <see cref="RunCommandResultMapper"/> — kept as its own method
    /// (rather than inlined at the call site) so <c>AzureArcLinuxDistributorTests</c> keeps
    /// compiling and passing unmodified.
    /// </summary>
    internal static DistributionResult MapRunCommandResult(DistributionTarget target, DateTimeOffset startedAt, MachineRunCommandInstanceView? instanceView, string? expectedThumbprint = null)
        => RunCommandResultMapper.Map(
            target,
            startedAt,
            instanceView?.ExitCode,
            instanceView?.Output,
            instanceView?.Error,
            "Arc machine",
            NoChangeMarker,
            "Certificate-reload script executed and reloaded the web server.",
            expectedThumbprint,
            MaxErrorDetailLength);

    /// <summary>
    /// Substitutes the three placeholder tokens <c>agents/nginx/Reload-Cert.sh</c>/
    /// <c>agents/apache2/Reload-Cert.sh</c>'s "CONFIGURATION - UPDATE THESE VALUES" block uses.
    /// Delegates to <see cref="RunCommandScripts.RenderLinuxScript"/>.
    /// </summary>
    internal static string RenderScript(string template, string keyVaultName, string certificateName, string expectedThumbprint)
        => RunCommandScripts.RenderLinuxScript(template, keyVaultName, certificateName, expectedThumbprint);

    /// <summary>
    /// On-machine path for a target's reload script. Includes the service id (not just the
    /// certificate name) so a target configured to reload both nginx and apache2 on the same
    /// machine can't overwrite one script with the other's content. Delegates to
    /// <see cref="RunCommandScripts.BuildLinuxScriptPath"/>.
    /// </summary>
    internal static string BuildScriptPath(string certificateName, string service)
        => RunCommandScripts.BuildLinuxScriptPath(ScriptDirectory, certificateName, service);

    private static string GetTemplate(string service)
        => string.Equals(service, "nginx", StringComparison.OrdinalIgnoreCase)
            ? s_nginxTemplate
            : s_apache2Template;

    [LoggerMessage(LogLevel.Warning, "Failed to delete the run-command resource after use — it will be left on the machine. TargetId: {TargetId}. RunCommandName: {RunCommandName}")]
    private static partial void LogRunCommandCleanupFailed(ILogger logger, Exception exception, string targetId, string runCommandName);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure Arc machine. TargetId: {TargetId}")]
    private static partial void LogDistributed(ILogger logger, string targetId);
}
