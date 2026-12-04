namespace AutoCert.App.Models;

/// <summary>
/// The configured value of one DNS provider field. Identical in shape to
/// <see cref="ProviderFieldValue"/>; kept as its own name because
/// <see cref="ConfiguredDnsProvider.Fields"/> and the web UI's DNS types both refer to it.
/// </summary>
public class DnsProviderFieldValue : ProviderFieldValue;
