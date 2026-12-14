namespace FileBeam.Models;

public sealed class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Status { get; set; } = "active";

    public bool IsBootstrapOwner { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ApiKey> ApiKeys { get; set; } = new List<ApiKey>();

    public ICollection<UploadRecord> Uploads { get; set; } = new List<UploadRecord>();
}
