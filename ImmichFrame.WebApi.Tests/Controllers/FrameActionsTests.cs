using System.Linq.Expressions;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ImmichFrame.Core.Interfaces;
using ImmichFrame.WebApi.Models;
using ImmichFrame.WebApi.Tests.Mocks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Kiota.Abstractions.Serialization;
using Moq;
using Moq.Protected;
using NUnit.Framework;
using Api = ImmichFrame.Core.Immich.Client.Models;

namespace ImmichFrame.WebApi.Tests.Controllers
{
    /// <summary>Like, unlike, dislike and undo from the frame: the endpoints that write to Immich.</summary>
    [TestFixture]
    public class FrameActionsTests
    {
        private WebApplicationFactory<Program> _factory;
        private Mock<HttpMessageHandler> _handler;
        private GeneralSettings _general;
        private List<(HttpMethod Method, string PathAndQuery, string? Body)> _requests;

        private readonly Guid _assetId = Guid.NewGuid();
        private readonly Guid _albumId = Guid.NewGuid();

        [SetUp]
        public void Setup()
        {
            _requests = new();
            _handler = new Mock<HttpMessageHandler>().WithServerVersion();
            _general = new GeneralSettings { AllowFrameActions = true, ReviewAlbumName = "To review" };
            // No review album until a test says otherwise (the slideshow search looks it up).
            RespondJson(HttpMethod.Get, "/api/albums", "[]");

            _factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    builder.ConfigureTestServices(services =>
                    {
                        services.UseMockHandler(_handler);

                        var serverSettings = new ServerSettings
                        {
                            GeneralSettingsImpl = _general,
                            AccountsImpl = new List<ServerAccountSettings>
                            {
                                new() { ImmichServerUrl = "http://mock-immich-server.com", ApiKey = "test-api-key" }
                            }
                        };

                        services.AddSingleton<ISettingsProvider>(new StaticSettingsProvider(serverSettings));
                        services.AddSingleton<IServerSettings>(serverSettings);
                        services.AddSingleton<IGeneralSettings>(_general);
                        services.AddSingleton<IClientSettings>(_general);
                    });
                });
        }

        [TearDown]
        public void TearDown() => _factory.Dispose();

        [Test]
        public async Task Config_TellsTheClientWhetherFrameActionsAreAllowed()
        {
            var client = _factory.CreateClient();

            var json = JsonNode.Parse(await client.GetStringAsync("/api/Config"))!;
            Assert.That((bool?)json["allowFrameActions"], Is.True);

            _general.AllowFrameActions = false;
            json = JsonNode.Parse(await client.GetStringAsync("/api/Config"))!;
            Assert.That((bool?)json["allowFrameActions"], Is.False);
        }

        [TestCase("POST", "Favorite")]
        [TestCase("DELETE", "Favorite")]
        [TestCase("POST", "Review")]
        [TestCase("DELETE", "Review")]
        public async Task Actions_WhenTurnedOff_Return403WithoutTouchingImmich(string method, string action)
        {
            await KnowAsset();
            _general.AllowFrameActions = false;
            var client = _factory.CreateClient();

            var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), $"/api/Asset/{_assetId}/{action}"));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            Assert.That((string?)problem["detail"], Does.Contain("AllowFrameActions"));
            Assert.That(_requests.Where(r => r.Method != HttpMethod.Get && !r.PathAndQuery.StartsWith("/api/search")), Is.Empty);
        }

        [TestCase("POST", true)]
        [TestCase("DELETE", false)]
        public async Task Favorite_SetsIsFavoriteInImmich(string method, bool expected)
        {
            await KnowAsset();
            RespondJson(HttpMethod.Patch, $"/api/assets/{_assetId}", await ImmichJson(Asset(_assetId)));
            var client = _factory.CreateClient();

            var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), $"/api/Asset/{_assetId}/Favorite"));

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var patch = _requests.Single(r => r.Method == HttpMethod.Patch);
            Assert.That((bool?)JsonNode.Parse(patch.Body!)!["isFavorite"], Is.EqualTo(expected));
        }

        [Test]
        public async Task Favorite_ImmichRefuses_Returns502WithImmichsReason()
        {
            // What Immich answers for an asset the account does not own (e.g. from a shared album).
            await KnowAsset();
            Respond(HttpMethod.Patch, $"/api/assets/{_assetId}", () => new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("{\"message\":\"Not found or no asset.update access\",\"error\":\"Bad Request\",\"statusCode\":400}",
                    Encoding.UTF8, "application/json")
            });
            var client = _factory.CreateClient();

            var response = await client.PostAsync($"/api/Asset/{_assetId}/Favorite", null);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
            var detail = (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["detail"];
            Assert.That(detail, Does.Contain("Not found or no asset.update access"));
            Assert.That(detail, Does.Contain("asset.update permission"));
        }

        [Test]
        public async Task Favorite_UnknownAsset_Returns404()
        {
            var client = _factory.CreateClient();

            var response = await client.PostAsync($"/api/Asset/{Guid.NewGuid()}/Favorite", null);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        [Test]
        public async Task Review_MissingAlbum_IsCreatedAndTheAssetLeavesRotation()
        {
            await KnowAsset();
            RespondJson(HttpMethod.Get, "/api/albums", "[]");
            RespondJson(HttpMethod.Post, "/api/albums", await ImmichJson(Album(_albumId, "To review")));
            RespondJson(HttpMethod.Put, $"/api/albums/{_albumId}/assets",
                await ImmichJson(new[] { new Api.BulkIdResponseDto { Id = _assetId, Success = true } }));
            var client = _factory.CreateClient();

            var response = await client.PostAsync($"/api/Asset/{_assetId}/Review", null);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var lookup = _requests.First(r => r.Method == HttpMethod.Get && r.PathAndQuery.StartsWith("/api/albums?"));
            Assert.That(lookup.PathAndQuery, Does.Contain("name=To%20review").And.Contain("isOwned=true"));
            var create = _requests.Single(r => r.Method == HttpMethod.Post && r.PathAndQuery == "/api/albums");
            Assert.That((string?)JsonNode.Parse(create.Body!)!["albumName"], Is.EqualTo("To review"));
            var add = _requests.Single(r => r.Method == HttpMethod.Put);
            Assert.That((string?)JsonNode.Parse(add.Body!)!["ids"]![0], Is.EqualTo(_assetId.ToString()));

            // Immich still returns the asset here (as a cached pool would): the frame filters it out,
            // and asks Immich to leave out the review album from now on.
            _requests.Clear();
            var assets = JsonNode.Parse(await client.GetStringAsync("/api/Asset"))!.AsArray();
            Assert.That(assets, Is.Empty);
            var search = _requests.First(r => r.PathAndQuery == "/api/search/random");
            Assert.That((string?)JsonNode.Parse(search.Body!)!["filter"]!["albumIds"]!["none"]![0], Is.EqualTo(_albumId.ToString()));
        }

        [Test]
        public async Task Review_ExistingAlbum_IsReused()
        {
            await KnowAsset();
            RespondJson(HttpMethod.Get, "/api/albums", await ImmichJson(new[] { Album(_albumId, "To review") }));
            RespondJson(HttpMethod.Put, $"/api/albums/{_albumId}/assets",
                await ImmichJson(new[] { new Api.BulkIdResponseDto { Id = _assetId, Success = false, Error = Api.BulkIdErrorReason.Duplicate } }));
            var client = _factory.CreateClient();

            var response = await client.PostAsync($"/api/Asset/{_assetId}/Review", null);

            // Already in the album counts as done.
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(_requests.Where(r => r.Method == HttpMethod.Post && r.PathAndQuery == "/api/albums"), Is.Empty);
        }

        [Test]
        public async Task Review_NoPermission_Returns502AndKeepsShowingTheAsset()
        {
            await KnowAsset();
            RespondJson(HttpMethod.Get, "/api/albums", await ImmichJson(new[] { Album(_albumId, "To review") }));
            RespondJson(HttpMethod.Put, $"/api/albums/{_albumId}/assets",
                await ImmichJson(new[] { new Api.BulkIdResponseDto { Id = _assetId, Success = false, Error = Api.BulkIdErrorReason.No_permission } }));
            var client = _factory.CreateClient();

            var response = await client.PostAsync($"/api/Asset/{_assetId}/Review", null);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
            var detail = (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["detail"];
            Assert.That(detail, Does.Contain("no_permission").And.Contain("albumAsset.create"));
            var assets = JsonNode.Parse(await client.GetStringAsync("/api/Asset"))!.AsArray();
            Assert.That(assets, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task Unreview_RemovesFromAlbumAndTheAssetComesBack()
        {
            await KnowAsset();
            RespondJson(HttpMethod.Get, "/api/albums", await ImmichJson(new[] { Album(_albumId, "To review") }));
            RespondJson(HttpMethod.Put, $"/api/albums/{_albumId}/assets",
                await ImmichJson(new[] { new Api.BulkIdResponseDto { Id = _assetId, Success = true } }));
            RespondJson(HttpMethod.Delete, $"/api/albums/{_albumId}/assets",
                await ImmichJson(new[] { new Api.BulkIdResponseDto { Id = _assetId, Success = true } }));
            var client = _factory.CreateClient();
            (await client.PostAsync($"/api/Asset/{_assetId}/Review", null)).EnsureSuccessStatusCode();
            Assert.That(JsonNode.Parse(await client.GetStringAsync("/api/Asset"))!.AsArray(), Is.Empty);

            var response = await client.DeleteAsync($"/api/Asset/{_assetId}/Review");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var remove = _requests.Single(r => r.Method == HttpMethod.Delete);
            Assert.That((string?)JsonNode.Parse(remove.Body!)!["ids"]![0], Is.EqualTo(_assetId.ToString()));
            // Immich would now leave the asset in the search again; the frame no longer filters it.
            Assert.That(JsonNode.Parse(await client.GetStringAsync("/api/Asset"))!.AsArray(), Has.Count.EqualTo(1));
        }

        [Test]
        public async Task Unreview_NoAlbum_IsANoOp()
        {
            await KnowAsset();
            RespondJson(HttpMethod.Get, "/api/albums", "[]");
            var client = _factory.CreateClient();

            var response = await client.DeleteAsync($"/api/Asset/{_assetId}/Review");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(_requests.Where(r => r.Method == HttpMethod.Delete || r.PathAndQuery == "/api/albums"), Is.Empty);
        }

        // Lookups by id only work for assets the frame handed out: serve the asset once via /api/Asset.
        private async Task KnowAsset()
        {
            RespondJson(HttpMethod.Post, "/api/search/statistics", await ImmichJson(new Api.SearchStatisticsResponseDto { Total = 1 }));
            RespondJson(HttpMethod.Post, "/api/search/random", await ImmichJson(new[] { Asset(_assetId) }));
            var client = _factory.CreateClient();
            (await client.GetAsync("/api/Asset")).EnsureSuccessStatusCode();
        }

        private void RespondJson(HttpMethod method, string path, string json) =>
            Respond(method, path, () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });

        private void Respond(HttpMethod method, string path, Func<HttpResponseMessage> response)
        {
            Expression<Func<HttpRequestMessage, bool>> match = req =>
                req.Method == method && req.RequestUri!.AbsolutePath == path;
            _handler.Protected()
                .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.Is(match), ItExpr.IsAny<CancellationToken>())
                .Callback<HttpRequestMessage, CancellationToken>((req, _) => _requests.Add((
                    req.Method,
                    req.RequestUri!.PathAndQuery,
                    req.Content?.ReadAsStringAsync().GetAwaiter().GetResult())))
                .ReturnsAsync(response);
        }

        private static Task<string> ImmichJson<T>(T value) where T : IParsable =>
            KiotaJsonSerializer.SerializeAsStringAsync(value);

        private static Task<string> ImmichJson<T>(IEnumerable<T> values) where T : IParsable =>
            KiotaJsonSerializer.SerializeAsStringAsync(values);

        private static Api.AlbumResponseDto Album(Guid id, string name) => new()
        {
            Id = id,
            AlbumName = name,
            AssetCount = 0,
            Shared = false
        };

        private static Api.AssetResponseDto Asset(Guid id)
        {
            var timestamp = DateTimeOffset.Parse("2023-10-26T10:00:00Z");
            return new Api.AssetResponseDto
            {
                Id = id,
                OwnerId = Guid.NewGuid(),
                Type = Api.AssetTypeEnum.IMAGE,
                OriginalPath = "/path/to/image.jpg",
                OriginalFileName = "image.jpg",
                Checksum = "testchecksum",
                Visibility = Api.AssetVisibility.Timeline,
                IsFavorite = false,
                FileCreatedAt = timestamp,
                FileModifiedAt = timestamp,
                LocalDateTime = timestamp,
                CreatedAt = timestamp,
                UpdatedAt = timestamp,
            };
        }
    }
}
