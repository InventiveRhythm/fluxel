using System;
using System.Threading;
using System.Threading.Tasks;
using fluxel.Components.IPC;
using fluxel.Models;
using fluxel.Models.Maps.Flags;
using fluxel.Models.Modding;
using fluXis.Online.API.Models.Maps.Modding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace fluxel.Services.API.Components;

public class ValkeyListener : IHostedService
{
    private readonly Valkey valkey;
    private readonly IServiceProvider services;

    private IDisposable? mapsetUpdate;

    public ValkeyListener(Valkey valkey, IServiceProvider services)
    {
        this.valkey = valkey;
        this.services = services;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        mapsetUpdate = await valkey.Subscribe<ValkeyIDEvent>(Valkey.MapSetUpdate, onMapSetUpdate);
    }

    private void onMapSetUpdate(ValkeyIDEvent e)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();

        if (!db.MapSets.TryFind(out var set, e.ID))
            return;

        if (set.Status == MapSetStatus.Pending)
        {
            var action = db.ModdingActions.Add(new ModdingAction
            {
                AuthorID = set.UserID,
                MapSetID = set.ID,
                Type = APIModdingActionType.Update
            }).Entity;

            db.SaveChanges();
            _ = valkey.Publish(Valkey.MapSetAction, new ValkeyStringIDEvent(action.ID));
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        mapsetUpdate?.Dispose();
        return Task.CompletedTask;
    }
}
