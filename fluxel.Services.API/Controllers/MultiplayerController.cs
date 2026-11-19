using System;
using System.Linq;
using fluxel.Components;
using fluxel.Components.IPC;
using fluxel.Models;
using fluXis.Online.API.Models.Maps;
using fluXis.Online.API.Models.Multi;
using fluXis.Online.API.Models.Users;
using Midori.API.Attributes;
using Midori.API.Components;

namespace fluxel.Services.API.Controllers;

[Controller("/multiplayer")]
public class MultiplayerController
{
    private readonly DatabaseContext database;
    private readonly ModelTranslator translator;
    private readonly Valkey valkey;

    public MultiplayerController(Valkey valkey, DatabaseContext database, ModelTranslator translator)
    {
        this.valkey = valkey;
        this.database = database;
        this.translator = translator;
    }

    [HttpRoute("/rooms")]
    public APIReturn<MultiplayerRoom[]> ListRooms()
    {
        var servers = valkey.Database.SetMembers("multiplayer:regions");
        var rooms = servers.SelectMany(x =>
        {
            var ids = valkey.Database.SetMembers($"multiplayer:{x}:rooms");
            return ids.Select(y => (y, valkey.Database.HashGetAll($"multiplayer:{x}:rooms:{y}").ToDictionary(h => h.Name, h => h.Value)));
        }).ToArray();

        return rooms.Select((x, _) =>
        {
            var (id, data) = x;

            var map = (long)data["map"];
            var region = (string)data["region"]!;

            var players = valkey.Database.SetMembers($"multiplayer:{region}:rooms:{id}:players");

            return new MultiplayerRoom
            {
                RoomID = BitConverter.ToInt64(Convert.FromHexString(id.ToString())),
                Name = data["name"],
                Privacy = (MultiplayerPrivacy)(int)data["privacy"],
                Host = translator.ToAPI(database.Users.Find((long)players.First())) ?? APIUser.CreateUnknown((long)players.First()),
                Participants =
                [
                    .. players.Select(p => new MultiplayerParticipant
                    {
                        Player = translator.ToAPI(database.Users.Find((long)p)) ?? APIUser.CreateUnknown((long)p)
                    })
                ],
                Map = translator.ToAPI(database.Maps.Find(map)) ?? APIMap.CreateUnknown(map)
            };
        }).ToArray();
    }
}
