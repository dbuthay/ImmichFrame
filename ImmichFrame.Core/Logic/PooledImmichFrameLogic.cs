using ImmichFrame.Core.Exceptions;
using ImmichFrame.Core.Helpers;
using ImmichFrame.Core.Immich;
using ImmichFrame.Core.Interfaces;
using ImmichFrame.Core.Logic.Pool;
using ImmichFrame.Core.Models;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ImmichFrame.Core.Logic;

public class PooledImmichFrameLogic : IAccountImmichFrameLogic, IDisposable
{
    private readonly IGeneralSettings _generalSettings;
    private readonly IApiCache _apiCache;
    private readonly IAssetPool _pool;
    private readonly IImmichApi _immichApi;
    private readonly ReviewAlbum _reviewAlbum;
    private readonly RecentlyDislikedAssets _recentlyDisliked;
    private readonly ILogger<PooledImmichFrameLogic> _logger;
    private readonly string _downloadLocation = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ImageCache");

    public PooledImmichFrameLogic(IAccountSettings accountSettings, IGeneralSettings generalSettings,
        IHttpClientFactory httpClientFactory, RecentlyDislikedAssets recentlyDisliked, ILogger<PooledImmichFrameLogic> logger)
    {
        _generalSettings = generalSettings;
        _recentlyDisliked = recentlyDisliked;
        _logger = logger;

        var httpClient = httpClientFactory.CreateClient(ImmichApiHttpClientExtensions.ImmichApiAccountClient);
        AccountSettings = accountSettings;

        httpClient.UseApiKey(accountSettings.ApiKey);
        _immichApi = new ImmichApi(accountSettings.ImmichServerUrl, httpClient);

        _apiCache = new ApiCache(RefreshInterval(generalSettings.RefreshAlbumPeopleInterval));
        _reviewAlbum = new ReviewAlbum(_immichApi, generalSettings, _apiCache, logger);
        _pool = BuildPool(accountSettings);
    }

    private static TimeSpan RefreshInterval(int hours)
        => hours > 0 ? TimeSpan.FromHours(hours) : TimeSpan.FromMilliseconds(1);

    public IAccountSettings AccountSettings { get; }

    private IAssetPool BuildPool(IAccountSettings accountSettings)
    {
        var hasSource = accountSettings.ShowFavorites
            || (accountSettings.Albums?.Any() ?? false)
            || (accountSettings.People?.Any() ?? false)
            || (accountSettings.Tags?.Any() ?? false);

        // With every memory type switched off, treat memories as off rather than as an empty source.
        var showMemories = accountSettings.ShowMemories
            && (accountSettings.ShowOnThisDayMemories || accountSettings.ShowBirthdayMemories);

        var pools = new List<IAssetPool>();

        // Memories-only skips the library search. Every other case needs it.
        if (!showMemories || hasSource)
        {
            pools.Add(new AccountSearchPool(_apiCache, _immichApi, accountSettings, _reviewAlbum));
        }

        if (showMemories)
        {
            pools.Add(new MemoryAssetsPool(_immichApi, accountSettings));
        }

        return pools.Count == 1 ? pools[0] : new MultiAssetPool(pools);
    }

    // A few draws, so a disliked asset still in a pool's cache does not end the slideshow.
    private const int NextAssetAttempts = 5;

    public async Task<AssetResponseDto?> GetNextAsset()
    {
        for (var attempt = 0; attempt < NextAssetAttempts; attempt++)
        {
            var asset = (await _pool.GetAssets(1)).FirstOrDefault();
            if (asset == null || !_recentlyDisliked.Contains(asset.Id))
            {
                return asset;
            }
        }

        return null;
    }

    public async Task<IEnumerable<AssetResponseDto>> GetAssets()
    {
        return (await _pool.GetAssets(25)).Where(asset => !_recentlyDisliked.Contains(asset.Id)).ToList();
    }

    public async Task<AssetResponseDto> GetAssetInfoById(Guid assetId) => await _immichApi.GetAssetInfoAsync(assetId);

    public async Task<IEnumerable<AssetFaceResponseDto>> GetAssetFacesById(Guid assetId) => await _immichApi.GetFacesAsync(assetId);

    public async Task<IEnumerable<AlbumResponseDto>> GetAlbumInfoById(Guid assetId) => await _immichApi.GetAlbumsForAssetAsync(assetId);

    public async Task<long> GetTotalAssets() => await _pool.GetAssetCount();

    public async Task<AssetResponse> GetAsset(Guid id, AssetTypeEnum? assetType = null, string? rangeHeader = null)
    {
        if (!assetType.HasValue)
        {
            var assetInfo = await _immichApi.GetAssetInfoAsync(id);
            assetType = assetInfo.Type;
        }

        if (assetType == AssetTypeEnum.Image)
        {
            var (fileName, contentType, fileStream) = await GetImageAsset(id);
            return new AssetResponse
            {
                FileName = fileName,
                ContentType = contentType,
                FileStream = fileStream,
                ContentRange = null,
                IsPartial = false,
                Owner = null,
                ContentLength = null
            };
        }

        if (assetType == AssetTypeEnum.Video)
        {
            return await GetVideoAsset(id, rangeHeader);
        }

        throw new AssetNotFoundException($"Asset {id} is not a supported media type ({assetType}).");
    }
    private async Task<(string fileName, string ContentType, Stream fileStream)> GetImageAsset(Guid id)
    {
        if (_generalSettings.DownloadImages)
        {
            if (!Directory.Exists(_downloadLocation))
            {
                Directory.CreateDirectory(_downloadLocation);
            }

            var file = Directory.GetFiles(_downloadLocation)
                .FirstOrDefault(x => Path.GetFileNameWithoutExtension(x) == id.ToString());

            if (!string.IsNullOrWhiteSpace(file))
            {
                if (_generalSettings.RenewImagesDuration > (DateTime.UtcNow - File.GetCreationTimeUtc(file)).Days)
                {
                    var fs = File.OpenRead(file);

                    var ex = Path.GetExtension(file).TrimStart('.');

                    return (Path.GetFileName(file), $"image/{ex}", fs);
                }

                File.Delete(file);
            }
        }

        // The preview with Immich's edits (crop, rotation) applied, see #680.
        var data = await _immichApi.GetAssetPreviewAsync(id);

        var contentType = data.ContentType ?? "";

        var ext = contentType.ToLower() == "image/webp" ? "webp" : "jpeg";
        var fileName = $"{id}.{ext}";

        if (_generalSettings.DownloadImages)
        {
            var filePath = Path.Combine(_downloadLocation, fileName);

            // save to folder
            var fs = File.Create(filePath);
            using (data)
            {
                await data.Stream.CopyToAsync(fs);
            }
            fs.Position = 0;
            return (Path.GetFileName(filePath), contentType, fs);
        }

        return (fileName, contentType, data.Stream);
    }

    private async Task<AssetResponse> GetVideoAsset(Guid id, string? rangeHeader = null)
    {
        var videoResponse = await _immichApi.PlayAssetVideoAsync(id, rangeHeader);

        return new AssetResponse
        {
            FileName = $"{id}.mp4",
            ContentType = videoResponse.ContentType ?? "video/mp4",
            FileStream = videoResponse.Stream,
            ContentRange = videoResponse.ContentRange,
            IsPartial = videoResponse.StatusCode == 206,
            Owner = videoResponse,
            ContentLength = videoResponse.ContentLength
        };
    }
    public async Task SendWebhookNotification(IWebhookNotification notification) =>
        await WebhookHelper.SendWebhookNotification(notification, _generalSettings.Webhook);

    public async Task SetFavorite(Guid assetId, bool isFavorite)
    {
        try
        {
            await _immichApi.SetFavoriteAsync(assetId, isFavorite);
        }
        catch (ImmichApiException ex)
        {
            throw new FrameActionException(
                $"Immich refused to {(isFavorite ? "like" : "unlike")} this photo{ImmichReason(ex)}. " +
                "Only the photo's owner can change its favorite (not people it is shared with), " +
                "and the API key needs the asset.update permission.", ex);
        }
    }

    public async Task AddToReviewAlbum(Guid assetId)
    {
        const string permissions = "The API key needs the album.read, album.create and albumAsset.create permissions.";
        try
        {
            var albumId = (await _reviewAlbum.ResolveIdAsync(create: true))!.Value;
            IReadOnlyList<ImmichBulkIdResult> results;
            try
            {
                results = await _immichApi.AddAssetsToAlbumAsync(albumId, [assetId]);
            }
            catch (ImmichApiException ex) when (ex.StatusCode is 400 or 404)
            {
                // The remembered album may have been deleted in Immich: look it up (or create it) again, once.
                _logger.LogDebug("Adding to review album {albumId} failed ({message}), resolving the album again", albumId, ex.Message.ForLog());
                _reviewAlbum.Forget();
                albumId = (await _reviewAlbum.ResolveIdAsync(create: true))!.Value;
                results = await _immichApi.AddAssetsToAlbumAsync(albumId, [assetId]);
            }

            // "duplicate": already in the album, which is what was asked for.
            if (results.FirstOrDefault(r => r.Id == assetId) is { Success: false } failed && failed.Error != "duplicate")
            {
                throw new FrameActionException(
                    $"Immich refused to add this photo to the album \"{_reviewAlbum.Name}\" ({failed.ErrorMessage ?? failed.Error}). {permissions}");
            }
        }
        catch (ImmichApiException ex)
        {
            throw new FrameActionException(
                $"Immich refused to add this photo to the album \"{_reviewAlbum.Name}\"{ImmichReason(ex)}. {permissions}", ex);
        }

        _recentlyDisliked.Add(assetId);
    }

    public async Task RemoveFromReviewAlbum(Guid assetId)
    {
        const string permissions = "The API key needs the album.read and albumAsset.delete permissions.";
        try
        {
            if (await _reviewAlbum.ResolveIdAsync(create: false) is { } albumId)
            {
                var results = await _immichApi.RemoveAssetsFromAlbumAsync(albumId, [assetId]);

                // "not_found": not in the album (anymore), which is what was asked for.
                if (results.FirstOrDefault(r => r.Id == assetId) is { Success: false } failed && failed.Error != "not_found")
                {
                    throw new FrameActionException(
                        $"Immich refused to remove this photo from the album \"{_reviewAlbum.Name}\" ({failed.ErrorMessage ?? failed.Error}). {permissions}");
                }
            }
        }
        catch (ImmichApiException ex)
        {
            throw new FrameActionException(
                $"Immich refused to remove this photo from the album \"{_reviewAlbum.Name}\"{ImmichReason(ex)}. {permissions}", ex);
        }

        _recentlyDisliked.Remove(assetId);
    }

    // Immich's own explanation, e.g. " (Immich: Not found or no asset.update access)".
    private static string ImmichReason(ImmichApiException ex)
    {
        string? message = null;
        if (!string.IsNullOrEmpty(ex.Response))
        {
            try
            {
                message = JsonNode.Parse(ex.Response)?["message"] switch
                {
                    JsonValue value when value.TryGetValue<string>(out var text) => text,
                    JsonArray messages => string.Join("; ", messages.Select(m => m?.ToString())),
                    _ => null
                };
            }
            catch (JsonException)
            {
                // Not JSON, e.g. a proxy's error page: the status code has to do.
            }
        }

        return message != null
            ? $" (HTTP {ex.StatusCode}: {message})"
            : ex.StatusCode > 0 ? $" (HTTP {ex.StatusCode})" : string.Empty;
    }

    public override string ToString() => $"Account Pool [{_immichApi.BaseUrl}]";

    public void Dispose() => (_apiCache as IDisposable)?.Dispose();
}
