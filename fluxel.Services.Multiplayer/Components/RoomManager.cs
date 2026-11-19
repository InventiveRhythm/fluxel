using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using fluxel.Components.IPC;
using fluxel.Services.Multiplayer.Rooms;
using fluxel.Utils;
using fluXis.Online.API.Models.Multi;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace fluxel.Services.Multiplayer.Components;

/// <summary>
/// A manager for all the rooms that exist on the current node.
/// </summary>
public class RoomManager : BackgroundService
{
    public string Region => config.Region;

    private readonly IServiceProvider services;
    private readonly MultiplayerConfig config;
    private readonly Valkey valkey;

    private readonly ConcurrentDictionary<long, ServerRoom> rooms = [];

    public RoomManager(Valkey valkey, IOptions<MultiplayerConfig> options, IServiceProvider services)
    {
        this.valkey = valkey;
        config = options.Value;
        this.services = services;
    }

    public string GetKey(ServerRoom room) => $"multiplayer:{Region}:rooms:{room.StringID}";

    public async Task<ServerRoom> Create(string name, MultiplayerPrivacy privacy, string password, long map, string hash)
    {
        var room = new ServerRoom(services, name, privacy, password, map);
        await room.UpdateMap(map, hash, []);

        await valkey.Database.SetAddAsync($"multiplayer:{Region}:rooms", room.StringID);
        await valkey.Database.HashSetAsync(GetKey(room), [
            new HashEntry("name", name),
            new HashEntry("privacy", (int)privacy),
            new HashEntry("region", Region),
            new HashEntry("map", room.MapID)
        ]);

        rooms[room.ID] = room;
        return room;
    }

    public async Task Close(long id)
    {
        if (!rooms.TryRemove(id, out var room))
            throw new InvalidOperationException("Tried closing a room that doesn't exist.");

        var players = room.Participants.Values;
        await players.ForEachAsync(x => room.RemovePlayer(x.ID));

        valkey.Database.KeyDelete(GetKey(room));
        valkey.Database.KeyDelete($"{GetKey(room)}:players");
        valkey.Database.SetRemove($"multiplayer:{Region}:rooms", room.StringID);
    }

    public ServerRoom? Find(string id) => rooms.FirstOrDefault(x => x.Value.StringID == id).Value;
    public ServerRoom? Find(long id) => rooms.GetValueOrDefault(id);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        valkey.Cleanup($"multiplayer:{Region}:*");
        valkey.Database.SetAdd("multiplayer:regions", Region);

        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await Task.WhenAll(rooms.Select(x => x.Value.Tick()));
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await rooms.Keys.ToArray().ForEachAsync(Close);
        valkey.Database.SetRemove("multiplayer:regions", Region);
        await base.StopAsync(cancellationToken);
    }
}
