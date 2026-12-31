using ImmichFrame.Core.Models;


namespace ImmichFrame.Core.Interfaces
{
    public interface IImmichFrameLogic
    {
        public Task<AssetResponseDto?> GetNextAsset();
        public Task<IEnumerable<AssetResponseDto>> GetAssets();
        public Task<AssetResponseDto> GetAssetInfoById(Guid assetId);
        public Task<IEnumerable<AssetFaceResponseDto>> GetAssetFacesById(Guid assetId);
        public Task<IEnumerable<AlbumResponseDto>> GetAlbumInfoById(Guid assetId);
        public Task<AssetResponse> GetAsset(Guid id, AssetTypeEnum? assetType = null, string? rangeHeader = null);
        public Task<long> GetTotalAssets();
        public Task SendWebhookNotification(IWebhookNotification notification);

        /// <summary>Likes (Immich favorite) or unlikes an asset in its account.</summary>
        /// <exception cref="Exceptions.FrameActionException">Immich refused.</exception>
        public Task SetFavorite(Guid assetId, bool isFavorite);

        /// <summary>Dislikes an asset: adds it to its account's review album and stops showing it.</summary>
        /// <exception cref="Exceptions.FrameActionException">Immich refused.</exception>
        public Task AddToReviewAlbum(Guid assetId);

        /// <summary>Undoes a dislike: removes the asset from the review album.</summary>
        /// <exception cref="Exceptions.FrameActionException">Immich refused.</exception>
        public Task RemoveFromReviewAlbum(Guid assetId);
    }

    public interface IAccountImmichFrameLogic : IImmichFrameLogic
    {
        public IAccountSettings AccountSettings { get; }

    }

    public interface IAccountSelectionStrategy
    {
        Task<(IAccountImmichFrameLogic, AssetResponseDto)?> GetNextAsset();
        Task<IEnumerable<(IAccountImmichFrameLogic, AssetResponseDto)>> GetAssets();
        T ForAsset<T>(Guid assetId, Func<IAccountImmichFrameLogic, T> f);
    }
}
