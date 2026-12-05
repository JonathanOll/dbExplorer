namespace DbExplorer.Core.Documents;

/// <summary>Time to live of a table; <see cref="Unknown"/> when it could not be read (not the same as off).</summary>
public enum TtlStatus { Unknown, Disabled, Enabling, Enabled, Disabling }
