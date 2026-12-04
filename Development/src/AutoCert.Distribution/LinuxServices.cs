using System.Text.Json;

namespace AutoCert.Distribution;

/// <summary>
/// Resolves and aggregates the set of Linux web services (nginx, apache2, ...) a distribution
/// target should reload after each certificate renewal. Shared by
/// <see cref="AzureArcLinuxDistributor"/> and <see cref="AzureVirtualMachineLinuxDistributor"/> —
/// see <see cref="WellKnownTargetTypes.ArcLinux"/>/<see cref="WellKnownTargetTypes.AzureVmLinux"/>'s
/// doc comments for why this replaced the old one-web-server-per-<see cref="DistributionTarget.TargetType"/>
/// model. Certificate delivery itself (the Key Vault VM extension) is never gated by any of this —
/// only whether/how many reload <c>runCommand</c>s run afterward.
/// </summary>
internal static class LinuxServices
{
    /// <summary>
    /// Key into <see cref="DistributionTarget.Parameters"/> for the JSON array of selected service
    /// ids (e.g. <c>["nginx","apache2"]</c>). Absent/empty means extension-only delivery on a
    /// unified <see cref="WellKnownTargetTypes.ArcLinux"/>/<see cref="WellKnownTargetTypes.AzureVmLinux"/>
    /// target, or falls back to a legacy per-webserver <see cref="DistributionTarget.TargetType"/>'s
    /// single implied service — see <see cref="ResolveServices"/>.
    /// </summary>
    internal const string ServicesParameter = "services";

    /// <summary>
    /// Every service id this bot knows how to reload today. Extend here (plus wiring a
    /// template/reload script into both Linux distributors) to add a new one.
    /// </summary>
    internal static readonly IReadOnlyList<string> KnownServices = ["nginx", "apache2"];

    /// <summary>
    /// Resolves the effective list of services to reload for a Linux target, in precedence order:
    /// (1) an explicit <see cref="ServicesParameter"/> JSON array always wins, even on a
    /// legacy-typed row — this is what lets someone edit an old <c>arc.linux.nginx</c> row to add
    /// a second service without ever needing to delete/recreate it; (2) else a legacy
    /// per-webserver <see cref="DistributionTarget.TargetType"/> (<see cref="WellKnownTargetTypes.ArcLinuxNginx"/>
    /// etc.) implies its single service, for rows persisted before this parameter existed; (3) else
    /// (the unified type, no parameter) — empty, meaning extension-only delivery, no
    /// <c>runCommand</c> at all.
    /// </summary>
    internal static IReadOnlyList<string> ResolveServices(DistributionTarget target)
    {
        if (target.Parameters.TryGetValue(ServicesParameter, out var json) && !string.IsNullOrWhiteSpace(json))
        {
            var parsed = TryParseServices(json);
            if (parsed is not null)
            {
                return parsed;
            }
        }

        if (string.Equals(target.TargetType, WellKnownTargetTypes.ArcLinuxNginx, StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.TargetType, WellKnownTargetTypes.AzureVmLinuxNginx, StringComparison.OrdinalIgnoreCase))
        {
            return ["nginx"];
        }

        if (string.Equals(target.TargetType, WellKnownTargetTypes.ArcLinuxApache2, StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.TargetType, WellKnownTargetTypes.AzureVmLinuxApache2, StringComparison.OrdinalIgnoreCase))
        {
            return ["apache2"];
        }

        return [];
    }

    /// <summary>
    /// Parses a <see cref="ServicesParameter"/> JSON array into a de-duplicated, lowercased,
    /// order-preserving list. Returns <c>null</c> (rather than throwing) for malformed JSON or a
    /// non-array value, so a corrupt parameter falls back to legacy-type inference in
    /// <see cref="ResolveServices"/> instead of failing the whole distribution.
    /// </summary>
    private static IReadOnlyList<string>? TryParseServices(string json)
    {
        try
        {
            var raw = JsonSerializer.Deserialize<string[]>(json);
            if (raw is null)
            {
                return null;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>(raw.Length);
            foreach (var entry in raw)
            {
                var trimmed = entry?.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed))
                {
                    continue;
                }

                result.Add(trimmed);
            }

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// JSON-serializes a service list for <see cref="DistributionTarget.Parameters"/>'s
    /// <see cref="ServicesParameter"/> entry — the write-side inverse of <see cref="ResolveServices"/>'s
    /// parameter-parsing branch.
    /// </summary>
    internal static string SerializeServices(IReadOnlyList<string> services)
        => JsonSerializer.Serialize(services);

    /// <summary>
    /// Combines one <see cref="DistributionResult"/> per configured service (each already produced
    /// by a separate, independent <c>runCommand</c> invocation and mapped via
    /// <see cref="RunCommandResultMapper.Map"/>) into a single overall result:
    /// <see cref="DistributionOutcome.Failed"/> if any service failed — so one bad reload is never
    /// masked by another that happened to succeed — else <see cref="DistributionOutcome.Succeeded"/>
    /// if any succeeded, else <see cref="DistributionOutcome.Skipped"/> (every service reported no
    /// change). Every per-service step is kept, with its <see cref="DistributionStep.Name"/>
    /// prefixed by the service id (e.g. <c>"nginx:run-script"</c>), so the diagnostic step list
    /// still shows exactly what happened to each service.
    /// </summary>
    /// <remarks>
    /// The aggregation itself is OS-neutral and lives in <see cref="ServiceResults.Aggregate"/>,
    /// which <see cref="WindowsServices"/> uses too; this stays as a named entry point so the
    /// Linux distributors and their tests keep reading the way they did.
    /// </remarks>
    internal static DistributionResult AggregateServiceResults(
        DistributionTarget target,
        DateTimeOffset startedAt,
        IReadOnlyList<(string Service, DistributionResult Result)> perService)
        => ServiceResults.Aggregate(target, startedAt, perService);
}
