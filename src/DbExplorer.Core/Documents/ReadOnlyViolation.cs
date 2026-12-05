using DbExplorer.Core.Model;

namespace DbExplorer.Core.Documents;

/// <summary>The one refusal of a write on a read-only connection (shared by the Core seam and the App gate wording).</summary>
public static class ReadOnlyViolation
{
    public const string Text = "This connection is read-only.";

    /// <summary>Throws <see cref="InvalidOperationException"/> when <paramref name="config"/> is flagged read-only.</summary>
    public static void ThrowIf(ConnectionConfig config)
    {
        if (config.ReadOnly) throw new InvalidOperationException(Text);
    }
}
