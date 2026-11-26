using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Infrastructure.Identity;

/// <summary>
/// Validates Google and Apple ID tokens against the providers' published OpenID Connect signing keys.
/// No provider SDK is required; keys are fetched and cached by <see cref="ConfigurationManager{T}"/>.
/// </summary>
public sealed class ExternalIdentityValidator(IOptions<AuthOptions> options, ILogger<ExternalIdentityValidator> logger) : IExternalIdentityValidator
{
    private static readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> Managers = new();
    private readonly JsonWebTokenHandler _handler = new();

    private static readonly Dictionary<string, (string Metadata, string[] Issuers)> Providers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google"] = ("https://accounts.google.com/.well-known/openid-configuration", ["https://accounts.google.com", "accounts.google.com"]),
        ["apple"] = ("https://appleid.apple.com/.well-known/openid-configuration", ["https://appleid.apple.com"])
    };

    public async Task<ExternalIdentity> ValidateAsync(string provider, string idToken, string? nonce, CancellationToken ct = default)
    {
        var settings = provider.ToLowerInvariant() switch
        {
            "google" => options.Value.Google,
            "apple" => options.Value.Apple,
            _ => throw new NotFoundException("Unknown identity provider.")
        };
        if (!settings.Enabled || settings.ClientIds.Length == 0)
            throw new ServiceUnavailableException($"Sign in with {provider} is not configured on this server.", ErrorCodes.ExternalProviderNotConfigured);

        var (metadata, issuers) = Providers[provider];
        var manager = Managers.GetOrAdd(provider, _ => new ConfigurationManager<OpenIdConnectConfiguration>(
            metadata, new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = true }));
        var config = await manager.GetConfigurationAsync(ct);

        var result = await _handler.ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuers = issuers,
            ValidAudiences = settings.ClientIds,
            IssuerSigningKeys = config.SigningKeys,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        });
        if (!result.IsValid)
        {
            logger.LogInformation(result.Exception, "Rejected {Provider} ID token", provider);
            throw new UnauthorizedException("The identity token is invalid.", ErrorCodes.InvalidToken);
        }

        string? Get(string name) => result.Claims.TryGetValue(name, out var v) ? v?.ToString() : null;

        if (!string.IsNullOrEmpty(nonce))
        {
            var tokenNonce = Get("nonce");
            var hashed = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nonce))).ToLowerInvariant();
            if (tokenNonce is null || (tokenNonce != nonce && !string.Equals(tokenNonce, hashed, StringComparison.OrdinalIgnoreCase)))
                throw new UnauthorizedException("The identity token nonce does not match.", ErrorCodes.InvalidToken);
        }

        var subject = Get("sub") ?? throw new UnauthorizedException("The identity token is invalid.", ErrorCodes.InvalidToken);
        var emailVerified = string.Equals(Get("email_verified"), "true", StringComparison.OrdinalIgnoreCase);
        return new ExternalIdentity(provider.ToLowerInvariant(), subject, Get("email"), emailVerified, Get("given_name"), Get("family_name"));
    }
}
