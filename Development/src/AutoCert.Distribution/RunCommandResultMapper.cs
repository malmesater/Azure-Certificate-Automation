using System.Text.RegularExpressions;

namespace AutoCert.Distribution;

/// <summary>
/// Shared run-command-result-to-<see cref="DistributionResult"/> mapping used by every
/// run-command-based distributor. Extracted from the near-identical
/// <c>MapRunCommandResult</c> methods that used to live separately on
/// <see cref="AzureArcLinuxDistributor"/> and <see cref="AzureArcWindowsDistributor"/>, so this
/// logic (and its unit tests) exist in exactly one place regardless of which ARM run-command
/// flavor (Arc's <c>MachineRunCommandInstanceView</c> vs. native Azure VM's
/// <c>VirtualMachineRunCommandInstanceView</c>) produced the exit code/output/error.
/// </summary>
internal static class RunCommandResultMapper
{
    private const int DefaultMaxErrorDetailLength = 2000;

    /// <summary>
    /// Represents a parsed ##ACR-RESULT## structured result line from the certificate-renewal script.
    /// </summary>
    private sealed class StructuredResult
    {
        internal string Status { get; set; } = "";
        internal string Thumbprint { get; set; } = "";
        internal string Site { get; set; } = "";
        internal int Bindings { get; set; } = 0;
        internal string Reason { get; set; } = "";
    }

    /// <summary>
    /// Maps a completed run command's exit code and output to a <see cref="DistributionResult"/>.
    /// </summary>
    /// <param name="target">The target the run command executed against.</param>
    /// <param name="startedAt">When the distribution attempt started.</param>
    /// <param name="exitCode">The run command's exit code, or <c>null</c> if no instance view was available.</param>
    /// <param name="output">The run command's stdout, or empty if unavailable.</param>
    /// <param name="error">The run command's stderr, or empty if unavailable.</param>
    /// <param name="machineDescription">Human-readable description of the machine (e.g. "Arc machine" or "Azure VM") used in the failure message.</param>
    /// <param name="noChangeMarker">The exact line the script logs when no new certificate needed installing — used to distinguish <see cref="DistributionOutcome.Skipped"/> from <see cref="DistributionOutcome.Succeeded"/> without re-implementing the script's own diff check in C#.</param>
    /// <param name="successDetail">Detail message used for the successful "run-script" step.</param>
    /// <param name="expectedThumbprint">The certificate thumbprint the distributor pushed to Key Vault. If provided and the script reports a different thumbprint, the result is marked as failed (thumbprint mismatch).</param>
    /// <param name="maxErrorDetailLength">Maximum length of the error detail included in a failure message.</param>
    internal static DistributionResult Map(
        DistributionTarget target,
        DateTimeOffset startedAt,
        int? exitCode,
        string? output,
        string? error,
        string machineDescription,
        string noChangeMarker,
        string successDetail,
        string? expectedThumbprint = null,
        int maxErrorDetailLength = DefaultMaxErrorDetailLength)
    {
        var outputValue = output ?? string.Empty;
        var errorValue = error ?? string.Empty;

        // First, attempt to parse the structured ##ACR-RESULT## line if present.
        // This is the new, definitive format and takes precedence over exit code and legacy heuristics.
        var structuredResult = ParseStructuredResult(outputValue);
        if (structuredResult != null)
        {
            return HandleStructuredResult(target, startedAt, structuredResult, machineDescription, expectedThumbprint, successDetail);
        }

        // ========================================================================
        // Legacy fallback: for scripts that don't emit ##ACR-RESULT##
        // (older agent versions or scripts that failed before emitting the line)
        // ========================================================================

        // Check for explicit "no change" marker before any exit code checks.
        // This works regardless of exit code and identifies skip outcome.
        if (outputValue.Contains(noChangeMarker, StringComparison.Ordinal))
        {
            return DistributionResult.Skip(target, startedAt, "The certificate-renewal script reported no new certificate to install.");
        }

        // Handle non-zero exit codes as failure.
        if (exitCode.HasValue && exitCode.Value != 0)
        {
            var detail = string.IsNullOrWhiteSpace(errorValue) ? outputValue : errorValue;
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Certificate-renewal script on {machineDescription} '{target.ResourceName}' exited with code {exitCode.Value}. {RunCommandScripts.Truncate(detail, maxErrorDetailLength)}");
        }

        // If exit code is explicitly 0, treat as success (highest confidence).
        if (exitCode.HasValue && exitCode.Value == 0)
        {
            return DistributionResult.Success(
                target,
                startedAt,
                [new DistributionStep("run-script", DistributionOutcome.Succeeded, successDetail)]);
        }

        // Exit code is null. Azure runCommand sometimes doesn't capture the exit code properly.
        // If we have any output at all (which typically indicates the script ran), treat as success.
        // Only fail if there's truly no output and no exit code.
        if (!string.IsNullOrWhiteSpace(outputValue))
        {
            return DistributionResult.Success(
                target,
                startedAt,
                [new DistributionStep("run-script", DistributionOutcome.Succeeded, successDetail)]);
        }

        // Null exit code with completely empty output = failure (script may not have run at all).
        return DistributionResult.Failure(
            target,
            startedAt,
            $"Certificate-renewal script on {machineDescription} '{target.ResourceName}' exited with code (none). {RunCommandScripts.Truncate(errorValue, maxErrorDetailLength)}");
    }

    /// <summary>
    /// Attempts to parse a ##ACR-RESULT## structured result line from the script output.
    /// Returns null if no such line is found.
    /// </summary>
    private static StructuredResult? ParseStructuredResult(string output)
    {
        // Pattern: ##ACR-RESULT## status=<status> thumbprint=<thumbprint> site=<site> bindings=<n> reason=<reason>
        // Example: ##ACR-RESULT## status=SUCCEEDED thumbprint=ABC123... site=Default Web Site bindings=2 reason=new-cert-installed
        var pattern = @"##ACR-RESULT##\s+status=(\w+)\s+thumbprint=(\w+)\s+site=(.+?)\s+bindings=(\d+)\s+reason=(\S+)";
        var match = Regex.Match(output, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline);

        if (!match.Success)
        {
            return null;
        }

        return new StructuredResult
        {
            Status = match.Groups[1].Value.ToUpperInvariant(),
            Thumbprint = match.Groups[2].Value.ToUpperInvariant(),
            Site = match.Groups[3].Value,
            Bindings = int.Parse(match.Groups[4].Value),
            Reason = match.Groups[5].Value
        };
    }

    /// <summary>
    /// Handles a parsed structured result, validating and mapping it to a DistributionResult.
    /// </summary>
    private static DistributionResult HandleStructuredResult(
        DistributionTarget target,
        DateTimeOffset startedAt,
        StructuredResult result,
        string machineDescription,
        string? expectedThumbprint,
        string successDetail)
    {
        // If expected thumbprint was provided and differs from what the script reports, it's a failure
        // (indicates the wrong version of the certificate was picked up, or a different cert is bound).
        if (!string.IsNullOrWhiteSpace(expectedThumbprint) &&
            !string.IsNullOrWhiteSpace(result.Thumbprint) &&
            !result.Thumbprint.Equals(expectedThumbprint, StringComparison.OrdinalIgnoreCase))
        {
            return DistributionResult.Failure(
                target,
                startedAt,
                $"Thumbprint mismatch on {machineDescription} '{target.ResourceName}': " +
                $"expected {expectedThumbprint}, but script reported {result.Thumbprint}. " +
                $"This may indicate the wrong version of the certificate was installed, or Key Vault returned a different certificate.");
        }

        return result.Status switch
        {
            "SUCCEEDED" => DistributionResult.Success(
                target,
                startedAt,
                [new DistributionStep("run-script", DistributionOutcome.Succeeded,
                    $"Certificate installed successfully (thumbprint: {result.Thumbprint}, bindings: {result.Bindings})")]),
            
            "SKIPPED" => DistributionResult.Skip(
                target,
                startedAt,
                $"No new certificate detected (thumbprint: {result.Thumbprint}, bindings: {result.Bindings})"),
            
            "FAILED" => DistributionResult.Failure(
                target,
                startedAt,
                $"Certificate-renewal script on {machineDescription} '{target.ResourceName}' reported failure: {result.Reason}"),
            
            _ => DistributionResult.Failure(
                target,
                startedAt,
                $"Unknown status '{result.Status}' reported by certificate-renewal script on {machineDescription} '{target.ResourceName}'.")
        };
    }
}
