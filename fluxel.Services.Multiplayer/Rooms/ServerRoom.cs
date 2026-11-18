using System;
using osu.Framework.Utils;

namespace fluxel.Services.Multiplayer.Rooms;

public class ServerRoom
{
    public uint ID { get; } = BitConverter.ToUInt32(RNG.NextBytes(4));
    public string StringID => Convert.ToHexStringLower(BitConverter.GetBytes(ID));
}
