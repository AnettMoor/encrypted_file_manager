using Microsoft.EntityFrameworkCore;

namespace App.Infrastructure.Seeding;

public class AppDataInit
{
    public static void DeleteDatabase(AppDbContext context)
    {
        context.Database.EnsureDeleted();
    }

    public static void MigrateDatabase(AppDbContext context)
    {
        context.Database.Migrate();
    }
    
    public static void SeedAppData(AppDbContext context)
    {
        // No seed data required for this application.
    }

    public static void SeedIdentity()
    {
        // No identity seed data required for this application.
    }
}