using ImmichFrame.Core.Helpers;
using ImmichFrame.Core.Immich;
using ImmichFrame.Core.Immich.Client.Models;
using ImmichFrame.Core.Interfaces;
using ImmichFrame.Core.Logic;
using AssetResponseDto = ImmichFrame.Core.Models.AssetResponseDto;

namespace ImmichFrame.Core.Logic.Pool;

/// <param name="reviewAlbum">When given, its album is left out of the search like an excluded album.</param>
public class AccountSearchPool(IApiCache apiCache, IImmichApi immichApi, IAccountSettings accountSettings,
    IReviewAlbum? reviewAlbum = null) : IAssetPool
{
    public async Task<long> GetAssetCount(CancellationToken ct = default)
    {
        var tagIds = await ResolveTagIds(ct);
        if (SearchFilters.HasConfiguredSource(accountSettings) && !SearchFilters.HasMatchingBranch(accountSettings, tagIds))
        {
            return 0;
        }

        var filter = SearchFilters.ForAccount(accountSettings, tagIds, await AlsoExcludedAlbums(ct));
        return await apiCache.GetOrAddAsync("stats", () =>
            immichApi.CountAssetsAsync(new StatisticsSearchDto { Filter = filter }, ct));
    }

    public async Task<IEnumerable<AssetResponseDto>> GetAssets(int requested, CancellationToken ct = default)
    {
        var tagIds = await ResolveTagIds(ct);
        if (SearchFilters.HasConfiguredSource(accountSettings) && !SearchFilters.HasMatchingBranch(accountSettings, tagIds))
        {
            return [];
        }

        return await immichApi.SearchRandomAsync(new RandomSearchDto
        {
            Size = requested,
            WithExif = true,
            WithPeople = true,
            Filter = SearchFilters.ForAccount(accountSettings, tagIds, await AlsoExcludedAlbums(ct))
        }, ct);
    }

    private async Task<IReadOnlyCollection<Guid>> AlsoExcludedAlbums(CancellationToken ct)
        => reviewAlbum != null && await reviewAlbum.FindIdAsync(ct) is { } id ? [id] : [];

    private async Task<IReadOnlyList<Guid>> ResolveTagIds(CancellationToken ct)
    {
        if (accountSettings.Tags is not { Count: > 0 } values)
        {
            return [];
        }

        var allTags = await apiCache.GetOrAddAsync($"allTags_{accountSettings.ImmichServerUrl}",
            () => immichApi.GetAllTagsAsync(ct));
        var tagValueToTag = allTags.ToDictionary(t => t.Value);
        return values
            .Where(tagValueToTag.ContainsKey)
            .Select(value => tagValueToTag[value].Id)
            .ToList();
    }
}
