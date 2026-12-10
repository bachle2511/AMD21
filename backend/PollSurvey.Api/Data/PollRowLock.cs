using Microsoft.EntityFrameworkCore;
using PollSurvey.Api.Domain;

namespace PollSurvey.Api.Data;

internal static class PollRowLock
{
    public static IQueryable<Poll> Query(PollSurveyDbContext dbContext, long pollId, bool write)
    {
        // Read and write transactions use the same clustered key; HOLDLOCK keeps the lock through commit.
        var query = write
            ? dbContext.Polls.FromSql($"SELECT * FROM [dbo].[Polls] WITH (INDEX([PK_Polls]), XLOCK, HOLDLOCK) WHERE [Id] = {pollId}")
            : dbContext.Polls.FromSql($"SELECT * FROM [dbo].[Polls] WITH (INDEX([PK_Polls]), HOLDLOCK) WHERE [Id] = {pollId}");

        return query.AsNoTracking();
    }
}
