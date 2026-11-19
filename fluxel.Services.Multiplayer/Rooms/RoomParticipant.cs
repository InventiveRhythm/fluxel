using fluxel.Components;
using fluxel.Services.Multiplayer.WebSocket;
using fluXis.Online.API.Models.Multi;
using fluXis.Online.API.Models.Users;
using fluXis.Scoring;

namespace fluxel.Services.Multiplayer.Rooms;

public class RoomParticipant
{
    public long ID => Socket.UserID;
    public MultiplayerSocket Socket { get; }

    public MultiplayerUserState State { get; set; } = MultiplayerUserState.Idle;
    public ScoreInfo? Score { get; set; }

    public RoomParticipant(MultiplayerSocket socket)
    {
        Socket = socket;
    }

    public MultiplayerParticipant ToAPI(ModelTranslator translator) => new()
    {
        Player = translator.ToAPI(translator.Database.Users.Find(ID)) ?? APIUser.CreateUnknown(ID),
        State = State
    };
}
