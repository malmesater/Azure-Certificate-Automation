using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Notifications;

/// <summary>
/// Turns a target's configured credential fields into an <c>Authorization</c> header, according to
/// the <see cref="ServiceDeskAuthMode"/> its provider declares in the catalog.
/// </summary>
/// <remarks>
/// Kept off <see cref="IServiceDeskClient"/> on purpose: credential handling is the part that
/// repeats across providers (four of the six modes below are shared by several products), while
/// the ticket body is the part that genuinely differs. A client therefore only maps a
/// <see cref="ServiceDeskTicket"/> onto its provider's JSON — see <c>ServiceDeskClientBase</c>.
/// </remarks>
public interface IServiceDeskAuthenticator
{
    /// <summary>
    /// Applies <paramref name="target"/>'s credentials to <paramref name="request"/>. Takes the
    /// descriptor rather than looking it up so a caller can authenticate against a provider the
    /// catalog does not (yet) list.
    /// </summary>
    ValueTask ApplyAsync(
        HttpRequestMessage request,
        ServiceDeskProviderDescriptor descriptor,
        ServiceDeskTarget target,
        CancellationToken cancellationToken = default);
}
