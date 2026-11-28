using System.IO;
using osu.Framework.Platform;

namespace fluxel.Services.Content.Components;

public class NativeStorageProvider : IStorageProvider
{
    private readonly string root;

    public NativeStorageProvider(string root)
    {
        this.root = root;
    }

    public Storage CreateStorage(string space, string path)
        => new NativeStorage(Path.Combine(root, space, path));

    public void WriteBytes(string space, string path, byte[] content)
        => File.WriteAllBytes(Path.Combine(root, space, path), content);

    public byte[] ReadBytes(string space, string path)
        => File.ReadAllBytes(Path.Combine(root, space, path));

    public bool Exists(string space, string path)
        => File.Exists(Path.Combine(root, space, path));
}
