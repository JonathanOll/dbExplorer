using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Documents.DynamoDb;

/// <summary>
/// The DynamoDB client of one session. The constructor only stores the settings: the credentials and the SDK client are
/// built on the first call, once, and kept for the session's life (an SSO exchange costs about 0.6 s per resolution).
/// </summary>
internal sealed class DynamoDbClient : IDocumentClient
{
    private readonly ConnectionConfig _config;
    private readonly Func<(AWSCredentials Credentials, string Region)> _resolve;
    private readonly int _pageSize;
    private readonly SemaphoreSlim _buildGate = new(1, 1);
    private readonly object _lock = new();
    private AmazonDynamoDBClient? _client;
    private string _region = "";
    private bool _disposed;

    public DynamoDbClient(ConnectionConfig config, string? secret) : this(config, secret, pageSize: 100)
    {
    }

    /// <param name="resolve">Resolves the credentials and region; tests count or hold it. Defaults to the connection's own.</param>
    internal DynamoDbClient(ConnectionConfig config, string? secret, int pageSize,
        Func<(AWSCredentials Credentials, string Region)>? resolve = null)
    {
        _config = config;
        _resolve = resolve ?? (() => AwsCredentialSource.Resolve(config, secret));
        _pageSize = pageSize;
    }

    /// <summary>Whether an SDK client is built and kept (for tests).</summary>
    internal bool HasClient => Volatile.Read(ref _client) is not null;

    public Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken ct) =>
        Run(client => ListAllAsync(async (cursor, token) =>
        {
            var response = await client.ListTablesAsync(
                new ListTablesRequest { ExclusiveStartTableName = cursor, Limit = _pageSize }, token).ConfigureAwait(false);
            return (response.TableNames, response.LastEvaluatedTableName);
        }, ct), ct);

    public Task TestAsync(CancellationToken ct) =>
        Run(async client =>
        {
            await client.ListTablesAsync(new ListTablesRequest { Limit = 1 }, ct).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>Reads every page: the cursor of each call is the last name of the previous one. A null page is empty.</summary>
    internal static async Task<IReadOnlyList<string>> ListAllAsync(
        Func<string?, CancellationToken, Task<(IReadOnlyList<string>? Names, string? Last)>> page, CancellationToken ct)
    {
        var all = new List<string>();
        string? cursor = null;
        do
        {
            ct.ThrowIfCancellationRequested();
            var (names, last) = await page(cursor, ct).ConfigureAwait(false);
            if (names is not null) all.AddRange(names);
            cursor = last;
        } while (cursor is not null);

        ct.ThrowIfCancellationRequested();
        return all;
    }

    private async Task<T> Run<T>(Func<AmazonDynamoDBClient, Task<T>> call, CancellationToken ct)
    {
        try
        {
            var client = await EnsureClientAsync(ct).ConfigureAwait(false);
            return await call(client).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ObjectDisposedException) when (_disposed)
        {
            throw;
        }
        // The SDK client disposed under a request may fail it as a cancellation or a network error: not a real failure.
        catch (Exception e) when (_disposed)
        {
            throw new ObjectDisposedException(nameof(DynamoDbClient), e);
        }
        catch (Exception e)
        {
            throw DynamoDbErrors.Classify(e, Aws with { Region = _region.Length > 0 ? _region : Aws.Region });
        }
    }

    private AwsConfig Aws => _config.Aws ?? new AwsConfig();

    // A SemaphoreSlim rather than a Lazy<Task>: a cancelled or failed first build must not stick, the next call retries.
    private async Task<AmazonDynamoDBClient> EnsureClientAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _client) is { } ready) return ready;
        await _buildGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client is not null) return _client;

            var (credentials, region) = _resolve();
            // The first resolution here, not in the SDK call, so that its failure (an expired SSO sign-in) is
            // classified at the credentials stage rather than as a failed request.
            try
            {
                await credentials.GetCredentialsAsync().WaitAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (e is ConnectionStageException) throw;
                var classified = DynamoDbErrors.Classify(e, Aws);
                throw classified.Stage == ConnectionStage.Database
                    ? new ConnectionStageException(ConnectionStage.AwsCredentials, e.Message, e)
                    : classified;
            }

            var client = new AmazonDynamoDBClient(credentials, AwsCredentialSource.ClientConfig(Aws, region));
            lock (_lock)
            {
                if (_disposed)
                {
                    client.Dispose();
                    throw new ObjectDisposedException(nameof(DynamoDbClient));
                }

                _region = region;
                Volatile.Write(ref _client, client);
            }

            return client;
        }
        finally
        {
            _buildGate.Release();
        }
    }

    public void Dispose()
    {
        AmazonDynamoDBClient? client;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            client = _client;
            _client = null;
        }

        // The gate is not disposed: a build in flight still releases it, then sees _disposed and drops its client.
        client?.Dispose();
    }
}
