namespace DbExplorer.App.ViewModels;

/// <summary>The icon names of an action tab (<c>ActionIcons</c>) as the keys of the vectors in Styles/Icons.axaml.</summary>
public static class ActionIconKeys
{
    public static string? For(string? name) => name switch
    {
        "add" => "IconAdd",
        "delete" => "IconDelete",
        "check" => "IconTick",
        "search" => "IconSearch",
        "edit" => "IconEdit",
        "refresh" => "IconRefresh",
        "reset" => "IconUndo",
        "database" => "IconDatabase",
        "table" => "IconTable",
        "user" => "IconUser",
        "mail" => "IconMail",
        "money" => "IconMoney",
        "flag" => "IconFlag",
        "clock" => "IconSchedule",
        "lock" => "IconLock",
        "key" => "IconKey",
        "link" => "IconChain",
        "import" => "IconImport",
        "export" => "IconExport",
        "settings" => "IconSettings",
        "info" => "IconInfo",
        "warning" => "IconWarning",
        _ => null,
    };
}
