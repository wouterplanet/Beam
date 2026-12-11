using Beam.Core.Cloud;
using Beam.Infrastructure.Security;

namespace Beam.Integration.Tests.Security;

/// <summary>Real Windows Credential Manager round trips under a unique, test-only target prefix.</summary>
public sealed class WindowsCredentialStoreTests : IDisposable
{
    private readonly WindowsCredentialStore _store = new($"BeamTest-{Guid.NewGuid():N}:");
    private readonly WindowsCredentialStore _other = new($"BeamTest-{Guid.NewGuid():N}:");

    public void Dispose()
    {
        _store.DeleteAll();
        _other.DeleteAll();
    }

    [Fact]
    public void WriteReadOverwriteDelete_RoundTripsUnicodeSecrets()
    {
        Assert.Null(_store.Read(CredentialNames.R2SecretAccessKey));

        _store.Write(CredentialNames.R2SecretAccessKey, "wJalr/K7MDENG+bPxRfiCY ✓ é");
        Assert.Equal("wJalr/K7MDENG+bPxRfiCY ✓ é", _store.Read(CredentialNames.R2SecretAccessKey));

        _store.Write(CredentialNames.R2SecretAccessKey, "second");
        Assert.Equal("second", _store.Read(CredentialNames.R2SecretAccessKey));

        _store.Delete(CredentialNames.R2SecretAccessKey);
        Assert.Null(_store.Read(CredentialNames.R2SecretAccessKey));
    }

    [Fact]
    public void BeamPrefixIsOptionalInNames()
    {
        _store.Write(CredentialNames.GatewayApiKey, "key");

        Assert.Equal("key", _store.Read("GatewayApiKey"));
    }

    [Fact]
    public void EmptySecret_ReadsBackAsEmptyString()
    {
        _store.Write(CredentialNames.GatewayApiKey, string.Empty);

        Assert.Equal(string.Empty, _store.Read(CredentialNames.GatewayApiKey));
    }

    [Fact]
    public void DeleteAll_RemovesOnlyCredentialsWithTheStorePrefix()
    {
        _store.Write(CredentialNames.R2SecretAccessKey, "a");
        _store.Write(CredentialNames.GatewayApiKey, "b");
        _other.Write(CredentialNames.GatewayApiKey, "keep");

        Assert.Equal(2, _store.DeleteAll());

        Assert.Null(_store.Read(CredentialNames.R2SecretAccessKey));
        Assert.Null(_store.Read(CredentialNames.GatewayApiKey));
        Assert.Equal("keep", _other.Read(CredentialNames.GatewayApiKey));
        Assert.Equal(0, _store.DeleteAll());
    }

    [Fact]
    public void Delete_MissingCredential_DoesNotThrow()
    {
        _store.Delete("never-written");

        Assert.Null(_store.Read("never-written"));
    }
}
