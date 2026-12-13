using System;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using fluxel.Components.IPC;
using fluxel.Components.Tasks;
using fluxel.Services.Content.Components;
using fluxel.Services.Content.Components.S3;
using fluxel.Services.Content.Tasks.Maps;
using fluxel.Services.Content.Tasks.Previews;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Midori.Logging;

namespace fluxel.Services.Content;

internal abstract class Content
{
    public const int MAX_IMAGE_SIZE = 3 * 1024 * 1024;
    public const int MAX_REPLAY_SIZE = 8 * 1024 * 1024;

    internal static async Task Main(string[] args)
    {
        var (builder, config) = SharedStartup.CreateDefault();
        builder.Services.ParseConfiguration<S3Config>("S3");
        builder.Services.AddSingleton<AssetResizer>();
        builder.SetupAPI(config);
        builder.SetupPostgres();

        builder.Services.AddSingleton<PreviewGenerator>();

        builder.Services.AddSingleton<IStorageProvider, S3Helper>();
        builder.Services.AddSingleton(c =>
        {
            var cfg = c.GetRequiredService<IOptions<S3Config>>();
            return new AmazonS3Config { ServiceURL = cfg.Value.Url, ForcePathStyle = true };
        });

        var host = builder.Build();
        host.RegisterControllers(typeof(Content).Assembly);

        using (var scope = host.Services.CreateScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<IStorageProvider>();

            if (storage is S3Helper s3)
            {
                await s3.EnsureBucketExists("uploads", new LifecycleRule
                {
                    Id = "DeleteAfterOneDay",
                    Status = LifecycleRuleStatus.Enabled,
                    Expiration = new LifecycleRuleExpiration { Days = 1 }
                });
            }
        }

        var tasks = host.Services.GetRequiredService<TaskRunner>();
        tasks.Schedule(new CheckForMissingPreviewsTask(), DateTime.Today, TimeSpan.FromDays(1));

        var valkey = host.Services.GetRequiredService<Valkey>();
        await valkey.Subscribe<ValkeyIDEvent>(Valkey.MapSetCreate, ev => tasks.Schedule(new GeneratePreviewTask(ev.ID)));
        await valkey.Subscribe<ValkeyIDEvent>(Valkey.MapSetUpdate, ev => tasks.Schedule(new GeneratePreviewTask(ev.ID)));
        await valkey.Subscribe<ValkeyIDEvent>(Valkey.MapRating, ev => tasks.Schedule(new RecalculateMapRatingTask(ev.ID)));
        await valkey.Subscribe<ValkeyAssetConfirmation>(Valkey.AssetMove, ev =>
        {
            try
            {
                var storage = host.Services.GetRequiredService<IStorageProvider>();
                var bytes = storage.ReadBytes("uploads", ev.Key);
                storage.WriteBytes("fluxel", ev.Path, bytes);

                storage.CreateStorage("uploads", "/").Delete(ev.Key);

                valkey.Database.KeyDelete($"uploads:{ev.Key}");
                Logger.Log($"Copied '{ev.Key}' to '{ev.Path}'.");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to copy uploaded asset to permanent storage!");
            }
        });

        await host.RunAsync();
    }
}
