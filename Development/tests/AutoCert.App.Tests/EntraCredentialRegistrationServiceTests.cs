using AutoCert.Entra;
using AutoCert.Entra.Registry;

using Xunit;

namespace AutoCert.App.Tests;

public class EntraCredentialRegistrationServiceTests
{
    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(365)]
    [InlineData(545)]
    [InlineData(730)]
    public async Task RegisterAsync_AllowsEveryPresetCredentialLifetime(int credentialLifetimeDays)
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var target = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            CredentialLifetimeDays = credentialLifetimeDays
        }, TestContext.Current.CancellationToken);

        Assert.Equal(credentialLifetimeDays, target.CredentialLifetimeDays);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(731)]
    public async Task RegisterAsync_RejectsCredentialLifetimeOutsidePresetSet(int credentialLifetimeDays)
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            CredentialLifetimeDays = credentialLifetimeDays
        }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UpdateAsync_UpdatesCredentialLifetimeDays()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var created = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            CredentialLifetimeDays = 180
        }, TestContext.Current.CancellationToken);

        var updated = await service.UpdateAsync(created.ObjectId, created.Id, new EntraCredentialUpdate
        {
            RotateWithinDays = created.RotateWithinDays,
            CredentialLifetimeDays = 730,
            Enabled = created.Enabled
        }, TestContext.Current.CancellationToken);

        Assert.NotNull(updated);
        Assert.Equal(730, updated!.CredentialLifetimeDays);
    }

    [Fact]
    public async Task RegisterAsync_PersistsCredentialNamePrefix()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var target = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            CredentialLifetimeDays = 180,
            CredentialNamePrefix = "  Provisioning  "
        }, TestContext.Current.CancellationToken);

        Assert.Equal("Provisioning", target.CredentialNamePrefix);
    }

    [Fact]
    public async Task UpdateAsync_UpdatesCredentialNamePrefix()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var created = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            CredentialLifetimeDays = 180
        }, TestContext.Current.CancellationToken);

        var updated = await service.UpdateAsync(created.ObjectId, created.Id, new EntraCredentialUpdate
        {
            RotateWithinDays = created.RotateWithinDays,
            CredentialLifetimeDays = created.CredentialLifetimeDays,
            CredentialNamePrefix = "Provisioning",
            Enabled = created.Enabled
        }, TestContext.Current.CancellationToken);

        Assert.NotNull(updated);
        Assert.Equal("Provisioning", updated!.CredentialNamePrefix);
    }

    [Fact]
    public async Task UpdateAsync_RejectsCredentialNamePrefixOverSixtyCharacters()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var created = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            CredentialLifetimeDays = 180
        }, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdateAsync(created.ObjectId, created.Id, new EntraCredentialUpdate
        {
            RotateWithinDays = created.RotateWithinDays,
            CredentialLifetimeDays = created.CredentialLifetimeDays,
            CredentialNamePrefix = new string('a', 61),
            Enabled = created.Enabled
        }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UpdateAsync_RejectsCredentialLifetimeOutsidePresetSet()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var created = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            CredentialLifetimeDays = 180
        }, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdateAsync(created.ObjectId, created.Id, new EntraCredentialUpdate
        {
            RotateWithinDays = created.RotateWithinDays,
            CredentialLifetimeDays = 100,
            Enabled = created.Enabled
        }, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Contoso", "contoso")]
    [InlineData("fabrikam-team", "fabrikam-team")]
    public async Task RegisterAsync_NormalizesScopeToLowercase(string scope, string expected)
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var target = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            Scope = scope
        }, TestContext.Current.CancellationToken);

        Assert.Equal(expected, target.Scope);
    }

    [Fact]
    public async Task RegisterAsync_LeavesScopeNullWhenNotProvided()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var target = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret
        }, TestContext.Current.CancellationToken);

        Assert.Null(target.Scope);
    }

    [Theory]
    [InlineData("has spaces")]
    [InlineData("has_underscore")]
    [InlineData("-leading-hyphen")]
    public async Task RegisterAsync_RejectsInvalidScopeShape(string scope)
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        await Assert.ThrowsAsync<ArgumentException>(() => service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret,
            Scope = scope
        }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UpdateAsync_UpdatesAndNormalizesScope()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var created = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret
        }, TestContext.Current.CancellationToken);

        var updated = await service.UpdateAsync(created.ObjectId, created.Id, new EntraCredentialUpdate
        {
            RotateWithinDays = created.RotateWithinDays,
            CredentialLifetimeDays = created.CredentialLifetimeDays,
            Scope = "Contoso",
            Enabled = created.Enabled
        }, TestContext.Current.CancellationToken);

        Assert.NotNull(updated);
        Assert.Equal("contoso", updated!.Scope);
    }

    [Fact]
    public async Task UpdateAsync_RejectsInvalidScopeShape()
    {
        var registry = new InMemoryEntraCredentialRegistry();
        var service = new EntraCredentialRegistrationService(registry);

        var created = await service.RegisterAsync(new EntraCredentialRegistration
        {
            ObjectId = "object-1",
            AppId = "app-1",
            Kind = EntraCredentialKind.AppRegistration,
            CredentialType = EntraCredentialType.Secret
        }, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdateAsync(created.ObjectId, created.Id, new EntraCredentialUpdate
        {
            RotateWithinDays = created.RotateWithinDays,
            CredentialLifetimeDays = created.CredentialLifetimeDays,
            Scope = "has spaces",
            Enabled = created.Enabled
        }, TestContext.Current.CancellationToken));
    }

    private sealed class InMemoryEntraCredentialRegistry : IEntraCredentialRegistry
    {
        private readonly Dictionary<(string ObjectId, string Id), EntraCredentialTarget> _targets = [];

        public Task<IReadOnlyList<EntraCredentialTarget>> GetForObjectAsync(string objectId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EntraCredentialTarget>>([.. _targets.Values.Where(t => t.ObjectId == objectId)]);

        public Task<IReadOnlyList<EntraCredentialTarget>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EntraCredentialTarget>>([.. _targets.Values]);

        public Task<EntraCredentialTarget?> GetAsync(string objectId, string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_targets.GetValueOrDefault((objectId, id)));

        public Task AddAsync(EntraCredentialTarget target, CancellationToken cancellationToken = default)
        {
            _targets[(target.ObjectId, target.Id)] = target;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(EntraCredentialTarget target, CancellationToken cancellationToken = default)
        {
            _targets[(target.ObjectId, target.Id)] = target;
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(string objectId, string id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_targets.Remove((objectId, id)));
    }
}
