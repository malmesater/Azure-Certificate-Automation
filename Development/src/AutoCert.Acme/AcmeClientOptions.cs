namespace AutoCert.Acme;

public sealed class AcmeClientOptions
{
    public string UserAgent { get; set; } = "AutoCert.Acme/1.0";

    public string? AcceptLanguage { get; set; }

    public int BadNonceRetryCount { get; set; } = 1;
}
