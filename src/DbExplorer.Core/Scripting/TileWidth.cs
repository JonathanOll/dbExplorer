namespace DbExplorer.Core.Scripting;

/// <summary>The width of a tile of an action tab, in a 12-column flow. The value is the number of columns.</summary>
public enum TileWidth
{
    Third = 4,
    Half = 6,
    TwoThirds = 8,
    Full = 12,
}

/// <summary>The written form of <see cref="TileWidth"/> (action files and the Claude tool) and the default width.</summary>
public static class TileWidths
{
    public static readonly IReadOnlyList<string> Names = ["third", "half", "two_thirds", "full"];

    public static string Name(TileWidth width) => width switch
    {
        TileWidth.Third => "third",
        TileWidth.Half => "half",
        TileWidth.TwoThirds => "two_thirds",
        _ => "full",
    };

    public static TileWidth? Parse(string? name) => name switch
    {
        "third" => TileWidth.Third,
        "half" => TileWidth.Half,
        "two_thirds" => TileWidth.TwoThirds,
        "full" => TileWidth.Full,
        _ => null,
    };

    /// <summary>For a tile nobody sized: one fills the tab, two or four pair up, else three in a row.</summary>
    public static TileWidth Default(int count) => count switch
    {
        1 => TileWidth.Full,
        2 or 4 => TileWidth.Half,
        _ => TileWidth.Third,
    };
}
