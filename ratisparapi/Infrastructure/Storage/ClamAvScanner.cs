using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Storage;

/// <summary>Scans files with a ClamAV daemon using the INSTREAM protocol (no extra package). Free and self-hostable on Windows or Linux.</summary>
public sealed class ClamAvScanner(IOptions<ModerationOptions> options) : IMalwareScanner
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.ClamAvEndpoint);

    public async Task<MalwareScanResult> ScanAsync(string localPath, CancellationToken ct = default)
    {
        if (!IsConfigured) return new MalwareScanResult(false, false, null, "Malware scanning is not configured.");
        var parts = options.Value.ClamAvEndpoint!.Split(':');
        var host = parts[0];
        var port = parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : 3310;
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            await client.ConnectAsync(host, port, timeout.Token);
            await using var stream = client.GetStream();
            await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), timeout.Token);

            await using var file = File.OpenRead(localPath);
            var buffer = new byte[64 * 1024];
            var size = new byte[4];
            int read;
            while ((read = await file.ReadAsync(buffer, timeout.Token)) > 0)
            {
                BinaryPrimitives.WriteInt32BigEndian(size, read);
                await stream.WriteAsync(size, timeout.Token);
                await stream.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            }
            BinaryPrimitives.WriteInt32BigEndian(size, 0);
            await stream.WriteAsync(size, timeout.Token);

            using var reader = new StreamReader(stream, Encoding.ASCII);
            var reply = (await reader.ReadToEndAsync(timeout.Token)).Trim('\0', ' ', '\n');
            if (reply.EndsWith("OK", StringComparison.Ordinal)) return new MalwareScanResult(true, true, null, null);
            if (reply.EndsWith("FOUND", StringComparison.Ordinal))
                return new MalwareScanResult(true, false, reply.Replace("stream:", "").Replace("FOUND", "").Trim(), null);
            return new MalwareScanResult(false, false, null, "Scanner error: " + reply);
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new MalwareScanResult(false, false, null, "Scanner unavailable: " + ex.Message);
        }
    }
}
