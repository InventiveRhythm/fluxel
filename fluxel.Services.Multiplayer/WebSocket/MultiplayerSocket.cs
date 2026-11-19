using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using fluxel.Components;
using fluxel.Components.IPC;
using fluxel.Services.Multiplayer.Components;
using fluxel.Services.Multiplayer.Rooms;
using fluxel.WebSocket;
using fluXis.Online.API.Models.Multi;
using fluXis.Online.Exceptions;
using fluXis.Online.Multiplayer;
using fluXis.Scoring;
using fluXis.Utils;
using Microsoft.Extensions.DependencyInjection;

namespace fluxel.Services.Multiplayer.WebSocket;

public class MultiplayerSocket : AuthenticatedSocket<IMultiplayerServer, IMultiplayerClient>, IMultiplayerServer
{
    public ServerRoom? Room { get; set; }

    public IEnumerable<MultiplayerSocket> All => Room is null ? [] : Room.Sockets;

    private readonly Valkey valkey;
    private readonly RoomManager manager;

    public MultiplayerSocket(IServiceProvider services, Valkey valkey, RoomManager manager)
        : base(services)
    {
        this.valkey = valkey;
        this.manager = manager;
    }

    protected override void OnClose()
    {
        base.OnClose();
        _ = LeaveRoom();
    }

    public async Task<MultiplayerRoom> CreateRoom(string name, MultiplayerPrivacy privacy, string password, long map, string hash)
    {
        if (Room is not null)
            throw RoomException.AlreadyInRoom();

        Room = await manager.Create(name, privacy, password, map, hash);
        _ = Room.AddPlayer(this);

        using var scope = Services.CreateScope();
        var translator = scope.ServiceProvider.GetRequiredService<ModelTranslator>();
        return Room.ToAPI(translator);
    }

    public async Task<MultiplayerRoom> JoinRoom(long id, string password)
    {
        if (Room is not null)
            throw RoomException.AlreadyInRoom();

        var room = manager.Find(id);

        if (room is null)
            throw RoomException.RoomNotFound();

        switch (room.Privacy)
        {
            case MultiplayerPrivacy.Club:
                break;

            case MultiplayerPrivacy.Private:
                if (room.Password != password)
                    throw new InvalidRoomPasswordException();

                break;
        }

        await room.AddPlayer(this);
        Room = room;

        using var scope = Services.CreateScope();
        var translator = scope.ServiceProvider.GetRequiredService<ModelTranslator>();
        return Room.ToAPI(translator);
    }

    public Task KickPlayer(long id)
    {
        if (Room is null)
            throw RoomException.NotInRoom();

        return Task.CompletedTask;
    }

    public async Task LeaveRoom()
    {
        var user = Room?.FindPlayer(UserID);

        if (Room == null || user == null)
            return;

        await Room.RemovePlayer(UserID);

        Room = null;
    }

    public async Task UpdateReadyState(bool ready)
    {
        if (Room is null)
            throw RoomException.NotInRoom();

        var player = Room.FindPlayer(UserID);
        if (player == null) return;

        switch (ready)
        {
            case true when player.State == MultiplayerUserState.Idle:
                await Room.SetPlayerState(UserID, MultiplayerUserState.Ready);
                break;

            case false:
                await Room.SetPlayerState(UserID, MultiplayerUserState.Idle);
                break;
        }
    }

    public async Task TransferHost(long id)
    {
        if (Room is null)
            throw RoomException.NotInRoom();

        if (Room.HostID != UserID || Room.HostID == id)
            return;

        await Room.TransferHost(id);
    }

    public async Task<bool> UpdateMap(long map, string hash, List<string> mods)
    {
        if (Room is null) throw RoomException.NotInRoom();
        if (Room.HostID != UserID) throw RoomException.NotHost();

        await Room.UpdateMap(map, hash, [.. mods.Select(ModUtils.GetFromAcronym)]);
        return true;
    }

    public Task UpdateScore(int score)
    {
        if (Room is null)
            throw RoomException.NotInRoom();

        Room.ScheduledScores[UserID] = score;
        return Task.CompletedTask;
    }

    public async Task FinishPlay(ScoreInfo score)
    {
        if (Room is null)
            throw RoomException.NotInRoom();

        var player = Room.FindPlayer(UserID);
        if (player == null) return;

        score.PlayerID = UserID;
        await Room.SetPlayerState(player.ID, MultiplayerUserState.Finished);

        score.HitResults = [];
        player.Score = score;
    }
}
