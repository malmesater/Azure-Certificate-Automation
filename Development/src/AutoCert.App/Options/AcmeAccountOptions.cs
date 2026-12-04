namespace AutoCert.App.Options;

// One configured ACME account (EAB credential set). Several can be configured at once — some CAs
// require a separate account per certificate product (RSA DV, RSA OV, EC DV, etc.)
// rather than letting one account request all of them.
public class AcmeAccountOptions
{
    // "legacy" for the account synthesized from the pre-existing scalar ExternalAccountBinding
    // fields (see AutoCertOptions.EffectiveAccounts); a GUID for every account added via
    // the Settings UI afterwards. Also used to namespace the account's persisted ACME state
    // (AcmeClientFactory) — must stay stable for the lifetime of the account.
    public required string Id { get; set; }

    // Optional free-form name shown in the web UI (e.g. "RSA OV").
    public string? Name { get; set; }

    public string? KeyId { get; set; }

    public string? HmacKey { get; set; }

    public string Algorithm { get; set; } = "HS256";

    public bool IsDefault { get; set; }
}
