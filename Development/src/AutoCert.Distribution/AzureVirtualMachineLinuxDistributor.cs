using Azure.ResourceManager;
using Azure.ResourceManager.Compute.Models;
using Azure.Security.KeyVault.Secrets;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.Distribution;

/// <summary>
/// Delivers a renewed certificate to a native Azure Virtual Machine (Linux) via the Azure Key
/// Vault VM extension (<c>Microsoft.Azure.KeyVault</c>/<c>KeyVaultForLinux</c>,
/// <c>Microsoft.Compute/virtualMachines/extensions</c>), then triggers a
/// <c>Microsoft.Compute/virtualMachines/runCommands</c> invocation purely to reload the web server
/// so it actually picks up the certificate the extension already placed on disk. Handles
/// <see cref="WellKnownTargetTypes.AzureVmLinux"/> targets (plus the legacy per-webserver
/// <see cref="WellKnownTargetTypes.AzureVmLinuxNginx"/>/<see cref="WellKnownTargetTypes.AzureVmLinuxApache2"/>
/// types, for rows persisted before services became a <see cref="DistributionTarget.Parameters"/>
/// list) — see <see cref="LinuxServices.ResolveServices"/> for which service(s), if any, actually
/// get a reload <c>runCommand</c> for a given target.
/// </summary>
/// <remarks>
/// <para>
/// Mirrors <see cref="AzureArcLinuxDistributor"/> almost exactly — the only differences are the ARM
/// resource type (<c>Microsoft.Compute/virtualMachines</c> instead of
/// <c>Microsoft.HybridCompute/machines</c>), SDK (<c>Azure.ResourceManager.Compute</c> instead of
/// <c>Azure.ResourceManager.HybridCompute</c>), and that <c>authenticationSettings</c> is omitted
/// from the extension configuration — required for Arc-enabled machines, but optional (and left
/// unset here) for a native VM using a system-assigned identity, matching
/// <see cref="AzureVirtualMachineWindowsDistributor"/>'s existing Windows equivalent. Script
/// rendering, wrapping, and result mapping all delegate to the same
/// <see cref="RunCommandScripts"/>/<see cref="RunCommandResultMapper"/> helpers
/// <see cref="AzureArcLinuxDistributor"/> uses, so both distributors stay in lockstep as the agent
/// scripts evolve.
/// </para>
/// </remarks>
public sealed partial class AzureVirtualMachineLinuxDistributor(
    ArmClient armClient,
    SecretClient secretClient,
    IOptions<AzureDistributorOptions> options,
    ILogger<AzureVirtualMachineLinuxDistributor> logger) : ICertificateDistributor
{
    /// <summary>
    /// The exact line <c>agents/nginx/Reload-Cert.sh</c>/<c>agents/apache2/Reload-Cert.sh</c> log
    /// when the web server is already serving the expected certificate — used to distinguish
    /// <see cref="DistributionOutcome.Skipped"/> from <see cref="DistributionOutcome.Succeeded"/>
    /// without re-implementing the script's own idempotency check in C#.
    /// </summary>
    internal const string NoChangeMarker = "No new certificate detected - no action needed.";

    /// <summary>Key into <see cref="DistributionTarget.Parameters"/> for the OS user (or group) the web server runs as — see <see cref="AzureArcLinuxDistributor.ServiceUserParameter"/>.</summary>
    internal const string ServiceUserParameter = "serviceUser";

    // Matches AzureArcLinuxDistributor's timeout — same extension-sync-wait + reload shape.
    private const int RunCommandTimeoutSeconds = 900;
    private const int MaxErrorDetailLength = 2000;
    private const string ScriptDirectory = "/opt/autocert";

    private static readonly string s_nginxTemplate = RunCommandScripts.LoadTemplate(typeof(AzureVirtualMachineLinuxDistributor).Assembly, "AutoCert.Distribution.Templates.nginx-reload.sh", normalizeToLf: true);
    private static readonly string s_apache2Template = RunCommandScripts.LoadTemplate(typeof(AzureVirtualMachineLinuxDistributor).Assembly, "AutoCert.Distribution.Templates.apache2-reload.sh", normalizeToLf: true);

    /// <inheritdoc />
    public bool CanHandle(DistributionTarget target)
        => target is not null
           && (string.Equals(target.TargetType, WellKnownTargetTypes.AzureVmLinux, StringComparison.OrdinalIgnoreCase)
               || string.Equals(target.TargetType, WellKnownTargetTypes.AzureVmLinuxNginx, StringComparison.OrdinalIgnoreCase)
               || string.Equals(target.TargetType, WellKnownTargetTypes.AzureVmLinuxApache2, StringComparison.OrdinalIgnoreCase))
           && !string.IsNullOrWhiteSpace(target.ResourceGroup)
           && !string.IsNullOrWhiteSpace(target.ResourceName);

    /// <summary>
    /// Maps a completed run command's exit code and output to a <see cref="DistributionResult"/>.
    /// Delegates to the shared <see cref="RunCommandResultMapper"/> so this logic is
    /// unit-testable without touching ARM, and stays in lockstep with the Arc distributor's own
    /// mapping.
    /// </summary>
    internal static DistributionResult MapRunCommandResult(DistributionTarget target, DateTimeOffset startedAt, VirtualMachineRunCommandInstanceView? instanceView, string? expectedThumbprint = null)
        => RunCommandResultMapper.Map(
            target,
            startedAt,
            instanceView?.ExitCode,
            instanceView?.Output,
            instanceView?.Error,
            "Azure VM",
            NoChangeMarker,
            "Certificate-reload script executed and reloaded the web server.",
            expectedThumbprint,
            MaxErrorDetailLength);

    /// <summary>
    /// Substitutes the three placeholder tokens <c>agents/nginx/Reload-Cert.sh</c>/
    /// <c>agents/apache2/Reload-Cert.sh</c>'s "CONFIGURATION - UPDATE THESE VALUES" block uses.
    /// </summary>
    internal static string RenderScript(string template, string keyVaultName, string certificateName, string expectedThumbprint)
        => RunCommandScripts.RenderLinuxScript(template, keyVaultName, certificateName, expectedThumbprint);

    /// <summary>
    /// On-machine path for a target's reload script. Includes the service id (not just the
    /// certificate name) so a target configured to reload both nginx and apache2 on the same
    /// machine can't overwrite one script with the other's content.
    /// </summary>
    internal static string BuildScriptPath(string certificateName, string service)
        => RunCommandScripts.BuildLinuxScriptPath(ScriptDirectory, certificateName, service);

    private static string GetTemplate(string service)
        => string.Equals(service, "nginx", StringComparison.OrdinalIgnoreCase)
            ? s_nginxTemplate
            : s_apache2Template;

    [LoggerMessage(LogLevel.Warning, "Failed to delete the run-command resource after use — it will be left on the VM. TargetId: {TargetId}. RunCommandName: {RunCommandName}")]
    private static partial void LogRunCommandCleanupFailed(ILogger logger, Exception exception, string targetId, string runCommandName);

    [LoggerMessage(LogLevel.Information, "Certificate distributed to Azure Virtual Machine. TargetId: {TargetId}")]
    private static partial void LogDistributed(ILogger logger, string targetId);
}
