using System;
using System.Linq;
using fluxel.Models;
using fluxel.Models.Maps;
using fluxel.Models.Maps.Flags;
using fluXis.Online.API.Models.Maps.Modding;

namespace fluxel.Services.API.Extensions;

public static class MapSetExtensions
{
    extension(MapSet set)
    {
        public bool AddQueueVote(DatabaseContext database, APIModdingActionType type, long user, out string issue)
        {
            issue = string.Empty;

            if (type is not (APIModdingActionType.Approve or APIModdingActionType.Deny))
                return true;

            var recent = database.ModdingActions
                                 .Where(x => x.MapSetID == set.ID && x.Created >= set.QueueSubmitted)
                                 .ToArray();

            if (recent.Any(x => x.AuthorID == user && x.Type == APIModdingActionType.Approve))
            {
                issue = "You already voted for this map.";
                return false;
            }

            if (type == APIModdingActionType.Approve)
            {
                foreach (var map in database.Maps.Where(x => x.MapSetID == set.ID).ToArray())
                {
                    var state = database.MapUserStates.Find(map.ID, user);
                    if (state?.RateChart != null) continue;

                    issue = "You have not submitted a rate vote for all maps.";
                    return false;
                }
            }

            using (database.EditAndSave())
            {
                if (type == APIModdingActionType.Approve)
                {
                    if (recent.Count(x => x.Type == APIModdingActionType.Approve) + 1 < MapSet.REQUIRED_VOTES)
                        return true;

                    set.Status = MapSetStatus.Pure;
                    set.DateRanked = DateTime.UtcNow;
                }
                else
                    set.Status = MapSetStatus.Impure;
            }

            return true;
        }
    }
}
