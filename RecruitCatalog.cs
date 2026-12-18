namespace OutpostHelper;

internal sealed record Faction(string Name, string[] Units);

internal sealed record Recruit(string Name, string Grade = "")
{
    public string Label => this.Grade.Length == 0 ? this.Name : $"{this.Grade} {this.Name}";
}

internal static class RecruitCatalog
{
    internal static readonly Faction Maraketh = new("Maraketh",
    [
        "Faridun Spearwoman", "Faridun Javelineer", "Faridun Swordsman",
        "Faridun Tormentor", "Serpent Clan", "Chained Chimera",
    ]);
    private static readonly Faction Ezomyte = new("Ezomyte",
    [
        "Ezomyte Soldier", "Ezomyte Sharpshooter", "Hedge Knight", "Cultist Archer", "Ezomyte Cleaver",
        "Iron Thaumaturgist", "Seraph of Blind Devotion", "Skeleton Spriggan", "Cultist Witch",
    ]);
    private static readonly Faction Karui = new("Karui",
    [
        "Tasalio Trawler", "Spearfisher", "Karui Warrior", "Ancestral Hornbearer",
        "Ancestral Warrior", "Ancestral Channeler", "Primal Spirit",
    ]);

    internal static readonly Faction[] Factions = [Maraketh, Ezomyte, Karui];
    internal const int RowCount = 112;

    // Row order from Data/Balance/ConquerorsAtlasRecruits.datc64 in the 1.0.0.5.3 game bundle.
    private static readonly Dictionary<byte, Recruit> RecruitsByRow = LoadRecruits();

    internal static Recruit? Get(byte row) => RecruitsByRow.GetValueOrDefault(row);

    private static Dictionary<byte, Recruit> LoadRecruits()
    {
        var rows = new Dictionary<byte, Recruit>();
        foreach (var (firstRow, faction) in new[] { (16, Ezomyte), (25, Maraketh), (31, Karui) })
            for (var i = 0; i < faction.Units.Length; i++)
                rows.Add((byte)(firstRow + i), new(faction.Units[i]));

        foreach (var (firstVariantRow, regularRow) in new[] { (84, 19), (86, 22), (88, 30), (90, 34) })
        {
            var regular = rows[(byte)regularRow];
            rows.Add((byte)firstVariantRow, regular with { Grade = "Veteran" });
            rows.Add((byte)(firstVariantRow + 1), regular with { Grade = "Elite" });
        }
        return rows;
    }
}
