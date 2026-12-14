using System.Security.Cryptography;
using System.Text;

namespace FileBeam.Services;

public sealed class AccountCreationSecretProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[]? _key;

    public AccountCreationSecretProtector(
        IConfiguration configuration,
        ILogger<AccountCreationSecretProtector> logger)
    {
        var encodedKey = configuration["AccountCreation:EncryptionKey"];
        if (string.IsNullOrWhiteSpace(encodedKey))
        {
            logger.LogWarning(
                "Account creation is disabled because AccountCreation:EncryptionKey is not configured.");
            return;
        }

        try
        {
            var key = Convert.FromBase64String(encodedKey);
            if (key.Length == 32)
            {
                _key = key;
                return;
            }

            logger.LogError(
                "Account creation is disabled because AccountCreation:EncryptionKey must decode to exactly 32 bytes.");
        }
        catch (FormatException exception)
        {
            logger.LogError(
                exception,
                "Account creation is disabled because AccountCreation:EncryptionKey is not valid base64.");
        }
    }

    public bool IsConfigured => _key is not null;

    public string Protect(string plaintext)
    {
        var key = _key ?? throw new InvalidOperationException(
            "Account creation encryption is not configured.");
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        var protectedBytes = new byte[NonceSize + TagSize + ciphertext.Length];
        nonce.CopyTo(protectedBytes, 0);
        tag.CopyTo(protectedBytes, NonceSize);
        ciphertext.CopyTo(protectedBytes, NonceSize + TagSize);
        return Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string protectedValue)
    {
        var key = _key ?? throw new InvalidOperationException(
            "Account creation encryption is not configured.");
        var protectedBytes = Convert.FromBase64String(protectedValue);
        if (protectedBytes.Length < NonceSize + TagSize)
            throw new CryptographicException("Protected API key data is invalid.");

        var nonce = protectedBytes.AsSpan(0, NonceSize);
        var tag = protectedBytes.AsSpan(NonceSize, TagSize);
        var ciphertext = protectedBytes.AsSpan(NonceSize + TagSize);
        var plaintext = new byte[ciphertext.Length];

        using (var aes = new AesGcm(key, TagSize))
            aes.Decrypt(nonce, ciphertext, tag, plaintext);

        return Encoding.UTF8.GetString(plaintext);
    }
}
