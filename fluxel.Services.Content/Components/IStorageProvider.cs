using osu.Framework.Platform;

namespace fluxel.Services.Content.Components;

public interface IStorageProvider
{
    Storage CreateStorage(string space, string path);
    void WriteBytes(string space, string path, byte[] content);
    byte[] ReadBytes(string space, string path);
    bool Exists(string space, string path);
}
