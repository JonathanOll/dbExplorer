namespace DbExplorer.App.ViewModels;

/// <summary>What the SQL of a tile can do, so that writes are seen at a glance.</summary>
public enum ActionRisk
{
    Read,
    Write,
    Destructive,
}
