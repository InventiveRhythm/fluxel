using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using fluxel.Components;
using fluxel.Components.IPC;
using fluxel.Config;
using fluxel.Models;
using fluxel.Models.Maps;
using fluxel.Models.Maps.Flags;
using fluxel.Models.Users;
using fluxel.Models.Users.Flags;
using fluxel.Services.Content.Components;
using fluxel.Services.Content.Extensions;
using fluxel.Services.Content.Utils;
using fluxel.Utils;
using fluXis.IO;
using fluXis.Modes;
using fluXis.Online.API.Models.Maps;
using fluXis.Replays;
using fluXis.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Midori.API.Attributes;
using Midori.API.Components;
using Midori.Logging;
using Midori.Networking;
using Midori.Utils;
using osu.Framework.Extensions;
using osu.Framework.Extensions.EnumExtensions;
using StackExchange.Redis;

namespace fluxel.Services.Content.Controllers;

[Controller("/uploads")]
public class UploadsController
{
    private readonly IStorageProvider storage;
    private readonly ModelTranslator translator;
    private readonly DatabaseContext database;
    private readonly GameModeManager modes;
    private readonly AssetResizer resizer;
    private readonly ServerConfig config;
    private readonly Valkey? valkey;

    public UploadsController(DatabaseContext database, ServerConfig config, IStorageProvider storage, GameModeManager modes, ModelTranslator translator, AssetResizer resizer, Valkey? valkey = null)
    {
        this.database = database;
        this.config = config;
        this.storage = storage;
        this.modes = modes;
        this.translator = translator;
        this.resizer = resizer;
        this.valkey = valkey;
    }

    [Authenticated, HttpRoute("/assets/:type", APIMethod.Post)]
    public APIReturn<string> UploadAsset(User auth, string type, [Source(ParameterSource.Form)] Stream file)
    {
        var limit = type switch
        {
            "profile" => Content.MAX_IMAGE_SIZE,
            "replay" => Content.MAX_REPLAY_SIZE,
            _ => -1
        };

        if (limit < 0)
            return Returns.Message(HttpStatusCode.BadRequest, "Invalid asset type.");

        if (file.Length > limit)
            return Returns.Message(HttpStatusCode.BadRequest, $"Uploaded file exceeds the size limit. ({limit / 1024 / 1024:0.##}MB)");

        var key = RandomizeUtils.GenerateRandomString(32);
        var bytes = file.ReadAllRemainingBytesToArray();
        file.Dispose();

        var hashes = new List<HashEntry>
        {
            new("type", type),
            new("time", DateTime.UtcNow.ToUnixSeconds()),
            new("user", auth.ID),
            new("hash", MapUtils.GetHash(bytes))
        };

        switch (type)
        {
            case "profile" when !bytes.IsImage():
                return Returns.Message(HttpStatusCode.BadRequest, "Uploaded file is not a valid image.");

            case "profile" when bytes.IsGif():
                hashes.Add(new HashEntry("animated", true));
                break;

            case "replay":
                try
                {
                    var str = Encoding.UTF8.GetString(bytes);
                    var parsed = str.Deserialize<Replay>();
                    if (parsed?.Frames.Count < 1) throw new InvalidDataException();
                }
                catch
                {
                    return Returns.Message(HttpStatusCode.BadRequest, "Uploaded file is not a valid replay.");
                }

                break;
        }

        storage.WriteBytes("uploads", key, bytes);
        valkey?.Database.HashSet($"uploads:{key}", [.. hashes]);

        return key;
    }

    [Authenticated, HttpRoute("/mapsets", APIMethod.Post)]
    public APIReturn<APIMapSet> UploadMapSet(
        User auth,
        [Source(ParameterSource.Form)] Stream file
    )
    {
        if (auth.BanFlags.HasFlagFast(UserBanFlag.UploadBan))
            return Returns.Message(HttpStatusCode.Forbidden, "You are banned from uploading mapsets");

        Logger.Log("Checking user limits...", level: LogLevel.Debug);

        var limit = database.Users.GetUploadLimit(
            auth.ID,
            database,
            config.Limits.MaxMapSets,
            config.Limits.IncreasePerPure,
            config.Limits.IncreasePerYear
        );

        if (limit.cur >= limit.max)
            return Returns.Message(HttpStatusCode.Forbidden, "You have reached your upload limit.");
        if (file.Length > MapSet.MAX_PACKAGE_SIZE)
            return Returns.Message(HttpStatusCode.BadRequest, "The file is too large. The maximum file size is 75MB.");

        Logger.Log("Reading as zip...", level: LogLevel.Debug);

        using var zip = new ZipArchive(file);
        var bytes = file.ReadAllBytesToArray();
        var zips = new ZipStorage(zip);
        var set = new MapSet { UserID = auth.ID, SHA256Hash = MapUtils.GetHash(bytes) };

        string? background = null;
        string? cover = null;

        Logger.Log("Checking entries...", level: LogLevel.Debug);

        foreach (var entry in zips.GetFiles(string.Empty))
        {
            var format = modes.GetFormat(zips, Path.GetExtension(entry));
            if (format is null || !format.IsChart(entry)) continue;

            Logger.Log($"Parsing '{entry}'...", level: LogLevel.Debug);

            var chart = format.Parse(entry);
            if (chart is null) return Returns.Message(HttpStatusCode.BadRequest, $"{entry} could not be parsed as a chart.");

            // TODO: check mode

            if (!chart.Validate(out var issue))
                return Returns.Message(HttpStatusCode.BadRequest, $"The map {entry} is invalid. ({issue})");

            if (string.IsNullOrWhiteSpace(background) && !string.IsNullOrWhiteSpace(chart.BackgroundFile))
                background = chart.BackgroundFile;
            if (string.IsNullOrWhiteSpace(cover) && !string.IsNullOrWhiteSpace(chart.CoverFile))
                cover = chart.CoverFile;

            Logger.Log("Writing into database map...", level: LogLevel.Debug);

            var map = new Map { MapSet = set, FileName = entry };
            chart.WriteIntoDatabase(database, map, set.UserID);
            set.Maps.Add(map);
        }

        if (set.Maps.Count == 0)
            return Returns.Message(HttpStatusCode.BadRequest, "The zip file does not contain any valid map files.");

        Logger.Log("Assigning set metadata...", level: LogLevel.Debug);

        var first = set.Maps.First();
        set.Title = first.Title;
        set.TitleRomanized = first.TitleRomanized;
        set.Artist = first.Artist;
        set.ArtistRomanized = first.ArtistRomanized;
        set.Status = MapSetStatus.Unsubmitted;

        Logger.Log("Uploading to Storage...", level: LogLevel.Debug);
        storage.WriteBytes("fluxel", $"mapsets/{set.SHA256Hash}.zip", bytes);

        Logger.Log("Saving to database...", level: LogLevel.Debug);
        database.MapSets.Add(set);
        database.SaveChanges();

        Logger.Log("Generating assets...", level: LogLevel.Debug);
        cover ??= background;

        if (!string.IsNullOrWhiteSpace(background) && zip.TryGetEntry(background, out var backgroundEntry))
            resizer.WriteImage("fluxel", $"backgrounds/{set.ID}", AssetResizer.Background, backgroundEntry.Open());
        if (!string.IsNullOrWhiteSpace(cover) && zip.TryGetEntry(cover, out var coverEntry))
            resizer.WriteImage("fluxel", $"covers/{set.ID}", AssetResizer.Square, coverEntry.Open());

        Logger.Log("Finishing up...", level: LogLevel.Debug);

        _ = valkey?.Publish(Valkey.MapSetCreate, new ValkeyIDEvent(set.ID));
        return translator.ToAPI(set, mapInclude: MapIncludes.FileName);
    }

    [Authenticated, HttpRoute("/mapsets/:id", APIMethod.Patch)]
    public APIReturn<APIMapSet> UpdateMapSet(
        User auth,
        long id,
        [Source(ParameterSource.Form)] Stream file
    )
    {
        var mapset = database.MapSets.Include(x => x.Maps).FirstOrDefault(x => x.ID == id);
        if (mapset is null) return Returns.NotFound("mapset");

        Debug.Assert(mapset.Maps.Count > 0);

        if (mapset.UserID != auth.ID)
            return Returns.Message(HttpStatusCode.Forbidden, "You are not the creator of this mapset.");
        if (mapset.Status >= MapSetStatus.Pure)
            return Returns.Message(HttpStatusCode.Forbidden, "You cannot update a purified mapset.");
        if (file.Length > MapSet.MAX_PACKAGE_SIZE)
            return Returns.Message(HttpStatusCode.BadRequest, "The file is too large. The maximum file size is 75MB.");

        Logger.Log("Reading as zip...", level: LogLevel.Debug);

        using var zip = new ZipArchive(file);
        var bytes = file.ReadAllBytesToArray();
        var zips = new ZipStorage(zip);
        mapset.SHA256Hash = MapUtils.GetHash(bytes);

        string? background = null;
        string? cover = null;

        Logger.Log("Checking entries...", level: LogLevel.Debug);

        foreach (var entry in zips.GetFiles(string.Empty))
        {
            var format = modes.GetFormat(zips, Path.GetExtension(entry));
            if (format is null || !format.IsChart(entry)) continue;

            Logger.Log($"Parsing '{entry}'...", level: LogLevel.Debug);

            var chart = format.Parse(entry);
            if (chart is null) return Returns.Message(HttpStatusCode.BadRequest, $"{entry} could not be parsed as a chart.");

            // TODO: check mode

            if (!chart.Validate(out var issue))
                return Returns.Message(HttpStatusCode.BadRequest, $"The map {entry} is invalid. ({issue})");

            if (string.IsNullOrWhiteSpace(background) && !string.IsNullOrWhiteSpace(chart.BackgroundFile))
                background = chart.BackgroundFile;
            if (string.IsNullOrWhiteSpace(cover) && !string.IsNullOrWhiteSpace(chart.CoverFile))
                cover = chart.CoverFile;

            var map = mapset.Maps.FirstOrDefault(x => x.FileName == entry);
            map ??= new Map { MapSet = mapset, FileName = entry };
            if (!mapset.Maps.Contains(map)) mapset.Maps.Add(map);

            Logger.Log("Writing into database map...", level: LogLevel.Debug);
            chart.WriteIntoDatabase(database, map, mapset.UserID);
        }

        Logger.Log("Checking removed maps...", level: LogLevel.Debug);

        foreach (var map in mapset.Maps.ToArray())
        {
            if (!zips.Exists(map.FileName))
                mapset.Maps.Remove(map);
        }

        if (mapset.Maps.Count == 0)
            return Returns.Message(HttpStatusCode.BadRequest, "The zip file does not contain any valid map files.");

        Logger.Log("Assigning set metadata...", level: LogLevel.Debug);

        var first = mapset.Maps.First();
        mapset.Title = first.Title;
        mapset.TitleRomanized = first.TitleRomanized;
        mapset.Artist = first.Artist;
        mapset.ArtistRomanized = first.ArtistRomanized;
        mapset.LastUpdated = DateTime.UtcNow;

        Logger.Log("Uploading to Storage...", level: LogLevel.Debug);
        storage.WriteBytes("fluxel", $"mapsets/{mapset.SHA256Hash}.zip", bytes);

        Logger.Log("Saving to database...", level: LogLevel.Debug);
        database.SaveChanges();

        Logger.Log("Generating assets...", level: LogLevel.Debug);
        cover ??= background;

        if (!string.IsNullOrWhiteSpace(background) && zip.TryGetEntry(background, out var backgroundEntry))
            resizer.WriteImage("fluxel", $"backgrounds/{mapset.ID}", AssetResizer.Background, backgroundEntry.Open());
        if (!string.IsNullOrWhiteSpace(cover) && zip.TryGetEntry(cover, out var coverEntry))
            resizer.WriteImage("fluxel", $"covers/{mapset.ID}", AssetResizer.Square, coverEntry.Open());

        Logger.Log("Finishing up...", level: LogLevel.Debug);
        _ = valkey?.Publish(Valkey.MapSetUpdate, new ValkeyIDEvent(mapset.ID));
        return translator.ToAPI(mapset, mapInclude: MapIncludes.FileName);
    }
}
