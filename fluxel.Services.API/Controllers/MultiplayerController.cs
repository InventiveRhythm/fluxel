using System;
using fluxel.Components.IPC;
using fluXis.Online.API.Models.Multi;
using Midori.API.Attributes;
using Midori.API.Components;

namespace fluxel.Services.API.Controllers;

[Controller("/multiplayer")]
public class MultiplayerController
{
    private readonly Valkey valkey;

    public MultiplayerController(Valkey valkey)
    {
        this.valkey = valkey;
    }

    [HttpRoute("/rooms")]
    public APIReturn<MultiplayerRoom[]> ListRooms()
    {
        // var keys = valkey.Database.
        return Array.Empty<MultiplayerRoom>();
    }
}
