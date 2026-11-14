using System.IO;
using fluxel.Database.Extensions;
using fluxel.Models;
using fluxel.Services.Content.Components;
using Midori.API.Attributes;
using Midori.API.Components;

namespace fluxel.Services.Content.Controllers;

[Controller("/downloads")]
public class DownloadsController
{
    private readonly DatabaseContext database;
    private readonly IStorageProvider storage;

    public DownloadsController(DatabaseContext database, IStorageProvider storage)
    {
        this.database = database;
        this.storage = storage;
    }

    [Authenticated, HttpRoute("/mapsets/:id")]
    [ReturnsMime("application/zip")]
    public APIReturn<Stream> DownloadMapSet(long id)
    {
        if (!database.MapSets.TryFind(out var set, id))
            return Returns.NotFound("mapset");

        return new MemoryStream(storage.ReadBytes("fluxel", $"mapsets/{set.SHA256Hash}.zip"));
    }
}
