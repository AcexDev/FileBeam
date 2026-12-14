using System.Data;
using FileBeam.Data;
using FileBeam.Models;
using FileBeam.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FileBeam.Setup;

public static class BootstrapCommand
{
    public static async Task RunAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<FileBeamDbContext>();
        var apiKeyService = scope.ServiceProvider.GetRequiredService<ApiKeyService>();

        await db.Database.MigrateAsync();

        Console.Write("Initial account name: ");
        var accountName = Console.ReadLine()?.Trim();

        if (string.IsNullOrWhiteSpace(accountName))
        {
            throw new InvalidOperationException("An account name is required.");
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        if (await db.Accounts.AnyAsync())
        {
            throw new InvalidOperationException(
                "An account already exists. Bootstrap can only run once.");
        }

        var account = new Account
        {
            Name = accountName,
            IsBootstrapOwner = true
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var issuedKey = await apiKeyService.CreateAsync(
            account.Id,
            new CreateApiKeyData(
                "Initial API key",
                ["uploads:read", "uploads:write", "keys:manage"])
            );

        await transaction.CommitAsync();

        Console.WriteLine();
        Console.WriteLine("Account created. Save this API key; it will not be shown again:");
        Console.WriteLine(issuedKey.Secret);
        Console.WriteLine($"Account ID: {account.Id}");
        Console.WriteLine($"Key ID: {issuedKey.Id}");
    }
}
