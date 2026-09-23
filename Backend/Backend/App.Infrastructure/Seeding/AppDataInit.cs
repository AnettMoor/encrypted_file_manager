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
        throw new NotImplementedException("Method not implemented");
    }

    public static void SeedIdentity()
    { 
        throw  new NotImplementedException("Method not implemented");
    }
}