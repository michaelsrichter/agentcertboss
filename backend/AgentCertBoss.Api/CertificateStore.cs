using System.Text.Json;

namespace AgentCertBoss.Api;

public interface ICertificateStore
{
    Task<CertificateState> ReadAsync(CancellationToken cancellationToken = default);
    Task<T> UpdateAsync<T>(
        Func<CertificateState, (CertificateState State, T Result)> update,
        CancellationToken cancellationToken = default);
}

public sealed class JsonCertificateStore(string filePath) : ICertificateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<CertificateState> ReadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ReadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<T> UpdateAsync<T>(
        Func<CertificateState, (CertificateState State, T Result)> update,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var (next, result) = update(await ReadCoreAsync(cancellationToken));
            await WriteCoreAsync(next, cancellationToken);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CertificateState> ReadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return CertificateState.Empty;
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<CertificateState>(stream, JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("Certificate inventory file is empty or invalid.");
    }

    private async Task WriteCoreAsync(CertificateState state, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(filePath)
            ?? throw new InvalidOperationException("The certificate inventory path must include a directory.");
        Directory.CreateDirectory(directory);
        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(
                tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, state, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
