using System;
using System.IO;
using Microsoft.Extensions.Logging;
using osu.Framework.Extensions;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace fluxel.Services.Content.Components;

public class AssetResizer
{
    public static ImageSize Square { get; } = new(new Size(64), new Size(128), new Size(256), new Size(512));
    public static ImageSize Background { get; } = new(new Size(320, 180), new Size(640, 360), new Size(1280, 720), new Size(1920, 1080));

    private readonly ILogger logger;
    private readonly IStorageProvider storage;

    public AssetResizer(IStorageProvider storage, ILoggerFactory factory)
    {
        this.storage = storage;
        logger = factory.CreateLogger("Resize");
    }

    public void WriteImage(string space, string prefix, ImageSize size, Stream stream, bool dispose = true)
    {
        try
        {
            if (stream.CanSeek)
            {
                stream.Seek(0, SeekOrigin.Begin);
            }
            else // we kinda NEED to be able to seek
            {
                var bytes = stream.ReadAllRemainingBytesToArray();
                if (dispose) stream.Dispose();
                stream = new MemoryStream(bytes);
                dispose = true;
            }

            using var image = TextureUpload.LoadFromStream<Rgba32>(stream);

            process(space, $"{prefix}-sm.jpg", image, size.Small);
            process(space, $"{prefix}.jpg", image, size.Normal);
            process(space, $"{prefix}-lg.jpg", image, size.Large ?? size.Normal);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write image!");
        }
        finally
        {
            if (dispose)
                stream.Dispose();
        }
    }

    private void process(string space, string path, Image<Rgba32> image, Size size)
    {
        var clone = image.Clone();

        var aspect = (float)size.Width / size.Height;
        var width = size.Width;
        var height = size.Height;

        if (aspect > 1 && clone.Height < size.Height)
        {
            width = (int)(clone.Height * aspect);
            height = clone.Height;
        }
        else if (clone.Width < size.Width)
        {
            width = clone.Width;
            height = (int)(clone.Width / aspect);
        }

        clone.Mutate(x => x.Resize(new ResizeOptions
        {
            Size = new Size(width, height),
            Mode = ResizeMode.Crop
        }));

        using var stream = new MemoryStream();
        clone.SaveAsJpeg(stream);
        storage.WriteBytes(space, path, stream.ReadAllBytesToArray());
    }

    public class ImageSize
    {
        public Size Small { get; }
        public Size Normal { get; }
        public Size? Large { get; }
        public Size? ExtraLarge { get; }

        public ImageSize(Size small, Size normal, Size? large, Size? extraLarge)
        {
            Small = small;
            Normal = normal;
            Large = large;
            ExtraLarge = extraLarge;
        }
    }
}
