using ImmichFrame.Core.Immich;

namespace ImmichFrame.WebApi.Services;

public class LibraryAlbumDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public long AssetCount { get; set; }
    public bool Shared { get; set; }
}

public class LibraryPersonDto
{
    public Guid Id { get; set; }

    /// <summary>Empty for a face cluster nobody has named yet.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Null when the count was not fetched (unnamed people) or could not be fetched.</summary>
    public long? AssetCount { get; set; }

    public bool IsHidden { get; set; }
}

/// <summary>The albums and people of one Immich account, for picking them by name in the admin UI.</summary>
public class AccountLibraryDto
{
    public List<LibraryAlbumDto> Albums { get; set; } = new();
    public List<LibraryPersonDto> People { get; set; } = new();
}

/// <summary>
/// Loads an account's albums and people. Albums carry their asset count already; people need one
/// call each, so only named people are counted (unnamed face clusters can run into the thousands),
/// a few at a time, and a failed count leaves the person in the list without one.
/// </summary>
public static class AccountLibraryLoader
{
    public const int CountConcurrency = 8;

    public static async Task<AccountLibraryDto> LoadAsync(IImmichApi immichApi, CancellationToken ct = default)
    {
        var albumsTask = immichApi.GetAllAlbumsAsync(ct);
        var peopleTask = immichApi.GetAllPeopleAsync(ct);
        await Task.WhenAll(albumsTask, peopleTask);

        var albums = albumsTask.Result
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new LibraryAlbumDto { Id = a.Id, Name = a.Name, AssetCount = a.AssetCount, Shared = a.Shared })
            .ToList();

        var people = peopleTask.Result
            .OrderBy(p => string.IsNullOrWhiteSpace(p.Name)) // named first
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new LibraryPersonDto { Id = p.Id, Name = p.Name, IsHidden = p.IsHidden })
            .ToList();

        await Parallel.ForEachAsync(
            people.Where(p => !string.IsNullOrWhiteSpace(p.Name)),
            new ParallelOptions { MaxDegreeOfParallelism = CountConcurrency, CancellationToken = ct },
            async (person, token) =>
            {
                try
                {
                    person.AssetCount = await immichApi.GetPersonAssetCountAsync(person.Id, token);
                }
                catch (ImmichApiException)
                {
                    // Keep the person pickable without a count.
                }
            });

        return new AccountLibraryDto { Albums = albums, People = people };
    }
}
