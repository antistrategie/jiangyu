namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: Unity loads an asset together with everything it refers to, at any depth, as
// one piece that every other load waits for. One squad leader, army, dossier or config reaches
// nearly all of the game's data, which is a piece of 3 to 5 s. Items, units and skills reach
// little that is not their own, and with those in memory no piece takes longer than 0.5 s.
// Measured over the 6,497 paths that load for WOMENACE, 2026-12-22.
/// <summary>The order in which the game's data loads in small pieces.</summary>
internal static class GameDataLoadOrder
{
    /// <summary>The folders whose assets refer to little outside them, in the order they load.</summary>
    public static readonly string[] First =
    {
        "data/items/accessories/",
        "data/items/armor/",
        "data/items/weapons/",
        "data/entities/",
        "data/skills/",
    };

    // Rough seconds a path takes behind the loading bar, by the first folder it is in. Units bring
    // their models along, and conversations are two thirds of the paths and next to none of the
    // time. Fitted to a boot with 6,269 paths left, 2026-12-22.
    private static readonly (string Folder, double Seconds)[] Weights =
    {
        ("data/entities/", 0.011),
        ("data/items/", 0.004),
        ("data/skills/", 0.0004),
        (Conversations, 0.00016),
        ("", 0.002),
    };

    private const string Configs = "data/configs/";
    private const string Conversations = "data/conversations/";

    public static IEnumerable<string> Sort(IEnumerable<string> paths) => paths.OrderBy(Rank);

    /// <summary>About how many seconds a path takes to load.</summary>
    public static double Seconds(string path)
        => Weights.First(weight => path.StartsWith(weight.Folder, StringComparison.Ordinal)).Seconds;

    private static int Rank(string path)
    {
        var first = Array.FindIndex(First, folder => path.StartsWith(folder, StringComparison.Ordinal));
        if (first >= 0)
            return first;
        if (path.StartsWith(Conversations, StringComparison.Ordinal))
            return First.Length + 2;
        return path.StartsWith(Configs, StringComparison.Ordinal) ? First.Length + 1 : First.Length;
    }
}
