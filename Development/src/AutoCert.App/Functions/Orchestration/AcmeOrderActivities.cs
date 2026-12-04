using System.Text.Json;

using AutoCert.Acme;
using AutoCert.Acme.Models;
using AutoCert.App.Acme;
using AutoCert.App.Infrastructure;
using AutoCert.App.Models;
using AutoCert.App.Options;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoCert.App.Functions.Orchestration;

public partial class AcmeOrderActivities(
    AcmeClientFactory acmeClientFactory,
    KeyVaultRegistry keyVaultRegistry,
    IOptions<AutoCertOptions> options,
    ILogger<AcmeOrderActivities> logger)
{
    private readonly AutoCertOptions _options = options.Value;

    [Function(nameof(Order))]
    public async Task<OrderDetails> Order([ActivityTrigger] (IReadOnlyList<string>, string?, string?, string?) input)
    {
        var (dnsNames, requestedReplaces, requestedProfile, requestedAccountId) = input;

        try
        {
            var acmeContext = await acmeClientFactory.CreateClientAsync(requestedAccountId);
            var replaces = acmeContext.Directory.RenewalInfo is not null ? requestedReplaces : null;
            var profile = NormalizeProfile(requestedProfile) ?? NormalizeProfile(_options.PreferredProfile);

            return await CreateOrderAsync(acmeContext, dnsNames, profile, replaces, logger);
        }
        catch (AcmeProtocolException ex)
        {
            throw ex.ToActivityException();
        }
    }

    [Function(nameof(AnswerChallenges))]
    public async Task AnswerChallenges([ActivityTrigger] (IReadOnlyList<AcmeChallengeResult>, string?) input)
    {
        var (challengeResults, accountId) = input;

        try
        {
            var acmeContext = await acmeClientFactory.CreateClientAsync(accountId);

            foreach (var challengeResult in challengeResults)
            {
                await acmeContext.Client.AnswerChallengeAsync(acmeContext.Account, challengeResult.Url);
            }
        }
        catch (AcmeProtocolException ex)
        {
            throw ex.ToActivityException();
        }
    }

    [Function(nameof(CheckIsReady))]
    public async Task CheckIsReady([ActivityTrigger] (OrderDetails, IReadOnlyList<AcmeChallengeResult>, string?) input)
    {
        var (orderDetails, challengeResults, accountId) = input;

        AcmeClientContext acmeContext;
        AcmeClient acmeClient;

        try
        {
            acmeContext = await acmeClientFactory.CreateClientAsync(accountId);
            acmeClient = acmeContext.Client;

            orderDetails = OrderDetails.FromResult(await acmeClient.GetOrderAsync(acmeContext.Account, orderDetails.OrderUrl), orderDetails.OrderUrl);
        }
        catch (AcmeProtocolException ex)
        {
            throw ex.ToActivityException();
        }

        if (orderDetails.Payload.Status == AcmeOrderStatuses.Invalid)
        {
            var problems = new List<AcmeProblemDetails>();

            foreach (var challengeResult in challengeResults)
            {
                AcmeChallengeResource challenge;

                try
                {
                    challenge = (await acmeClient.GetChallengeAsync(acmeContext.Account, challengeResult.Url)).Resource;
                }
                catch (AcmeProtocolException ex)
                {
                    throw ex.ToActivityException();
                }

                if (challenge.Status != AcmeChallengeStatuses.Invalid || challenge.Error is null)
                {
                    continue;
                }

                LogAcmeDomainValidationError(logger, JsonSerializer.Serialize(challenge.Error));

                problems.Add(challenge.Error);
            }

            if (problems.Count > 0 && problems.All(x => x.Type is { } type && type == AcmeProblemTypes.Dns))
            {
                throw new RetriableOrchestratorException("ACME validation failed because of a DNS-related error. The operation will be retried automatically.");
            }

            throw new InvalidOperationException($"ACME validation failed and the order is now invalid. Review the reported problem and retry the operation.\nLast problem: {JsonSerializer.Serialize(problems.Last())}");
        }

        if (orderDetails.Payload.Status != AcmeOrderStatuses.Ready)
        {
            throw new RetriableActivityException($"ACME validation is still in progress. Current order status: {orderDetails.Payload.Status}. The operation will be retried automatically.");
        }
    }

    [LoggerMessage(LogLevel.Error, "ACME domain validation failed. ProblemDetails: {ProblemDetailsJson}")]
    private static partial void LogAcmeDomainValidationError(ILogger logger, string problemDetailsJson);

    [LoggerMessage(LogLevel.Warning, "ACME order replacement was already consumed by another order. Retrying without ARI replaces hint. CertificateId: {CertificateId}")]
    private static partial void LogAlreadyReplacedRetry(ILogger logger, string certificateId);

    internal static async Task<OrderDetails> CreateOrderAsync(AcmeClientContext acmeContext, IReadOnlyList<string> dnsNames, string? profile, string? replaces, ILogger logger)
    {
        var identifiers = dnsNames.Select(x => new AcmeIdentifier
        {
            Type = AcmeIdentifierTypes.Dns,
            Value = x
        }).ToArray();

        try
        {
            var result = await acmeContext.Client.CreateOrderAsync(
                acmeContext.Account,
                identifiers,
                profile: profile,
                replaces: replaces);

            return OrderDetails.FromResult(result);
        }
        catch (AcmeProtocolException ex) when (!string.IsNullOrEmpty(replaces) && ex.IsAlreadyReplaced)
        {
            LogAlreadyReplacedRetry(logger, replaces);

            var result = await acmeContext.Client.CreateOrderAsync(
                acmeContext.Account,
                identifiers,
                profile: profile,
                replaces: null);

            return OrderDetails.FromResult(result);
        }
    }

    private static string? NormalizeProfile(string? profile) => string.IsNullOrWhiteSpace(profile) ? null : profile.Trim();
}
