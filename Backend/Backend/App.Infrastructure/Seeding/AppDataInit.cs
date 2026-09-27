using App.Domain.Identity;
using Microsoft.AspNetCore.Identity;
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

    public static void SeedIdentity(RoleManager<AppRole> roleManager)
    {
        // Ensure the "Normal" role exists — required for user registration.
        var roleName = "Normal";
        if (!roleManager.RoleExistsAsync(roleName).GetAwaiter().GetResult())
        {
            var role = new AppRole { Name = roleName };
            roleManager.CreateAsync(role).GetAwaiter().GetResult();
        }
    }
}
