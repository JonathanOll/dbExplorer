using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Raw;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using DbExplorer.App;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace UiShots;

internal static partial class Scenes
{
    internal enum EditShot { Valid, Error, Conflict, DeleteConfirm, Production, Menu }

    private sealed record EditRig(DocumentTabViewModel Tab, DocumentSession Session, SampleDocumentDriver Driver, DocumentTabView View);

    /// <summary>A DynamoDB "customers" tab with real dialogs and the write gate, on a hand-built session (nothing reaches AWS).</summary>
    private static async Task<EditRig> EditTab(Demo d, bool production, bool readOnly)
    {
        var config = new ConnectionConfig(new Guid("6d1f0c2e-6a55-4e1b-9a63-0f2f5b8a7c11"), "Orders (AWS)", DbKind.DynamoDb, "Production",
            null, null, "eu-west-3", null, null, false, false, readOnly)
        {
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
            Environment = production ? DbEnvironment.Production : DbEnvironment.Development,
        };
        d.Tree.Config.Connections.Add(config);
        d.Tree.Rebuild();
        await Open(d);
        d.AllConnectionNodes().First(n => n.Config == d.Shop).IsExpanded = false;
        var node = d.AllConnectionNodes().First(n => n.Config.Id == config.Id);
        var driver = new SampleDocumentDriver();
        var session = new DocumentSession(config, driver, driver, ["customers", "events", "invoices", "orders"]);
        ConnectionTreeViewModel.ApplyDocumentTables(node, session);
        node.State = ConnectionState.Connected;
        node.Children[0].IsExpanded = true;

        var gate = new DocumentWriteGate(new ProductionGuard(new ProductionDialogService(d.Window)));
        var hooks = new DocumentTabHooks((_, _) => Task.FromResult(session), new DialogService(d.Window), d.Main.Status, gate,
            _ => session, null, new EditDialogService(d.Window));
        var tab = new DocumentTabViewModel(config, "customers", hooks);
        d.Main.Tabs.Add(tab);
        d.Main.ActiveTab = tab;
        d.Tree.SelectedNode = node.Children[0].Children.First(c => c.Title == "customers");
        tab.PartitionText = "eu-west";
        await tab.ApplyAsync();
        await Settle();
        var view = d.Window.GetVisualDescendants().OfType<DocumentTabView>().First();
        view.GetVisualDescendants().OfType<ResultGrid>().First(g => g.Name == "ItemsGrid").SelectRow(1);
        await Settle();
        return new EditRig(tab, session, driver, view);
    }

    private static async Task<Window?> DocumentEdit(Demo d, EditShot shot)
    {
        var rig = await EditTab(d, production: shot == EditShot.Production, readOnly: shot == EditShot.Menu);
        var tab = rig.Tab;
        if (shot == EditShot.Menu) return await DocumentMenu(d, rig);

        if (shot == EditShot.DeleteConfirm)
        {
            _ = tab.DeleteItemAsync(1);
            await Settle();
            var confirm = d.Window.OwnedWindows.Last();
            var buttons = confirm.GetVisualDescendants().OfType<Button>().ToList();
            buttons.First(b => Equals(b.Content, "Delete")).Focus(NavigationMethod.Tab);
            buttons.First(b => Equals(b.Content, "Cancel")).Focus(NavigationMethod.Tab);
            await Settle();
            return confirm;
        }

        _ = tab.EditItemAsync(1);
        await Settle();
        var dialog = d.Window.OwnedWindows.Last();
        var vm = (DocumentItemEditorViewModel)dialog.DataContext!;
        var text = vm.Text;
        var name = System.Text.RegularExpressions.Regex.Match(text, @"""name"": \{\s*""S"": ""[^""]*");
        if (!name.Success) throw new InvalidOperationException("no name attribute in the editor text: " + text);
        var edited = text.Remove(name.Index, name.Length).Insert(name.Index, name.Value + " (billing)");
        vm.Text = shot == EditShot.Error ? text.Replace("\"name\"", "name") : edited;
        vm.Validate();
        await Settle();

        if (shot == EditShot.Error)
        {
            var save = dialog.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Save"));
            ToolTip.SetPlacement(save, PlacementMode.Top);
            ToolTip.SetIsOpen(save, true);
            await Settle();
            if (ToolTipOf(save) is { } tip && TopLevel.GetTopLevel(tip) is { } host) Overlays.Add(host);
        }
        else if (shot == EditShot.Conflict)
        {
            var stored = (DocumentItem)tab.Items[0];
            rig.Driver.WriteResult = _ => new DocumentWriteResult(WriteOutcome.ConditionFailed, stored, null);
            await vm.SaveCommand.ExecuteAsync(null);
            await Settle();
        }
        else if (shot == EditShot.Production)
        {
            _ = vm.SaveCommand.ExecuteAsync(null);
            await Settle();
            var prod = dialog;   // the confirmation is owned by the editor, on top of it
            while (prod.OwnedWindows.LastOrDefault(w => w.IsVisible) is { } child) prod = child;
            var buttons = prod.GetVisualDescendants().OfType<Button>().ToList();
            if (buttons.FirstOrDefault(b => b.IsCancel) is { } cancel) cancel.Focus(NavigationMethod.Tab);
            await Settle();
            return prod;
        }
        return dialog;
    }

    // The grid menu of a read-only connection: every entry there, dimmed, one with its reason in a tooltip.
    private static async Task<Window?> DocumentMenu(Demo d, EditRig rig)
    {
        var grid = rig.View.GetVisualDescendants().OfType<ResultGrid>().First(g => g.Name == "ItemsGrid");
        var cell = grid.GetVisualDescendants().OfType<GridCell>().First();
        typeof(ResultGrid).GetField("_contextCell", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(grid, cell);
        var owner = new[] { (Control)grid }.Concat(grid.GetVisualDescendants().OfType<Control>()).First(c => c.ContextMenu is not null);
        var menu = owner.ContextMenu!;
        // Open() alone skips the Opening handler that decides which entries show: raise the request a right click raises
        cell.RaiseEvent(new ContextRequestedEventArgs(new PointerEventArgs(InputElement.PointerPressedEvent, cell,
            new Pointer(0, PointerType.Mouse, true), grid, new Point(5, 5), 0,
            new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed), KeyModifiers.None)));
        await Settle();
        if (TopLevel.GetTopLevel(menu) is { } menuHost) Overlays.Add(menuHost);
        var edit = menu.Items.OfType<MenuItem>().First(i => Equals(i.Header, "Edit…"));
        ToolTip.SetPlacement(edit, PlacementMode.Right);
        ToolTip.SetIsOpen(edit, true);
        await Settle();
        if (ToolTipOf(edit) is { } tip && TopLevel.GetTopLevel(tip) is { } tipHost) Overlays.Add(tipHost);
        return null;
    }

    // A PartiQL UPDATE on a production connection: the confirmation, or (result) the run once confirmed.
    private static async Task<Window?> PartiQlWrite(Demo d, bool confirm)
    {
        var config = new ConnectionConfig(new Guid("6d1f0c2e-6a55-4e1b-9a63-0f2f5b8a7c11"), "Orders (AWS)", DbKind.DynamoDb, "Production",
            null, null, "eu-west-3", null, null, false, false, false)
        {
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
            Environment = DbEnvironment.Production,
        };
        d.Tree.Config.Connections.Add(config);
        d.Tree.Rebuild();
        await Open(d);
        d.AllConnectionNodes().First(n => n.Config == d.Shop).IsExpanded = false;
        var node = d.AllConnectionNodes().First(n => n.Config.Id == config.Id);
        var driver = new SampleDocumentDriver();
        var session = new DocumentSession(config, driver, driver, ["customers", "events", "invoices", "orders"]);
        ConnectionTreeViewModel.ApplyDocumentTables(node, session);
        node.State = ConnectionState.Connected;
        node.Children[0].IsExpanded = true;
        d.Tree.SelectedNode = node;

        var guard = new ProductionGuard(new AutoConfirmProduction(confirm ? null : d.Window));
        var hooks = new PartiQlTabHooks((_, _) => Task.FromResult(session), _ => session, new DialogService(d.Window), d.Main.Status,
            WriteGate: new DocumentWriteGate(confirm ? new ProductionGuard(new ProductionDialogService(d.Window)) : guard));
        var tab = new PartiQlTabViewModel(config, hooks, 1)
        {
            Text = "UPDATE \"orders\"\nSET status = 'shipped'\nWHERE customer_id = 'C-1001' AND created_at = 1760000000;",
        };
        d.Main.Tabs.Add(tab);
        d.Main.ActiveTab = tab;
        await session.DescribeAsync("orders", CancellationToken.None);
        await Settle();
        tab.CaretOffset = 5;
        if (confirm)
        {
            _ = tab.RunScriptAsync();
            await Settle();
            var dialog = d.Window.OwnedWindows.Last();
            if (dialog.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsCancel) is { } cancel) cancel.Focus(NavigationMethod.Tab);
            await Settle();
            return dialog;
        }
        await tab.RunScriptAsync();
        await Settle();
        return null;
    }

    private sealed class AutoConfirmProduction(Window? _) : IProductionDialogs
    {
        public Task<ProductionWriteAnswer> ConfirmProductionWriteAsync(ProductionWriteRequest request) =>
            Task.FromResult(new ProductionWriteAnswer(true));
    }
}
