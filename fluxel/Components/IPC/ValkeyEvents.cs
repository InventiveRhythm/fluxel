using fluxel.Models.Maps.Flags;
using MessagePack;

namespace fluxel.Components.IPC;

[MessagePackObject(true)]
public record ValkeyIDEvent(long ID);

[MessagePackObject(true)]
public record ValkeyStringIDEvent(string ID);

[MessagePackObject(true)]
public record ValkeyChannelMemberEvent(string ChannelID, long UserID);

[MessagePackObject(true)]
public record ValkeyMapSetStatusEvent(long ID, MapSetStatus OldValue, MapSetStatus NewValue);

/// <summary>
/// Used to permanently save temporary asset uploads to a specific path.
/// <br />
/// See content's UploadsController.
/// </summary>
[MessagePackObject(true)]
public record ValkeyAssetConfirmation(string Key, string Path);
