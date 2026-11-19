using System;
using System.Linq;
using fluxel.Models;
using fluxel.Models.Maps.Flags;
using fluxel.Models.Users;
using rhym;

namespace fluxel.Services.Chronicle.Extensions;

public static class UserExtensions
{
    extension(User user)
    {
        public void Recalculate(DatabaseContext ctx, ResourceLocation mode)
        {
            var stats = ctx.UserStatistics.FirstOrDefault(x => x.UserID == user.ID && x.Mode == mode);

            var scores = ctx.Scores
                            // .Include(x => x.Map)
                            .Where(x => x.UserID == user.ID && x.Map!.Mode == mode && x.Map!.MapSet!.Status >= MapSetStatus.Pure).ToArray()
                            .OrderByDescending(x => x.PerformanceRating)
                            .DistinctBy(x => x.MapID).ToArray();

            var ovr = overall();

            if (ovr == 0)
            {
                if (stats != null) ctx.UserStatistics.Remove(stats);
                return;
            }

            stats ??= ctx.UserStatistics.Add(new UserStatistics { UserID = user.ID, Mode = mode }).Entity;
            stats.RatingOverall = ovr;
            stats.RatingPotential = potential();
            stats.TotalScore = scores.Sum(x => x.NumericScore);

            double overall()
            {
                var result = 0d;
                var count = 0;

                foreach (var score in scores)
                {
                    result += score.PerformanceRating * Math.Pow(.9f, count);
                    count++;
                }

                return Math.Round(result, 2);
            }

            double potential()
            {
                var b = scores.Take(30).Sum(score => score.PerformanceRating);
                var r = scores.OrderByDescending(x => x.Time).Take(10).Sum(score => score.PerformanceRating);
                return Math.Round((b + r) / 40f, 2);
            }
        }
    }
}
