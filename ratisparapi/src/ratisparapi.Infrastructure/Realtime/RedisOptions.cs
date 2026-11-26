namespace ratisparapi.Infrastructure.Realtime;

public sealed class RedisOptions
{
    public const string Section = "Redis";
    /// <summary>Enable for multi-server deployments (SignalR backplane + shared presence). Single-server deployments can leave this off.</summary>
    public bool Enabled { get; set; }
    public string? ConnectionString { get; set; }
    public string InstanceName { get; set; } = "ratispar:";
}
