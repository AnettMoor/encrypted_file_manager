using System.Linq.Expressions;

using App.Application.Interfaces;
using App.Domain;
using App.Domain.Entities;
using App.Domain.Identity;
using App.Infrastructure.Converters;

using Base.Contracts.Domain;

using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace App.Infrastructure;

public class AppDbContext : IdentityDbContext<
    AppUser,
    AppRole,
    Guid,
    IdentityUserClaim<Guid>,
    AppUserRole,
    IdentityUserLogin<Guid>,
    IdentityRoleClaim<Guid>,
    IdentityUserToken<Guid>>,
    IDataProtectionKeyContext
{
    private readonly IColumnEncryptionService? _columnEncryption;


    // Runtime constructor — receives the column-encryption service from DI.
    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        IColumnEncryptionService columnEncryptionService)
        : base(options)
    {
        _columnEncryption = columnEncryptionService;
    }


    // Design-time constructor used by EF Core tooling (migrations).
    // Column encryption is disabled so that <c>dotnet ef migrations add</c> works
    // without a running DI container.
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
        _columnEncryption = null;
    }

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

            b.HasIndex(rt => rt.TokenHash).IsUnique();
        });

        // Configure FileEntity → AppUser relationship and required fields
        builder.Entity<FileEntity>(b =>
        {
            b.HasOne(f => f.User)
                .WithMany()
                .HasForeignKey(f => f.AppUserId)
                .IsRequired()
                .OnDelete(DeleteBehavior.Restrict);

            // Required fields enforced via Fluent API (not data annotations) to keep the
            // domain entity free of infrastructure/framework concerns.
            b.Property(f => f.EncryptedFileName).IsRequired();
            b.Property(f => f.FileNameNonce).IsRequired();
            b.Property(f => f.FileNameTag).IsRequired();
            b.Property(f => f.FileSize).IsRequired();
            b.Property(f => f.ContentType).IsRequired();
            b.Property(f => f.StorageKey).IsRequired();
            b.Property(f => f.ContentNonce).IsRequired();
            b.Property(f => f.ContentTag).IsRequired();
        });

        // ── Always Encrypted: client-side column encryption: auditlog, loginattempt, appuser
        if (_columnEncryption is not null)
        {
            var encryptedConverter = new EncryptedConverter(_columnEncryption);

            // AuditLog — sensitive forensic data
            builder.Entity<AuditLog>(b =>
            {
                b.Property(a => a.IpAddress)
                    .HasConversion(encryptedConverter);

                b.Property(a => a.Action)
                    .HasConversion(encryptedConverter);

                b.Property(a => a.Details)
                    .HasConversion(encryptedConverter);

                b.Property(a => a.BeforeAction)
                    .HasConversion(encryptedConverter);

                b.Property(a => a.AfterAction)
                    .HasConversion(encryptedConverter);
            });

            // LoginAttempt — sensitive authentication telemetry
            builder.Entity<LoginAttempt>(b =>
            {
                b.Property(l => l.IpAddress)
                    .HasConversion(encryptedConverter);

                b.Property(l => l.OutCome)
                    .HasConversion(encryptedConverter);

                b.Property(l => l.ErrorMessage)
                    .HasConversion(encryptedConverter);
            });

            // AppUser — UserName/NormalizedUserName and Email/NormalizedEmail are intentionally
            // NOT encrypted here because ASP.NET Identity uses them as equality-lookup keys
            // (FindByNameAsync / FindByEmailAsync generate WHERE NormalizedUserName = @value).
            // Non-deterministic AES-256-GCM produces a different ciphertext for every call,
            // so those lookups would always return null.
            // Passwords are already protected by an Argon2id hash and are never stored
            // in plaintext, so omitting column encryption on these fields does not expose credentials.
        }
    }
}
