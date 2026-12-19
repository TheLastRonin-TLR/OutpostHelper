namespace OutpostHelper;

internal sealed record Faction(string Name, string[] Units);

internal sealed record Recruit(string Name, string Grade = "")
{
    public string Label => this.WithGrade(this.Name);
    public string ShortLabel => this.WithGrade(ShortName(this.Name));

    internal static string ShortName(string name)
    {
        foreach (var prefix in FactionPrefixes)
            if (name.StartsWith(prefix, StringComparison.Ordinal)) return name[prefix.Length..];
        return name;
    }

    private static readonly string[] FactionPrefixes = ["Faridun ", "Ezomyte ", "Maraketh ", "Karui "];

    private string WithGrade(string name) => this.Grade.Length == 0 ? name : $"{this.Grade} {name}";
}

public enum NeutralRole { All, Melee, Ranged }
public enum NeutralSort { Name, BestValue }
public enum RecruitRank { Regular, Veteran, Elite }

internal sealed record NeutralRecruit(int Row, int VeteranRow, string Name, NeutralRole Role, int Power, int Gold)
{
    internal decimal PowerAtRank(RecruitRank rank) => this.Power * (rank switch
    {
        RecruitRank.Veteran => 1.5m,
        RecruitRank.Elite => 2m,
        _ => 1m,
    });

    internal decimal PowerPerThousandGold(RecruitRank rank) => this.PowerAtRank(rank) * 1000m / this.Gold;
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

    // English ConquerorsAtlasRecruits, ConquerorsTroopTypes and ConquerorsTroopTags from 1.0.0.5.3.
    // Elite follows Veteran in the recruitment table; all three ranks share the outpost price.
    internal static readonly NeutralRecruit[] Neutral =
    [
        new(0, 50, "Azak Spearfighter", NeutralRole.Melee, 7, 175),
        new(1, 52, "Azak Throatcutter", NeutralRole.Melee, 3, 75),
        new(2, 54, "Azak Mauler", NeutralRole.Melee, 11, 275),
        new(3, 56, "Azak Shaman", NeutralRole.Ranged, 7, 175),
        new(4, 58, "Elephant Tortoise", NeutralRole.Melee, 32, 800),
        new(5, 60, "Quadrilla", NeutralRole.Melee, 10, 250),
        new(6, 62, "Lost Men Brute", NeutralRole.Melee, 6, 150),
        new(7, 64, "Lost Men Zealot", NeutralRole.Ranged, 7, 175),
        new(8, 66, "Drudge Osseodon", NeutralRole.Melee, 12, 300),
        new(9, 68, "Wardrum Kin", NeutralRole.Melee, 9, 225),
        new(10, 70, "Shaman Kin", NeutralRole.Ranged, 5, 125),
        new(11, 72, "Feral Kin", NeutralRole.Melee, 2, 50),
        new(12, 74, "Subdued Behemoth", NeutralRole.Melee, 18, 450),
        new(13, 76, "Gargoyle Demon", NeutralRole.Melee, 8, 200),
        new(14, 78, "Spined Necromancer", NeutralRole.Melee, 6, 150),
        // The two Vampire/Ghoul recruitment IDs still reference the factionless troop.
        new(15, 92, "Skulking Ghoul", NeutralRole.Melee, 1, 25),
        new(48, 80, "Gemling Sniper", NeutralRole.Ranged, 9, 225),
        new(49, 82, "Gemling Shieldbearer", NeutralRole.Melee, 11, 275),
    ];

    internal static IEnumerable<NeutralRecruit> GetNeutral(NeutralRole role, NeutralSort sort, RecruitRank rank)
    {
        var units = Neutral.Where(unit => role == NeutralRole.All || unit.Role == role);
        return sort == NeutralSort.BestValue
            ? units.OrderByDescending(unit => unit.PowerPerThousandGold(rank))
                .ThenByDescending(unit => unit.PowerAtRank(rank)).ThenBy(unit => unit.Name, StringComparer.Ordinal)
            : units.OrderBy(unit => unit.Name, StringComparer.Ordinal);
    }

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
        foreach (var unit in Neutral)
        {
            var regular = new Recruit(unit.Name);
            rows.Add((byte)unit.Row, regular);
            rows.Add((byte)unit.VeteranRow, regular with { Grade = "Veteran" });
            rows.Add((byte)(unit.VeteranRow + 1), regular with { Grade = "Elite" });
        }

        return rows;
    }
}
