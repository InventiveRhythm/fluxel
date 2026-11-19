using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using fluxel.Components;
using fluxel.Components.IPC;
using fluxel.Models;
using fluxel.Services.Multiplayer.Components;
using fluxel.Services.Multiplayer.WebSocket;
using fluxel.Utils;
using fluXis.Mods;
using fluXis.Online.API.Models.Maps;
using fluXis.Online.API.Models.Multi;
using fluXis.Online.API.Models.Users;
using fluXis.Online.Exceptions;
using fluXis.Scoring;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Utils;
using StackExchange.Redis;

namespace fluxel.Services.Multiplayer.Rooms;

public class ServerRoom
{
    public long ID { get; } = BitConverter.ToInt64(RNG.NextBytes(8));
    public string StringID => Convert.ToHexStringLower(BitConverter.GetBytes(ID));

    public string Name { get; }
    public string Password { get; }
    public MultiplayerPrivacy Privacy { get; }

    public readonly SemaphoreSlim RoomLock = new(1, 1);

    private readonly IServiceProvider services;
    private readonly RoomManager manager;
    private readonly Valkey valkey;

    private CancellationTokenSource? source;

    public ServerRoom(IServiceProvider services, string name, MultiplayerPrivacy privacy, string password, long map)
    {
        this.services = services;
        manager = services.GetRequiredService<RoomManager>();
        valkey = services.GetRequiredService<Valkey>();

        Name = name;
        Password = password;
        Privacy = privacy;
        MapID = map;
    }

    #region Maps

    public long MapID { get; set; }
    public IMod[] Mods { get; set; } = [];

    public async Task UpdateMap(long id, string hash, IMod[] mods)
    {
        using var scope = services.CreateScope();
        var translator = scope.ServiceProvider.GetRequiredService<ModelTranslator>();

        if (!translator.Database.Maps.TryFind(out var m, id)) throw MultiMapException.NotFound();
        if (m.SHA256Hash != hash) throw MultiMapException.Mismatch();

        MapID = id;
        Mods = mods;

        await valkey.Database.HashSetAsync(manager.GetKey(this), [new HashEntry("map", MapID)]);
        await Sockets.ForEachAsync(c => c.Client.MapUpdated(translator.ToAPI(m), [.. Mods.Select(x => x.Acronym)]));

        foreach (var (i, p) in Participants)
        {
            if (p.State >= MultiplayerUserState.Playing) continue;

            await SetPlayerState(i, MultiplayerUserState.Idle);
        }
    }

    #endregion

    #region Players

    public long HostID { get; set; } = -1;

    public ConcurrentDictionary<long, RoomParticipant> Participants { get; } = [];
    public IEnumerable<MultiplayerSocket> Sockets => Participants.Select(x => x.Value.Socket);

    public async Task AddPlayer(MultiplayerSocket socket)
    {
        if (HostID <= -1)
            await TransferHost(socket.UserID);

        var participant = Participants[socket.UserID] = new RoomParticipant(socket);

        await valkey.Database.SetAddAsync($"{manager.GetKey(this)}:players", socket.UserID);
        await valkey.Database.HashSetAsync($"multiplayer:player:{socket.UserID}", [
            new HashEntry("region", manager.Region),
            new HashEntry("room", StringID)
        ]);

        using var scope = services.CreateScope();
        var translator = scope.ServiceProvider.GetRequiredService<ModelTranslator>();
        await Sockets.ForEachAsync(x => x.Client.UserJoined(participant.ToAPI(translator)));
    }

    public RoomParticipant? FindPlayer(long id) => Participants.GetValueOrDefault(id);

    public async Task SetPlayerState(long id, MultiplayerUserState state)
    {
        var participant = FindPlayer(id);
        if (participant is null) throw new InvalidOperationException($"Player {id} is not part of room {StringID}.");

        participant.State = state;
        Sockets.ForEach(c => c.Client.UserStateChanged(id, state));

        await checkIfAllReady();
        await endIfAllFinished();
    }

    public async Task TransferHost(long target)
    {
        HostID = target;
        await Sockets.ForEachAsync(c => c.Client.HostChanged(HostID));
    }

    public async Task RemovePlayer(long id)
    {
        if (!Participants.Remove(id, out var participant))
            return;

        await Sockets.ForEachAsync(c => c.Client.UserLeft(participant.ID));
        await valkey.Database.SetRemoveAsync($"{manager.GetKey(this)}:players", participant.ID);
        await valkey.Database.KeyDeleteAsync($"multiplayer:player:{id}");

        if (Participants.Count == 0)
        {
            await manager.Close(ID);
            return;
        }

        if (HostID == id)
        {
            var first = Participants.First();
            await TransferHost(first.Key);
        }

        await endIfAllFinished();
    }

    #endregion

    public async Task StartGameplay()
    {
        // ReSharper disable once MethodHasAsyncOverload
        source?.Cancel();
        source = null;

        foreach (var user in Participants)
            await SetPlayerState(user.Key, MultiplayerUserState.Playing);

        await Sockets.ForEachAsync(c => c.Client.LoadRequested());
    }

    private async Task checkIfAllReady()
    {
        var participants = Participants.Values;

        if (participants.Any(u => u.State != MultiplayerUserState.Ready))
        {
            if (source == null) return;

            await source.CancelAsync();
            source = null;

            await Sockets.ForEachAsync(c => c.Client.CountdownStarted(null));

            return;
        }

        source ??= new CancellationTokenSource();
        var token = source.Token;

        _ = Task.Run(async () =>
        {
            await Task.Delay(5000, token);
            if (token.IsCancellationRequested) return;

            await StartGameplay();
        }, token);

        await Sockets.ForEachAsync(c => c.Client.CountdownStarted(5000));
    }

    private async Task endIfAllFinished()
    {
        var participants = Participants.Values;

        if (participants.Any(u => u.State == MultiplayerUserState.Playing))
            return;

        if (participants.All(u => u.State <= MultiplayerUserState.Ready))
            return;

        var scores = participants.Select(u => u.Score)
                                 .OfType<ScoreInfo>().ToArray();

        await Sockets.ForEachAsync(c => c.Client.EveryoneFinished(scores));

        foreach (var user in participants.Where(u => u.Score != null))
        {
            await SetPlayerState(user.ID, MultiplayerUserState.Results);
            user.Score = null;
        }
    }

    #region Ticking

    public ConcurrentDictionary<long, int> ScheduledScores { get; } = [];

    public async Task Tick()
    {
        await RoomLock.WaitAsync();

        try
        {
            foreach (var (user, score) in ScheduledScores)
                await Sockets.ForEachAsync(c => c.Client.ScoreUpdated(user, score));

            ScheduledScores.Clear();
        }
        catch (Exception ex)
        {
            Multiplayer.Logger.Add($"Failed to tick room {StringID} '{Name}'!", LogLevel.Error, ex);
        }
        finally
        {
            RoomLock.Release();
        }
    }

    #endregion

    public MultiplayerRoom ToAPI(ModelTranslator translator) => new()
    {
        RoomID = StringID,
        Name = Name,
        Privacy = Privacy,
        Host = translator.ToAPI(translator.Database.Users.Find(HostID)) ?? APIUser.CreateUnknown(HostID),
        Participants = [.. Participants.Select(x => x.Value.ToAPI(translator))],
        Map = translator.ToAPI(translator.Database.Maps.Find(MapID)) ?? APIMap.CreateUnknown(MapID)
    };
}
