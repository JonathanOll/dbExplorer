using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

/// <summary>Document stores (DynamoDB): when a read that costs money asks first, and what a restored tab does. Reads here are billed, so both default to the careful side.</summary>
public sealed class DataSettingsPage : SettingsPageViewModel
{
    public DataSettingsPage(SettingsContext ctx)
        : base("data", "Data", "IconDatabase", "How reads on a document store behave.")
    {
        var d = new DataSettings();
        AddGroup("DynamoDB",
            Make.Number(ctx, "Confirm a full Scan above (MB)", "A Scan of a table bigger than this asks first. 0 asks for every non-empty table.",
                s => s.Data.ScanConfirmMegabytes, (s, v) => s with { Data = s.Data with { ScanConfirmMegabytes = (int)Math.Round(v) } },
                DataSettings.MinScanConfirmMegabytes, DataSettings.MaxScanConfirmMegabytes, 10, d.ScanConfirmMegabytes, "MB", keywords: "scan cost size rcu"),
            Make.Toggle(ctx, "Reload restored Query tabs when opened", "Off: a restored tab waits for F5. A Query on a key is cheap; a Scan is never reloaded on its own.",
                s => s.Data.ReloadRestoredQueries, (s, v) => s with { Data = s.Data with { ReloadRestoredQueries = v } }, d.ReloadRestoredQueries, "restore session"));
    }
}
