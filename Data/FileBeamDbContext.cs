using FileBeam.Models;
using Microsoft.EntityFrameworkCore;

namespace FileBeam.Data;

public sealed class FileBeamDbContext(DbContextOptions<FileBeamDbContext> options)
    : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<UploadRecord> Uploads => Set<UploadRecord>();

    public DbSet<AccountCreationIdempotency> AccountCreationIdempotencies =>
        Set<AccountCreationIdempotency>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(entity =>
        {
            entity.ToTable("accounts");
            entity.HasKey(account => account.Id);

            entity.Property(account => account.Id)
                .HasColumnName("id")
                .ValueGeneratedNever();

            entity.Property(account => account.Name)
                .HasColumnName("name")
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(account => account.Status)
                .HasColumnName("status")
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(account => account.IsBootstrapOwner)
                .HasColumnName("is_bootstrap_owner")
                .HasDefaultValue(false)
                .IsRequired();

            entity.HasIndex(account => account.IsBootstrapOwner)
                .IsUnique()
                .HasFilter("\"is_bootstrap_owner\" = TRUE")
                .HasDatabaseName("ux_accounts_single_bootstrap_owner");

            entity.Property(account => account.CreatedAt)
                .HasColumnName("created_at")
                .IsRequired();
        });

        modelBuilder.Entity<ApiKey>(entity =>
        {
            entity.ToTable("api_keys");
            entity.HasKey(key => key.Id);

            entity.Property(key => key.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(key => key.AccountId).HasColumnName("account_id");
            entity.Property(key => key.Label).HasColumnName("label").HasMaxLength(200).IsRequired();
            entity.Property(key => key.KeyPrefix).HasColumnName("key_prefix").HasMaxLength(32).IsRequired();
            entity.Property(key => key.KeyHash).HasColumnName("key_hash").HasMaxLength(64).IsRequired();
            entity.Property(key => key.Scopes).HasColumnName("scopes").HasColumnType("text[]").IsRequired();
            entity.Property(key => key.CreatedAt).HasColumnName("created_at").IsRequired();
            entity.Property(key => key.LastUsedAt).HasColumnName("last_used_at");
            entity.Property(key => key.RevokedAt).HasColumnName("revoked_at");

            entity.HasIndex(key => key.KeyHash)
                .IsUnique()
                .HasDatabaseName("ux_api_keys_key_hash");

            entity.HasIndex(key => key.KeyPrefix)
                .HasDatabaseName("ix_api_keys_key_prefix");

            entity.HasOne(key => key.Account)
                .WithMany(account => account.ApiKeys)
                .HasForeignKey(key => key.AccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountCreationIdempotency>(entity =>
        {
            entity.ToTable("account_creation_idempotency");
            entity.HasKey(record => record.Id);

            entity.Property(record => record.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(record => record.OwnerAccountId).HasColumnName("owner_account_id");
            entity.Property(record => record.IdempotencyKeyHash)
                .HasColumnName("idempotency_key_hash")
                .HasMaxLength(64)
                .IsRequired();
            entity.Property(record => record.RequestHash)
                .HasColumnName("request_hash")
                .HasMaxLength(64)
                .IsRequired();
            entity.Property(record => record.AccountId).HasColumnName("account_id");
            entity.Property(record => record.ApiKeyId).HasColumnName("api_key_id");
            entity.Property(record => record.ProtectedApiKey)
                .HasColumnName("protected_api_key")
                .HasMaxLength(500)
                .IsRequired();
            entity.Property(record => record.CreatedAt).HasColumnName("created_at").IsRequired();

            entity.HasIndex(record => new { record.OwnerAccountId, record.IdempotencyKeyHash })
                .IsUnique()
                .HasDatabaseName("ux_account_creation_idempotency_owner_key");

            entity.HasOne<Account>()
                .WithMany()
                .HasForeignKey(record => record.OwnerAccountId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Account>()
                .WithMany()
                .HasForeignKey(record => record.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApiKey>()
                .WithMany()
                .HasForeignKey(record => record.ApiKeyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UploadRecord>(entity =>
        {
            entity.ToTable("uploads");
            entity.HasKey(upload => upload.Id);

            entity.Property(upload => upload.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(upload => upload.AccountId).HasColumnName("account_id");
            entity.Property(upload => upload.ApiKeyId).HasColumnName("api_key_id");
            entity.Property(upload => upload.StorageProvider)
                .HasColumnName("storage_provider")
                .HasMaxLength(50)
                .IsRequired();
            entity.Property(upload => upload.StorageObjectId)
                .HasColumnName("storage_object_id")
                .HasMaxLength(200)
                .IsRequired();
            entity.Property(upload => upload.StorageKey)
                .HasColumnName("storage_key")
                .HasMaxLength(500)
                .IsRequired();
            entity.Property(upload => upload.Url)
                .HasColumnName("url")
                .HasMaxLength(2000)
                .IsRequired();
            entity.Property(upload => upload.OriginalFileName)
                .HasColumnName("original_file_name")
                .HasMaxLength(500)
                .IsRequired();
            entity.Property(upload => upload.ContentType)
                .HasColumnName("content_type")
                .HasMaxLength(200);
            entity.Property(upload => upload.ResourceType)
                .HasColumnName("resource_type")
                .HasMaxLength(30)
                .IsRequired();
            entity.Property(upload => upload.Format)
                .HasColumnName("format")
                .HasMaxLength(50);
            entity.Property(upload => upload.Bytes).HasColumnName("bytes").IsRequired();
            entity.Property(upload => upload.Status)
                .HasColumnName("status")
                .HasMaxLength(20)
                .HasDefaultValue("ready")
                .IsRequired();
            entity.Property(upload => upload.DirectUploadExpiresAt)
                .HasColumnName("direct_upload_expires_at");
            entity.Property(upload => upload.CreatedAt).HasColumnName("created_at").IsRequired();

            entity.HasIndex(upload => new { upload.StorageProvider, upload.StorageObjectId })
                .IsUnique()
                .HasDatabaseName("ux_uploads_storage_provider_object_id");

            entity.HasIndex(upload => new { upload.AccountId, upload.CreatedAt })
                .HasDatabaseName("ix_uploads_account_created_at");

            entity.HasOne(upload => upload.Account)
                .WithMany(account => account.Uploads)
                .HasForeignKey(upload => upload.AccountId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(upload => upload.ApiKey)
                .WithMany()
                .HasForeignKey(upload => upload.ApiKeyId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
