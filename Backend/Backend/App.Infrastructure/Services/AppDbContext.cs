using System.Linq.Expressions;

using App.Domain;
using App.Domain.Entities;
using App.Domain.Identity;

using Base.Contracts.Domain;

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace App.Infrastructure;

/// <summary>
/// Database context for the encrypted file manager.
/// Stores users, roles, refresh tokens, encrypted file metadata, audit logs,
/// login attempts and the data-protection key ring.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<
        AppUser,
        AppRole,
        Guid,
        IdentityUserClaim<Guid>,
        AppUserRole,
        IdentityUserLogin<Guid>,
        IdentityRoleClaim<Guid>,
        IdentityUserToken<Guid>>(options),
      IDataProtectionKeyContext
{
    public Guid? TenantId { get; set; }

    // Application / Identity
    public virtual DbSet<AppRefreshToken> RefreshTokens { get; set; } = default!;

    // File manager
    public virtual DbSet<FileEntity> Files { get; set; } = default!;
    public virtual DbSet<AuditLog> AuditLogs { get; set; } = default!;
    public virtual DbSet<LoginAttempt> LoginAttempts { get; set; } = default!;
    public virtual DbSet<EncryptionKey> EncryptionKeys { get; set; } = default!;

    // ASP.NET Core Data Protection
    public virtual DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = default!;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Disable cascade deletes.
        foreach (var relationship in builder.Model
                     .GetEntityTypes()
                     .SelectMany(e => e.GetForeignKeys()))
        {
            relationship.DeleteBehavior = DeleteBehavior.Restrict;
        }

        // Global soft-delete filter.
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (!typeof(ISoftDelete).IsAssignableFrom(entityType.ClrType))
                continue;

            var parameter = Expression.Parameter(entityType.ClrType, "e");

            var property = Expression.Property(
                parameter,
                nameof(ISoftDelete.DeletedAt));

            var isNull = Expression.Equal(
                property,
                Expression.Constant(null, typeof(DateTime?)));

            var lambda = Expression.Lambda(isNull, parameter);

            builder.Entity(entityType.ClrType)
                .HasQueryFilter(lambda);
        }

        // Configure AppUserRole navigation properties
        builder.Entity<AppUserRole>(b =>
        {
            b.HasOne(ur => ur.AppUser)
                .WithMany()
                .HasForeignKey(ur => ur.UserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(ur => ur.AppRole)
                .WithMany()
                .HasForeignKey(ur => ur.RoleId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Configure AppRefreshToken → AppUser relationship
        builder.Entity<AppRefreshToken>(b =>
        {
            b.HasOne(rt => rt.AppUser)
                .WithMany(u => u.RefreshTokens)
                .HasForeignKey(rt => rt.AppUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Configure FileEntity → AppUser relationship
        builder.Entity<FileEntity>(b =>
        {
            b.HasOne(f => f.User)
                .WithMany()
                .HasForeignKey(f => f.AppUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}