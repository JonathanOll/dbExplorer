namespace DbExplorer.App.ViewModels;

/// <summary>Editing the SQL of a step through a script tab.</summary>
public sealed partial class ActionTabViewModel
{
    /// <summary>The way back from the script opened on a step.</summary>
    internal StepLink LinkStep(Guid id) => new(
        () => !_closed && Cards.Any(c => c.Id == id),
        (from, sql) =>
        {
            var card = Cards.First(c => c.Id == id);
            if (string.IsNullOrWhiteSpace(sql)) return $"\"{card.Label}\" cannot be saved without SQL.";
            if (card.IsRunning) return $"\"{card.Label}\" is running: stop it or wait, then save.";
            if (card.Sql != from && card.Sql != sql)
                return $"The SQL of \"{card.Label}\" changed since this script was opened: open it again, or use Save as.";
            card.ReplaceSql(sql);
            return null;
        });
}
