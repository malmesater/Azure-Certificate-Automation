using System.Text.Json;

using System.Globalization;

using AutoCert.App.Models;
using AutoCert.App.Options;

namespace AutoCert.App.Services;

public partial class AppSettingsService
{
    /// <summary>Applies the ACME defaults block of an <see cref="UpdateSettingsRequest"/> to the app settings being written.</summary>
    private static void ApplyAcmeSettings(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.Acme is not null)
        {
            if (!string.IsNullOrWhiteSpace(request.Acme.Endpoint))
            {
                properties["AutoCert__Endpoint"] = request.Acme.Endpoint;
            }

            if (!string.IsNullOrWhiteSpace(request.Acme.Contacts))
            {
                properties["AutoCert__Contacts"] = request.Acme.Contacts;
            }

            if (request.Acme.DefaultKeyType == "RSA" && request.Acme.DefaultKeySize is not (2048 or 3072 or 4096))
            {
                throw new ArgumentException("The default key size must be 2048, 3072, or 4096 when the default key type is RSA.", nameof(request));
            }

            if (request.Acme.DefaultKeyType == "EC" && request.Acme.DefaultKeyCurveName is not ("P-256" or "P-384" or "P-521" or "P-256K"))
            {
                throw new ArgumentException("The default key curve must be P-256, P-384, P-521, or P-256K when the default key type is EC.", nameof(request));
            }

            properties["AutoCert__DefaultKeyType"] = request.Acme.DefaultKeyType;
            properties["AutoCert__DefaultKeySize"] = request.Acme.DefaultKeySize.ToString(CultureInfo.InvariantCulture);
            properties["AutoCert__DefaultKeyCurveName"] = request.Acme.DefaultKeyCurveName;
        }
    }

    /// <summary>Applies an ACME account add/update/remove to the app settings being written.</summary>
    private static void ApplyAcmeAccounts(UpdateSettingsRequest request, IDictionary<string, string> properties)
    {
        if (request.AcmeAccountRemove is not null && request.AcmeAccountUpsert is not null)
        {
            throw new ArgumentException("acmeAccountRemove and acmeAccountUpsert are mutually exclusive.", nameof(request));
        }

        if (request.AcmeAccountRemove is not null)
        {
            var accounts = LoadAcmeAccounts(properties);
            accounts.RemoveAll(account => account.Id == request.AcmeAccountRemove);
            SaveAcmeAccounts(properties, accounts);
        }
        else if (request.AcmeAccountUpsert is not null)
        {
            var upsert = request.AcmeAccountUpsert;
            var accounts = LoadAcmeAccounts(properties);

            // A non-blank Id that doesn't match an existing account is a client-generated id for a
            // brand-new one (see the frontend's restart-deferral flow, which needs to know a new
            // entry's id immediately to keep editing it locally without waiting for a restart+reload
            // round trip) — treated the same as "no Id" below, just with that id instead of a
            // server-generated one.
            var existingIndex = !string.IsNullOrWhiteSpace(upsert.Id) ? accounts.FindIndex(account => account.Id == upsert.Id) : -1;

            // External Account Binding is optional: it's a per-CA requirement, not an ACME one.
            // Let's Encrypt and most public CAs issue against an account with no Key ID/HMAC pair at
            // all, so requiring both here made those CAs unusable. What is still rejected is a
            // half-configured pair — one field without the other is always a mistake, and silently
            // storing it would produce an EAB-less account that looks configured.
            if (existingIndex >= 0)
            {
                var hasExistingHmacKey = !string.IsNullOrWhiteSpace(accounts[existingIndex].HmacKey);

                // A blank Key ID clears EAB entirely (including any stored HMAC key); a non-blank one
                // keeps requiring an HMAC key, either submitted now or already stored. Blank HMAC key
                // alongside a Key ID means "keep the existing one" (same convention as secret DNS
                // provider fields), which is why clearing has to key off the Key ID rather than both.
                var clearsEab = string.IsNullOrWhiteSpace(upsert.EabKeyId);

                if (!clearsEab && string.IsNullOrWhiteSpace(upsert.EabHmacKey) && !hasExistingHmacKey)
                {
                    throw new ArgumentException("An EAB Key ID was supplied without an HMAC key. Supply both, or leave both blank for a certificate authority that doesn't use External Account Binding.", nameof(request));
                }

                var hmacKey = clearsEab
                    ? null
                    : !string.IsNullOrWhiteSpace(upsert.EabHmacKey) ? upsert.EabHmacKey : accounts[existingIndex].HmacKey;

                accounts[existingIndex] = new AcmeAccountOptions
                {
                    Id = accounts[existingIndex].Id,
                    Name = upsert.Name,
                    KeyId = clearsEab ? null : upsert.EabKeyId,
                    HmacKey = hmacKey,
                    Algorithm = string.IsNullOrWhiteSpace(upsert.EabAlgorithm) ? "HS256" : upsert.EabAlgorithm,
                    IsDefault = upsert.IsDefault
                };
            }
            else
            {
                if (string.IsNullOrWhiteSpace(upsert.EabKeyId) != string.IsNullOrWhiteSpace(upsert.EabHmacKey))
                {
                    throw new ArgumentException("EAB Key ID and HMAC key must be supplied together. Leave both blank for a certificate authority that doesn't use External Account Binding.", nameof(request));
                }

                accounts.Add(new AcmeAccountOptions
                {
                    Id = !string.IsNullOrWhiteSpace(upsert.Id) ? upsert.Id : Guid.NewGuid().ToString("n"),
                    Name = upsert.Name,
                    KeyId = upsert.EabKeyId,
                    HmacKey = upsert.EabHmacKey,
                    Algorithm = string.IsNullOrWhiteSpace(upsert.EabAlgorithm) ? "HS256" : upsert.EabAlgorithm,
                    IsDefault = upsert.IsDefault
                });
            }

            // Only one account can be default at a time.
            if (upsert.IsDefault)
            {
                var defaultId = accounts[^1].Id;

                if (existingIndex >= 0)
                {
                    defaultId = accounts[existingIndex].Id;
                }

                foreach (var account in accounts)
                {
                    account.IsDefault = account.Id == defaultId;
                }
            }

            SaveAcmeAccounts(properties, accounts);
        }
    }

    private static List<AcmeAccountOptions> LoadAcmeAccounts(IDictionary<string, string> properties)
    {
        if (properties.TryGetValue("AutoCert__AccountsJson", out var json) && !string.IsNullOrWhiteSpace(json))
        {
            try
            {
                return JsonSerializer.Deserialize<List<AcmeAccountOptions>>(json) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        // Legacy scalar EAB, migrated in-place the first time an account is added/edited/removed.
        if (properties.TryGetValue("AutoCert__ExternalAccountBinding__KeyId", out var legacyKeyId) && !string.IsNullOrWhiteSpace(legacyKeyId))
        {
            properties.TryGetValue("AutoCert__ExternalAccountBinding__HmacKey", out var legacyHmacKey);
            var legacyAlgorithm = properties.TryGetValue("AutoCert__ExternalAccountBinding__Algorithm", out var algorithm) && !string.IsNullOrWhiteSpace(algorithm)
                ? algorithm
                : "HS256";

            return [new AcmeAccountOptions { Id = "legacy", Name = "Default", KeyId = legacyKeyId, HmacKey = legacyHmacKey, Algorithm = legacyAlgorithm, IsDefault = true }];
        }

        return [];
    }

    private static void SaveAcmeAccounts(IDictionary<string, string> properties, List<AcmeAccountOptions> accounts)
    {
        properties["AutoCert__AccountsJson"] = JsonSerializer.Serialize(accounts);

        // Structured storage is authoritative now — clear the legacy scalar keys so they can't
        // shadow it or confuse a future read.
        properties.Remove("AutoCert__ExternalAccountBinding__KeyId");
        properties.Remove("AutoCert__ExternalAccountBinding__HmacKey");
        properties.Remove("AutoCert__ExternalAccountBinding__Algorithm");
    }

}
