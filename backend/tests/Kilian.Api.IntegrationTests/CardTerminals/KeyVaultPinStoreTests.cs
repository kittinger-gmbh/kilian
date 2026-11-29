using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Security.KeyVault.Secrets;
using Kilian.Api.CardTerminals;

namespace Kilian.Api.IntegrationTests.CardTerminals;

/// <summary>
/// <see cref="KeyVaultPinStore"/> with the real <see cref="SecretClient"/> against the Lowkey Vault emulator container (T016, research R13). The
/// address comes from <c>KILIAN_TEST_KEYVAULT</c>, the emulator's certificate (the only one the test trusts) from
/// <c>KILIAN_TEST_KEYVAULT_CERT</c>. Without the address the tests are skipped locally and fail in CI (<c>CI=true</c>). The quickstart has the
/// <c>podman run</c> line. No PIN is written to the test output.
/// </summary>
[Trait("Category", "KeyVault")]
public sealed class KeyVaultPinStoreTests
{
    private const string AddressVariable = "KILIAN_TEST_KEYVAULT";
    private const string CertificateVariable = "KILIAN_TEST_KEYVAULT_CERT";

    [KeyVaultFact]
    public async Task WritePending_ReturnsANewVersionTaggedPending()
    {
        var (store, client) = Create();
        var terminal = Guid.CreateVersion7();

        var version = await store.WritePendingAsync(terminal, "7310");

        Assert.False(string.IsNullOrEmpty(version));
        var secret = (await client.GetSecretAsync(KeyVaultPinStore.SecretName(terminal), version)).Value;
        Assert.Equal(version, secret.Properties.Version);
        Assert.Equal("pending", secret.Properties.Tags[KeyVaultPinStore.StateTag]);
    }

    [KeyVaultFact]
    public async Task Activate_TagsTheVersionActive_AndKeepsItsValue()
    {
        var (store, client) = Create();
        var terminal = Guid.CreateVersion7();
        var version = await store.WritePendingAsync(terminal, "7310");

        await store.ActivateAsync(terminal, version);

        var secret = (await client.GetSecretAsync(KeyVaultPinStore.SecretName(terminal), version)).Value;
        Assert.Equal("active", secret.Properties.Tags[KeyVaultPinStore.StateTag]);
        Assert.Equal("7310", await store.ReadAsync(terminal, version));
    }

    [KeyVaultFact]
    public async Task Read_ReturnsThePinOfExactlyTheRequestedVersion()
    {
        var (store, _) = Create();
        var terminal = Guid.CreateVersion7();
        var first = await store.WritePendingAsync(terminal, "7310");
        var second = await store.WritePendingAsync(terminal, "4826");

        Assert.NotEqual(first, second);
        Assert.Equal("7310", await store.ReadAsync(terminal, first));
        Assert.Equal("4826", await store.ReadAsync(terminal, second));
    }

    [KeyVaultFact]
    public async Task WritePending_KeepsThePreviousVersionReadable()
    {
        var (store, _) = Create();
        var terminal = Guid.CreateVersion7();
        var first = await store.WritePendingAsync(terminal, "7310");
        await store.ActivateAsync(terminal, first);

        await store.WritePendingAsync(terminal, "4826");

        Assert.Equal("7310", await store.ReadAsync(terminal, first));
    }

    [KeyVaultFact]
    public async Task Read_OfAnUnknownVersionOrTerminal_ReturnsNull()
    {
        var (store, _) = Create();
        var terminal = Guid.CreateVersion7();
        var version = await store.WritePendingAsync(terminal, "7310");

        Assert.Null(await store.ReadAsync(terminal, new string('0', version.Length)));
        Assert.Null(await store.ReadAsync(Guid.CreateVersion7(), version));
    }

    [KeyVaultFact]
    public async Task Delete_RemovesTheSecret_AndIsRepeatable()
    {
        var (store, _) = Create();
        var terminal = Guid.CreateVersion7();
        var version = await store.WritePendingAsync(terminal, "7310");

        await store.DeleteAsync(terminal);

        Assert.Null(await store.ReadAsync(terminal, version));
        await store.DeleteAsync(terminal);
        await store.DeleteAsync(Guid.CreateVersion7());
    }

    private static (KeyVaultPinStore Store, SecretClient Client) Create()
    {
        var address = Environment.GetEnvironmentVariable(AddressVariable);
        var certificatePath = Environment.GetEnvironmentVariable(CertificateVariable);
        if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(certificatePath))
        {
            throw new InvalidOperationException($"{AddressVariable} and {CertificateVariable} must point at the Key Vault emulator (see specs/013-card-payments-sumup/quickstart.md).");
        }

        var emulatorCertificate = X509CertificateLoader.LoadCertificateFromFile(certificatePath);
        var options = new SecretClientOptions
        {
            // The emulator's host name is not "*.vault.azure.net".
            DisableChallengeResourceVerification = true,
            Transport = new HttpClientTransport(CreateHandler(emulatorCertificate)),
        };
        var client = new SecretClient(new Uri(address), new StaticCredential(), options);
        return (new KeyVaultPinStore(client), client);
    }

    /// <summary>Trusts exactly the emulator's certificate and nothing else.</summary>
    private static SocketsHttpHandler CreateHandler(X509Certificate2 emulatorCertificate) => new()
    {
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && certificate.GetRawCertData().AsSpan().SequenceEqual(emulatorCertificate.RawData),
        },
    };

    /// <summary>Lowkey Vault does not check the bearer token; the SDK only needs some token to answer the challenge.</summary>
    private sealed class StaticCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("lowkey-vault-test-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    /// <summary>A fact that is skipped when no emulator is configured, except in CI where the missing emulator fails the test.</summary>
    private sealed class KeyVaultFactAttribute : FactAttribute
    {
        public KeyVaultFactAttribute()
        {
            var configured = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(AddressVariable));
            var ci = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
            if (!configured && !ci)
            {
                Skip = $"{AddressVariable} is not set: start the Key Vault emulator (specs/013-card-payments-sumup/quickstart.md).";
            }
        }
    }
}
