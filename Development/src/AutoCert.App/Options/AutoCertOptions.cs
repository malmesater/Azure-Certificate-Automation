using System.ComponentModel.DataAnnotations;

namespace AutoCert.App.Options;

public static class AutoCertOptionsExtensions
{
    public static Uri RequireEndpoint(this AutoCertOptions options) =>
        options.Endpoint ?? throw new PreconditionException("The ACME endpoint is not configured. Configure it via the Settings page first.");

    // Resolves by Id when accountId is given, else the account marked IsDefault, else the first
    // configured account, else null (no ACME account configured at all yet).
    // Feature flags (Phase 35) let a preview build ship a half-finished capability switched off by
    // default — set per-environment via deploy/main.bicep's botAdditionalAppSettings, e.g.
    // AutoCert__FeatureFlags__SomeCapability=true. Unset (or the whole section absent) means
    // off, so nothing needs to know about a flag before it's ever set anywhere.
    public static bool IsFeatureEnabled(this AutoCertOptions options, string name) =>
        options.FeatureFlags?.GetValueOrDefault(name) ?? false;

    public static AcmeAccountOptions? GetAccountOrDefault(this AutoCertOptions options, string? accountId)
    {
        var accounts = options.EffectiveAccounts;

        if (!string.IsNullOrWhiteSpace(accountId))
        {
            var match = accounts.FirstOrDefault(account => string.Equals(account.Id, accountId, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                return match;
            }
        }

        return accounts.FirstOrDefault(account => account.IsDefault) ?? accounts.FirstOrDefault();
    }
}

public class AutoCertOptions
{
    public string Environment { get; set; } = "AzureCloud";

    public string? ManagedIdentityClientId { get; set; }

    [Range(0, 100)]
    public int RenewBeforeExpiry { get; set; } = 30;

    // Defaults closed (SEC-01): a misconfiguration should remove capability, not the authorization
    // boundary. Enterprise mode sets AutoCert__RequireAppRoles explicitly (see
    // deploy/bot/azuredeploy.bicep's authenticationAppSettings); a standard deployment leaves the
    // setting absent and now inherits this default.
    public bool RequireAppRoles { get; set; } = true;

    public bool UseSystemNameServer { get; set; } = false;

    [Required]
    public required string VaultBaseUrl { get; set; }

    // ARM resource ID of the Key Vault at VaultBaseUrl. Needed by distributors that reference
    // the vault by resource ID rather than URI (e.g. Microsoft.Web/certificates' KeyVaultId
    // when importing into App Service). Optional — set by deploy/bot/azuredeploy.bicep from
    // the vault's own resourceId; absent on environments deployed before this existed.
    public string? KeyVaultResourceId { get; set; }

    // JSON-encoded List<ManagedKeyVaultOptions> — additional, pre-existing vaults this bot fully
    // manages certificates in, beyond VaultBaseUrl above. Deploy-time only (built by
    // deploy/bot/azuredeploy.bicep from settings/default.settings.json's managedKeyVaults; there is
    // no Settings-page CRUD for this, unlike AccountsJson/ScopeGroupsJson). Parsed into
    // ManagedKeyVaults by AzureClientServiceCollectionExtensions' PostConfigure. See KeyVaultRegistry.
    public string? ManagedKeyVaultsJson { get; set; }

    public IReadOnlyList<ManagedKeyVaultOptions> ManagedKeyVaults { get; set; } = [];

    [Required]
    public required string SelfResourceId { get; set; }

    // ACME CA settings. Optional at deploy time — configured via the Settings web UI
    // after first deploy, so the app must be able to start (and serve that UI) without them.
    public string? Contacts { get; set; }

    public Uri? Endpoint { get; set; }

    // Legacy scalar EAB, kept for backward compatibility with deployments configured before
    // multiple ACME accounts existed. EffectiveAccounts falls back to a single account built from
    // this whenever Accounts is empty — see below.
    public ExternalAccountBindingOptions? ExternalAccountBinding { get; set; }

    // JSON-encoded List<AcmeAccountOptions> — see AppSettingsService for the add/edit/remove CRUD
    // that maintains this. Parsed into Accounts by Program.cs's PostConfigure.
    public string? AccountsJson { get; set; }

    public IReadOnlyList<AcmeAccountOptions> Accounts { get; set; } = [];

    // The accounts certificates can actually be issued against: Accounts when any are configured,
    // otherwise a single account synthesized from the legacy scalar ExternalAccountBinding, and
    // failing that an implicit EAB-less account. Computed at read time so this works whether the
    // instance came through DI binding (Accounts populated by PostConfigure) or was constructed
    // directly (e.g. in tests).
    //
    // That last fallback is what makes a CA which doesn't use External Account Binding work at all.
    // EAB is a per-CA requirement, not an ACME one: Let's Encrypt (and most public CAs) issue
    // against a plain account with no Key ID/HMAC pair, while some commercial CAs require one
    // account per certificate product. Before this fallback existed, an account could only come
    // from EAB credentials, so a Let's Encrypt deployment — endpoint and contact configured, no EAB
    // to enter anywhere — had an empty EffectiveAccounts and failed every issuance with
    // AcmeClientFactory's "No ACME account is configured", with no way to resolve it from the
    // Settings page. Nothing downstream needs EAB to be present: CreateExternalAccountBinding
    // returns null for blank credentials, and CreateClientCoreAsync still refuses an endpoint whose
    // directory advertises externalAccountRequired, so a CA that genuinely needs EAB keeps failing
    // with its own, accurate message rather than this one.
    //
    // Id "legacy" matches the synthesized-from-scalar-EAB account above so both resolve to the same
    // unprefixed ACME state paths ("account.json"/"account_key.json") — see AcmeClientFactory —
    // which keeps an existing account's registration intact if EAB credentials are later removed.
    public IReadOnlyList<AcmeAccountOptions> EffectiveAccounts =>
        Accounts.Count > 0
            ? Accounts
            : ExternalAccountBinding is not null
                ? [new AcmeAccountOptions
                {
                    Id = "legacy",
                    Name = "Default",
                    KeyId = ExternalAccountBinding.KeyId,
                    HmacKey = ExternalAccountBinding.HmacKey,
                    Algorithm = ExternalAccountBinding.Algorithm,
                    IsDefault = true
                }]
                : [new AcmeAccountOptions
                {
                    Id = "legacy",
                    Name = "Default",
                    IsDefault = true
                }];

    public string? PreferredChain { get; set; }

    public string? PreferredProfile { get; set; }

    // Defaults pre-filled in the "Add Certificate" dialog for a brand-new certificate's key. Same
    // values the UI hardcoded before this setting existed, so unconfigured installs see no change.
    public string DefaultKeyType { get; set; } = "RSA";

    public int DefaultKeySize { get; set; } = 2048;

    public string DefaultKeyCurveName { get; set; } = "P-256";

    // Where to check for newer releases (see Services/UpdateCheckService.cs). Optional — set by
    // deploy/bot/azuredeploy.bicep from deploy/settings/release.settings.json's release section; absent on
    // environments deployed before this existed.
    public ReleaseOptions? Release { get; set; }

    // Where to publish structured compliance events (Phase 32) — see ComplianceReportingOptions's
    // own doc comment. Optional; null means the feature is off (older deployments, or before this
    // existed).
    public ComplianceReportingOptions? ComplianceReporting { get; set; }

    // Per-environment on/off switches a preview build can gate a half-finished capability behind
    // (Phase 35) — see IsFeatureEnabled above. Null/missing means every flag is off.
    public Dictionary<string, bool>? FeatureFlags { get; set; }

    // Customer-uploadable branding (Phase 36) — see BrandingOptions. Optional; null means no
    // custom logo has been configured for this deployment yet.
    public BrandingOptions? Branding { get; set; }

    // JSON-encoded List<ScopeGroupOptions> — see AppSettingsService.ScopeGroups for the add/edit/
    // remove CRUD that maintains this. Parsed into ScopeGroups by AcmeServiceCollectionExtensions'
    // PostConfigure. Phase 40 Part 2: maps Entra security groups to scope names; empty means the
    // feature is unused and every AppRoleService.CanAccessScope check is inert (unscoped access,
    // same as before this existed).
    public string? ScopeGroupsJson { get; set; }

    public IReadOnlyList<ScopeGroupOptions> ScopeGroups { get; set; } = [];

    // Properties should be in alphabetical order
    public AkamaiEdgeDnsOptions? Akamai { get; set; }

    public AzureDnsOptions? AzureDns { get; set; }

    public AzurePrivateDnsOptions? AzurePrivateDns { get; set; }

    public CloudflareOptions? Cloudflare { get; set; }

    public CustomDnsOptions? CustomDns { get; set; }

    public DnsMadeEasyOptions? DnsMadeEasy { get; set; }

    public GandiLiveDnsOptions? GandiLiveDns { get; set; }

    public GoDaddyOptions? GoDaddy { get; set; }

    public GoogleDnsOptions? GoogleDns { get; set; }

    public IonosDnsOptions? IonosDns { get; set; }

    public OvhOptions? Ovh { get; set; }

    public PowerDnsOptions? PowerDns { get; set; }

    public RegfishOptions? Regfish { get; set; }

    public Route53Options? Route53 { get; set; }

    public TransIpOptions? TransIp { get; set; }

    public UnitedDomainsOptions? UnitedDomains { get; set; }
}
