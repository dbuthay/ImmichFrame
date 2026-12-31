using ImmichFrame.Core.Immich.Client;
using ImmichFrame.Core.Immich.Client.Models;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Http.HttpClientLibrary;
using AlbumResponseDto = ImmichFrame.Core.Models.AlbumResponseDto;
using AssetFaceResponseDto = ImmichFrame.Core.Models.AssetFaceResponseDto;
using AssetResponseDto = ImmichFrame.Core.Models.AssetResponseDto;
using TagResponseDto = ImmichFrame.Core.Models.TagResponseDto;

namespace ImmichFrame.Core.Immich;

/// <summary>
/// <see cref="IImmichApi"/> on top of the Kiota-generated <see cref="ImmichApiClient"/>.
/// </summary>
/// <remarks>
/// Kiota builds the requests (URL templates, query parameters, request bodies) and parses the JSON.
/// The responses go through a <see cref="NativeResponseHandler"/> so this class sees status code,
/// headers and body: Kiota's own error handling drops the body, and binary endpoints need the headers.
/// The <see cref="HttpClient"/> is used as given (no Kiota middleware), so it keeps the API key header
/// and the no-redirect policy of <see cref="Helpers.ImmichApiHttpClientExtensions"/>.
/// </remarks>
public class ImmichApi : IImmichApi
{
    private readonly ImmichApiClient _client;

    public ImmichApi(string serverUrl, HttpClient httpClient)
    {
        BaseUrl = serverUrl.TrimEnd('/') + "/api";
        var adapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: httpClient)
        {
            BaseUrl = BaseUrl
        };
        _client = new ImmichApiClient(adapter);
    }

    public string BaseUrl { get; }

    public async Task<ImmichServerVersion> GetServerVersionAsync(CancellationToken ct = default)
    {
        var version = await GetJsonAsync("GET /server/version", ServerVersionResponseDto.CreateFromDiscriminatorValue,
            o => _client.Server.Version.GetAsync(c => c.Options.Add(o), ct), ct);
        return version.ToModel();
    }

    public async Task<AssetResponseDto> GetAssetInfoAsync(Guid id, CancellationToken ct = default)
    {
        var asset = await GetJsonAsync($"GET /assets/{id}", Client.Models.AssetResponseDto.CreateFromDiscriminatorValue,
            o => _client.Assets[id].GetAsync(c => c.Options.Add(o), ct), ct);
        return asset.ToModel();
    }

    public async Task<IReadOnlyList<AssetFaceResponseDto>> GetFacesAsync(Guid assetId, CancellationToken ct = default)
    {
        var faces = await GetJsonListAsync("GET /faces", Client.Models.AssetFaceResponseDto.CreateFromDiscriminatorValue,
            o => _client.Faces.GetAsync(c =>
            {
                c.QueryParameters.Id = assetId;
                c.Options.Add(o);
            }, ct), ct);
        return faces.Select(f => f.ToModel()).ToList();
    }

    public async Task<IReadOnlyList<AlbumResponseDto>> GetAlbumsForAssetAsync(Guid assetId, CancellationToken ct = default)
    {
        var albums = await GetJsonListAsync("GET /albums", Client.Models.AlbumResponseDto.CreateFromDiscriminatorValue,
            o => _client.Albums.GetAsync(c =>
            {
                c.QueryParameters.AssetId = assetId;
                c.Options.Add(o);
            }, ct), ct);
        return albums.Select(a => a.ToModel()).ToList();
    }

    public async Task<IReadOnlyList<TagResponseDto>> GetAllTagsAsync(CancellationToken ct = default)
    {
        var tags = await GetJsonListAsync("GET /tags", Client.Models.TagResponseDto.CreateFromDiscriminatorValue,
            o => _client.Tags.GetAsync(c => c.Options.Add(o), ct), ct);
        return tags.Select(t => t.ToModel()).ToList();
    }

    public async Task<IReadOnlyList<ImmichAlbumSummary>> GetAllAlbumsAsync(CancellationToken ct = default)
    {
        // No filter: Immich then lists the albums the user owns plus those shared with them.
        var albums = await GetJsonListAsync("GET /albums", Client.Models.AlbumResponseDto.CreateFromDiscriminatorValue,
            o => _client.Albums.GetAsync(c => c.Options.Add(o), ct), ct);
        return albums.Select(a => a.ToSummary()).ToList();
    }

    public async Task<IReadOnlyList<ImmichPersonSummary>> GetAllPeopleAsync(CancellationToken ct = default)
    {
        const int pageSize = 1000; // Immich's maximum
        var people = new List<ImmichPersonSummary>();
        for (var page = 1; ; page++)
        {
            var current = page;
            var response = await GetJsonAsync($"GET /people?page={current}", PeopleResponseDto.CreateFromDiscriminatorValue,
                o => _client.People.GetAsync(c =>
                {
                    c.QueryParameters.Page = current;
                    c.QueryParameters.Size = pageSize;
                    c.QueryParameters.WithHidden = true;
                    c.Options.Add(o);
                }, ct), ct);

            var batch = response.People ?? [];
            people.AddRange(batch.Select(p => p.ToSummary()));
            if (response.HasNextPage != true || batch.Count == 0)
            {
                return people;
            }
        }
    }

    public async Task<long> GetPersonAssetCountAsync(Guid personId, CancellationToken ct = default)
    {
        var statistics = await GetJsonAsync($"GET /people/{personId}/statistics", PersonStatisticsResponseDto.CreateFromDiscriminatorValue,
            o => _client.People[personId].Statistics.GetAsync(c => c.Options.Add(o), ct), ct);
        return statistics.Assets ?? 0;
    }

    public async Task<IReadOnlyList<AssetResponseDto>> SearchRandomAsync(RandomSearchDto request, CancellationToken ct = default)
    {
        var assets = await GetJsonListAsync("POST /search/random", Client.Models.AssetResponseDto.CreateFromDiscriminatorValue,
            o => _client.Search.Random.PostAsync(request, c => c.Options.Add(o), ct), ct);
        return assets.Select(a => a.ToModel()).ToList();
    }

    public async Task<long> CountAssetsAsync(StatisticsSearchDto request, CancellationToken ct = default)
    {
        var statistics = await GetJsonAsync("POST /search/statistics", SearchStatisticsResponseDto.CreateFromDiscriminatorValue,
            o => _client.Search.Statistics.PostAsync(request, c => c.Options.Add(o), ct), ct);
        return statistics.Total ?? 0;
    }

    public async Task<IReadOnlyList<ImmichMemory>> SearchMemoriesAsync(DateOnly day, MemoryType type, CancellationToken ct = default)
    {
        var memories = await GetJsonListAsync("GET /memories", MemoryResponseDto.CreateFromDiscriminatorValue,
            o => _client.Memories.GetAsync(c =>
            {
                c.QueryParameters.For = new Date(day.Year, day.Month, day.Day);
                c.QueryParameters.Type = type;
                c.Options.Add(o);
            }, ct), ct);
        return memories.Select(m => m.ToModel()).ToList();
    }

    public async Task<ImmichFileResponse> GetAssetPreviewAsync(Guid id, CancellationToken ct = default)
    {
        var response = await SendAsync($"GET /assets/{id}/thumbnail",
            o => _client.Assets[id].Thumbnail.GetAsync(c =>
            {
                // edited: the version with Immich's crop or rotation applied (#680). Immich falls back
                // to the original when an asset has no edits.
                c.QueryParameters.Edited = true;
                c.QueryParameters.Size = AssetMediaSize.Preview;
                c.Options.Add(o);
            }, ct));
        return await ToFileResponseAsync(response, ct);
    }

    public async Task<ImmichFileResponse> PlayAssetVideoAsync(Guid id, string? rangeHeader = null, CancellationToken ct = default)
    {
        var response = await SendAsync($"GET /assets/{id}/video/playback",
            o => _client.Assets[id].Video.Playback.GetAsync(c =>
            {
                if (!string.IsNullOrEmpty(rangeHeader))
                {
                    c.Headers.Add("Range", rangeHeader);
                }

                c.Options.Add(o);
            }, ct));
        return await ToFileResponseAsync(response, ct);
    }

    public async Task<AssetResponseDto> SetFavoriteAsync(Guid id, bool isFavorite, CancellationToken ct = default)
    {
        var asset = await GetJsonAsync($"PATCH /assets/{id}", Client.Models.AssetResponseDto.CreateFromDiscriminatorValue,
            o => _client.Assets[id].PatchAsync(new UpdateAssetDto { IsFavorite = isFavorite }, c => c.Options.Add(o), ct), ct);
        return asset.ToModel();
    }

    public async Task<ImmichAlbumSummary?> FindOwnedAlbumByNameAsync(string name, CancellationToken ct = default)
    {
        var albums = await GetJsonListAsync("GET /albums", Client.Models.AlbumResponseDto.CreateFromDiscriminatorValue,
            o => _client.Albums.GetAsync(c =>
            {
                c.QueryParameters.Name = name; // exact match
                c.QueryParameters.IsOwned = true;
                c.Options.Add(o);
            }, ct), ct);
        // Match again in case a server ignores the filter and lists every album.
        return albums.Select(a => a.ToSummary()).FirstOrDefault(a => a.Name == name);
    }

    public async Task<ImmichAlbumSummary> CreateAlbumAsync(string name, string? description = null, CancellationToken ct = default)
    {
        var album = await GetJsonAsync("POST /albums", Client.Models.AlbumResponseDto.CreateFromDiscriminatorValue,
            o => _client.Albums.PostAsync(new CreateAlbumDto { AlbumName = name, Description = description },
                c => c.Options.Add(o), ct), ct);
        return album.ToSummary();
    }

    public async Task<IReadOnlyList<ImmichBulkIdResult>> AddAssetsToAlbumAsync(Guid albumId, IEnumerable<Guid> assetIds,
        CancellationToken ct = default)
    {
        var results = await GetJsonListAsync($"PUT /albums/{albumId}/assets", BulkIdResponseDto.CreateFromDiscriminatorValue,
            o => _client.Albums[albumId].Assets.PutAsync(BulkIds(assetIds), c => c.Options.Add(o), ct), ct);
        return results.Select(r => r.ToModel()).ToList();
    }

    public async Task<IReadOnlyList<ImmichBulkIdResult>> RemoveAssetsFromAlbumAsync(Guid albumId, IEnumerable<Guid> assetIds,
        CancellationToken ct = default)
    {
        var results = await GetJsonListAsync($"DELETE /albums/{albumId}/assets", BulkIdResponseDto.CreateFromDiscriminatorValue,
            o => _client.Albums[albumId].Assets.DeleteAsync(BulkIds(assetIds), c => c.Options.Add(o), ct), ct);
        return results.Select(r => r.ToModel()).ToList();
    }

    private static BulkIdsDto BulkIds(IEnumerable<Guid> ids) => new() { Ids = ids.Select(id => (Guid?)id).ToList() };

    /// <summary>
    /// Runs a generated request with a <see cref="NativeResponseHandler"/> and returns the raw response.
    /// The caller owns (and disposes) a successful response.
    /// </summary>
    private static async Task<HttpResponseMessage> SendAsync(string operation, Func<ResponseHandlerOption, Task> send)
    {
        var handler = new NativeResponseHandler();
        await send(new ResponseHandlerOption { ResponseHandler = handler }).ConfigureAwait(false);

        if (handler.Value is not HttpResponseMessage response)
        {
            throw new ImmichApiException(operation, 0, null, $"Immich sent no response for {operation}.");
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            throw new ImmichApiException(operation, (int)response.StatusCode, string.IsNullOrEmpty(body) ? null : body);
        }
    }

    private static async Task<T> GetJsonAsync<T>(string operation, ParsableFactory<T> factory,
        Func<ResponseHandlerOption, Task> send, CancellationToken ct) where T : IParsable
    {
        using var response = await SendAsync(operation, send);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await KiotaJsonSerializer.DeserializeAsync(stream, factory, ct)
            ?? throw new ImmichApiException(operation, (int)response.StatusCode, null, $"Immich sent an empty response for {operation}.");
    }

    private static async Task<IEnumerable<T>> GetJsonListAsync<T>(string operation, ParsableFactory<T> factory,
        Func<ResponseHandlerOption, Task> send, CancellationToken ct) where T : IParsable
    {
        using var response = await SendAsync(operation, send);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return (await KiotaJsonSerializer.DeserializeCollectionAsync(stream, factory, ct)).ToList();
    }

    private static async Task<ImmichFileResponse> ToFileResponseAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var headers = response.Content.Headers;
        var stream = await response.Content.ReadAsStreamAsync(ct);
        return new ImmichFileResponse(
            (int)response.StatusCode,
            stream,
            headers.ContentType?.MediaType,
            headers.ContentRange?.ToString(),
            headers.ContentLength,
            owner: response);
    }
}
