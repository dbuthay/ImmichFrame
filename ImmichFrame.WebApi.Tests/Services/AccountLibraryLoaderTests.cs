using ImmichFrame.Core.Immich;
using ImmichFrame.WebApi.Services;
using Moq;
using NUnit.Framework;

namespace ImmichFrame.WebApi.Tests.Services;

[TestFixture]
public class AccountLibraryLoaderTests
{
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();
    private static readonly Guid Unnamed = Guid.NewGuid();

    private Mock<IImmichApi> _api = null!;

    [SetUp]
    public void Setup()
    {
        _api = new Mock<IImmichApi>();
        _api.Setup(a => a.GetAllAlbumsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new ImmichAlbumSummary(Guid.NewGuid(), "zoo trip", 12, false),
            new ImmichAlbumSummary(Guid.NewGuid(), "Beach", 30, true)
        ]);
        _api.Setup(a => a.GetAllPeopleAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new ImmichPersonSummary(Unnamed, "", false),
            new ImmichPersonSummary(Bob, "bob", true),
            new ImmichPersonSummary(Alice, "Alice", false)
        ]);
        _api.Setup(a => a.GetPersonAssetCountAsync(Alice, It.IsAny<CancellationToken>())).ReturnsAsync(7);
        _api.Setup(a => a.GetPersonAssetCountAsync(Bob, It.IsAny<CancellationToken>())).ReturnsAsync(3);
    }

    [Test]
    public async Task SortsAlbumsByNameAndKeepsTheirCounts()
    {
        var library = await AccountLibraryLoader.LoadAsync(_api.Object);

        Assert.That(library.Albums.Select(a => (a.Name, a.AssetCount, a.Shared)),
            Is.EqualTo(new (string, long, bool)[] { ("Beach", 30L, true), ("zoo trip", 12L, false) }));
    }

    [Test]
    public async Task ListsNamedPeopleFirstWithCounts_AndSkipsCountsForUnnamed()
    {
        var library = await AccountLibraryLoader.LoadAsync(_api.Object);

        Assert.That(library.People.Select(p => (p.Id, p.AssetCount)),
            Is.EqualTo(new (Guid, long?)[] { (Alice, 7), (Bob, 3), (Unnamed, null) }));
        Assert.That(library.People[1].IsHidden, Is.True);
        _api.Verify(a => a.GetPersonAssetCountAsync(Unnamed, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task FailedCount_LeavesPersonWithoutCount()
    {
        _api.Setup(a => a.GetPersonAssetCountAsync(Bob, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ImmichApiException("GET /people/x/statistics", 500, null));

        var library = await AccountLibraryLoader.LoadAsync(_api.Object);

        var bob = library.People.Single(p => p.Id == Bob);
        Assert.That(bob.AssetCount, Is.Null);
        Assert.That(library.People.Single(p => p.Id == Alice).AssetCount, Is.EqualTo(7));
    }

    [Test]
    public void FailedAlbumList_Throws()
    {
        _api.Setup(a => a.GetAllAlbumsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ImmichApiException("GET /albums", 401, null));

        Assert.ThrowsAsync<ImmichApiException>(() => AccountLibraryLoader.LoadAsync(_api.Object));
    }
}
