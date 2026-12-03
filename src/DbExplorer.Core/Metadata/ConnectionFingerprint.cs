using System.Security.Cryptography;
using System.Text;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Metadata;

/// <summary>
/// Which database a connection points at, as a stable string with no secret in it: the engine, host, port, database, login, sign-in
/// mode and SSH host. A connection edited to another server or database gets another fingerprint, so what was cached for the old one
/// is never offered for the new one. Name, folder, read-only flag, environment and every password do not count: they change nothing
/// about which tables exist (the same line <see cref="Sessions.SessionManager.SameDatabase"/> draws).
/// </summary>
public static class ConnectionFingerprint
{
    public static string Of(ConnectionConfig c)
    {
        var text = string.Join('\u001f', c.Kind, c.Host, c.Port, c.Database, c.User, c.Auth, c.Ssh?.Host);
        // Appended only when there are AWS settings, so the hash of every relational connection stays what it always was (its cache
        // files keep matching). Region, endpoint, profile and role pick the account and the tables of a DynamoDB connection.
        if (c.Aws is { } aws)
            text += '\u001f' + string.Join('\u001e', "aws", aws.Region, aws.Endpoint, aws.Profile, aws.Auth, aws.RoleArn);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
