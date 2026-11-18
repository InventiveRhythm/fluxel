using System;
using System.Threading;
using System.Threading.Tasks;
using fluxel.Components.IPC;
using fluxel.Services.Multiplayer.Rooms;
using fluXis.Online.API.Models.Multi;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;

namespace fluxel.Services.Multiplayer.Components;

/// <summary>
/// A manager for all the rooms that exist on the current node.
/// </summary>
public class RoomManager : BackgroundService
{
    private readonly MultiplayerConfig config;
    private readonly Valkey valkey;

    public RoomManager(Valkey valkey, MultiplayerConfig config)
    {
        this.valkey = valkey;
        this.config = config;
    }

    public string GetKey(ServerRoom room) => $"multiplayer:room:{config.Region}:{room.StringID}";

    public void CreateNew(string name, MultiplayerPrivacy privacy, string password)
    {
        var room = new ServerRoom();
        valkey.Database.HashSet(GetKey(room), [
            new HashEntry("name", name),
            new HashEntry("privacy", (int)privacy),
        ]);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
        }
    }
}
