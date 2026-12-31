using ImmichFrame.Core.Helpers;
using ImmichFrame.Core.Immich;
using ImmichFrame.Core.Interfaces;
using ImmichFrame.Core.Logic;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

namespace ImmichFrame.Core.Tests.Logic;

[TestFixture]
public class ReviewAlbumTests
{
    private Mock<IImmichApi> _api;
    private Mock<IGeneralSettings> _general;
    private ApiCache _cache;
    private ReviewAlbum _album;

    [SetUp]
    public void Setup()
    {
        _api = new Mock<IImmichApi>();
        _general = new Mock<IGeneralSettings>();
        _general.SetupGet(g => g.AllowFrameActions).Returns(true);
        _general.SetupGet(g => g.ReviewAlbumName).Returns("To review");
        _cache = new ApiCache(TimeSpan.FromHours(1));
        _album = new ReviewAlbum(_api.Object, _general.Object, _cache, NullLogger.Instance);
    }

    [TearDown]
    public void TearDown() => _cache.Dispose();

    [Test]
    public async Task FindId_FrameActionsOff_DoesNotAskImmich()
    {
        _general.SetupGet(g => g.AllowFrameActions).Returns(false);

        Assert.That(await _album.FindIdAsync(), Is.Null);
        _api.Verify(a => a.FindOwnedAlbumByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task FindId_ExistingAlbum_IsLookedUpOnceByName()
    {
        var id = Guid.NewGuid();
        _api.Setup(a => a.FindOwnedAlbumByNameAsync("To review", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ImmichAlbumSummary(id, "To review", 3, false));

        Assert.That(await _album.FindIdAsync(), Is.EqualTo(id));
        Assert.That(await _album.FindIdAsync(), Is.EqualTo(id));
        _api.Verify(a => a.FindOwnedAlbumByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task FindId_ImmichRefuses_IsNullInsteadOfFailingTheSlideshow()
    {
        _api.Setup(a => a.FindOwnedAlbumByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ImmichApiException("GET /albums", 403, null));

        Assert.That(await _album.FindIdAsync(), Is.Null);
    }

    [Test]
    public async Task ResolveId_MissingAlbum_IsCreatedAndThenExcluded()
    {
        var id = Guid.NewGuid();
        _api.Setup(a => a.FindOwnedAlbumByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ImmichAlbumSummary?)null);
        _api.Setup(a => a.CreateAlbumAsync("To review", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ImmichAlbumSummary(id, "To review", 0, false));

        // Before the first dislike there is nothing to exclude; the negative lookup is cached.
        Assert.That(await _album.FindIdAsync(), Is.Null);

        Assert.That(await _album.ResolveIdAsync(create: true), Is.EqualTo(id));
        Assert.That(await _album.ResolveIdAsync(create: true), Is.EqualTo(id));

        // The new album leaves rotation at once, not after the cache expires.
        Assert.That(await _album.FindIdAsync(), Is.EqualTo(id));
        _api.Verify(a => a.CreateAlbumAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ResolveId_WithoutCreate_DoesNotCreate()
    {
        _api.Setup(a => a.FindOwnedAlbumByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ImmichAlbumSummary?)null);

        Assert.That(await _album.ResolveIdAsync(create: false), Is.Null);
        _api.Verify(a => a.CreateAlbumAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public void Name_Blank_FallsBackToDefault()
    {
        _general.SetupGet(g => g.ReviewAlbumName).Returns("  ");

        Assert.That(_album.Name, Is.EqualTo(ReviewAlbum.DefaultName));
    }
}
