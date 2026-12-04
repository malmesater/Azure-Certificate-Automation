# Front Door / CDN Profiles — Storage Static Websites

How to put a custom domain with a bot-managed certificate in front of an Azure Storage static
website. This is a *usage scenario* of the existing `azure.front-door` target, not a separate
target type — no new distributor was written for it, and none of the steps below are bot-specific
until the very last one.

## Why This Needs Front Door At All

Azure Storage does not accept a TLS certificate directly, on either the blob endpoint or the
static website endpoint. Microsoft's own guidance for HTTPS on a storage custom domain is to put
Azure Front Door or Azure CDN in front of it —
[confirmed directly from Microsoft Learn](https://learn.microsoft.com/en-us/azure/storage/blobs/storage-custom-domain-name#map-a-custom-domain-with-https-enabled):
"This approach uses Azure Front Door (preferred) or Azure CDN." There's no path that skips the
CDN/Front Door layer.

## Why Not Classic Azure CDN

The other option Microsoft lists, classic Azure CDN (`Microsoft.Cdn/profiles` with the
Standard_Microsoft/Akamai/Verizon SKUs — a different resource surface from Front Door
Standard/Premium, using `EnableCustomHttps` + a Key Vault-backed `UserManagedHttpsContent` rather
than Front Door's secrets/custom-domains model), was deliberately **not** built as a distribution
target. Checked directly against Microsoft's current docs (2026-09-02) before deciding:

- **New profile and domain onboarding on classic Azure CDN has been blocked since August 15,
  2025.** You cannot create a new classic CDN profile or add a new custom domain to one anymore —
  only pre-existing ones keep working.
- **Classic CDN managed certificates stopped being supported the same date**; only Bring-Your-Own-
  Certificate still works on existing profiles.
- **Azure CDN Standard from Microsoft (classic) is scheduled for full retirement on September 30,
  2027**, with Microsoft's own migration guidance pointing at Front Door Standard/Premium as the
  replacement.

Building certificate automation for a product line Microsoft has already frozen and is actively
telling customers to migrate off of isn't worth the maintenance burden, especially when the
actively-recommended replacement (Front Door Standard/Premium) is already a fully-supported
distribution target. If you have a pre-existing classic CDN profile you can't migrate yet, its
custom domain HTTPS still has to be pushed manually (or via your own automation) using
`EnableCustomHttps` against `Microsoft.Cdn/profiles/endpoints/{name}/customdomains/{name}` — the
bot does not do this.

## Setup

1. **Enable the static website** on the storage account (**Data management** → **Static website**
   in the portal, or `az storage blob service-properties update --static-website`). Note the
   static website endpoint hostname it gives you
   (`https://<account>.z##.web.core.windows.net`) — use *this* hostname as the Front Door origin,
   not the plain blob endpoint, so `index.html`/custom-404 resolution keeps working through Front
   Door.
2. **Integrate Front Door with the storage account** — either from the storage account's own
   **Front Door and CDN** page, or by creating the profile/endpoint/origin/route directly. See
   [Integrate an Azure storage account with Azure Front Door](https://learn.microsoft.com/en-us/azure/frontdoor/integrate-storage-account)
   and [Use Azure Front Door with Azure Storage blobs](https://learn.microsoft.com/en-us/azure/frontdoor/scenario-storage-blobs)
   for the origin/origin-group/route configuration Microsoft recommends for this scenario.
3. **Add the custom domain and route it**, same as any other Front Door custom domain — see
   [Requirements](requirements.md).
4. **Register the target and grant access**, exactly per the rest of this guide
   ([`access.md`](access.md), [`configuration.md`](configuration.md)) — target type
   `azure.front-door`, pointing at the Front Door profile. The distributor has no idea, and does
   not need to know, that the origin behind the route is a storage static website rather than an
   App Service, Container App, or anything else; it only ever touches the Front Door profile's own
   custom domain, secret, and route resources.

## See Also

- [README.md](README.md) — how the `azure.front-door` distributor works
- [Distribution Engine](../../../../Development/docs/applications/distribution-engine.md) — how distribution works across all targets (internal)
