using AutoCert.App.Models;

using Microsoft.DurableTask.Client;

namespace AutoCert.App.Services;

internal sealed record CertificateRenewalScheduleSnapshot(
    CertificateRenewalSchedulerStatus? Status,
    OrchestrationRuntimeStatus RuntimeStatus,
    string? FailureMessage,
    DateTimeOffset LastUpdatedAt);
