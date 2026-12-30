using ImmichFrame.Core.Immich;
using ImmichFrame.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace ImmichFrame.Core.Logic;

/// <summary>The album of an account that its disliked photos go to.</summary>
public interface IReviewAlbum
{
    /// <summary>
    /// The album's id, to keep it out of the slideshow. Null while frame actions are off or the album
    /// does not exist yet. Never creates the album and never throws for Immich errors.
    /// </summary>
    Task<Guid?> FindIdAsync(CancellationToken ct = default);
}

/// <inheritdoc cref="IReviewAlbum"/>
/// <remarks>
/// The name comes from the general settings and applies to every account: each account gets an album of
/// that name, owned by the account, since Immich only lets an account add photos to its own albums
/// (or to albums shared with it as editor).
/// </remarks>
public class ReviewAlbum(IImmichApi immichApi, IGeneralSettings generalSettings, IApiCache apiCache, ILogger logger)
    : IReviewAlbum
{
    public const string DefaultName = "ImmichFrame review";

    private const string Description =
        "Photos disliked on ImmichFrame. ImmichFrame does not show the photos in this album. " +
        "Delete or archive them in Immich, or remove them from this album to bring them back.";

    private record KnownAlbum(string Name, Guid Id);

    // Album ids never change, so once found or created the id is kept for as long as the name stays.
    private volatile KnownAlbum? _known;
    private readonly SemaphoreSlim _resolveLock = new(1, 1);

    public string Name => string.IsNullOrWhiteSpace(generalSettings.ReviewAlbumName)
        ? DefaultName
        : generalSettings.ReviewAlbumName.Trim();

    public async Task<Guid?> FindIdAsync(CancellationToken ct = default)
    {
        if (!generalSettings.AllowFrameActions)
        {
            return null;
        }

        var name = Name;
        if (_known is { } known && known.Name == name)
        {
            return known.Id;
        }

        // Cached like the other library lookups, so a missing album costs one request per refresh interval.
        return await apiCache.GetOrAddAsync($"reviewAlbum_{name}", async () =>
        {
            try
            {
                return (await immichApi.FindOwnedAlbumByNameAsync(name, ct))?.Id;
            }
            catch (ImmichApiException ex)
            {
                logger.LogWarning("Could not look up the review album '{name}' in {url}, it is not excluded from the slideshow: {message}",
                    name.ForLog(), immichApi.BaseUrl.ForLog(), ex.Message.ForLog());
                return (Guid?)null;
            }
        });
    }

    /// <summary>The album's id, created if <paramref name="create"/> and missing. Throws <see cref="ImmichApiException"/>.</summary>
    public async Task<Guid?> ResolveIdAsync(bool create, CancellationToken ct = default)
    {
        var name = Name;
        if (_known is { } known && known.Name == name)
        {
            return known.Id;
        }

        await _resolveLock.WaitAsync(ct);
        try
        {
            if (_known is { } raced && raced.Name == name)
            {
                return raced.Id;
            }

            var album = await immichApi.FindOwnedAlbumByNameAsync(name, ct);
            if (album == null && create)
            {
                album = await immichApi.CreateAlbumAsync(name, Description, ct);
                logger.LogInformation("Created the review album '{name}' in {url}", name.ForLog(), immichApi.BaseUrl.ForLog());
            }

            if (album == null)
            {
                return null;
            }

            _known = new KnownAlbum(name, album.Id);
            return album.Id;
        }
        finally
        {
            _resolveLock.Release();
        }
    }

    /// <summary>Drops the remembered id, e.g. after the album was deleted in Immich.</summary>
    public void Forget() => _known = null;
}
