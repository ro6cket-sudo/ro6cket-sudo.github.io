using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace StudentTracker.Data;

public sealed class DesignTrackerDbFactory : IDesignTimeDbContextFactory<TrackerDb>
{
    public TrackerDb CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__StudentTracker")
            ?? "Host=127.0.0.1;Database=studenttracker;Username=studenttracker";
        return new TrackerDb(new DbContextOptionsBuilder<TrackerDb>().UseNpgsql(connection).Options);
    }
}
