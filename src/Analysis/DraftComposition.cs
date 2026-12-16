namespace League_Data_Recorder;

// Editable scouting assumptions for standard builds. A champion may cover
// several roles. These tags are independent of the live OP.GG win rates.
internal sealed record DraftChampion(string Name, string Roles, string Kit)
{
    // T = top, J = jungle, M = mid, B = bot carry, S = support.
    internal bool Fits(string role) => Roles.Contains(role switch
        { "Top" => 'T', "Jungle" => 'J', "Mid" => 'M', "ADC" => 'B', "Support" => 'S', _ => '?' });

    // First letter = physical, magic or hybrid. Remaining tags are
    // Frontline, Engage, hard Control, sustained Damage, Poke, diVe, pRotection.
    internal double Physical => Kit[0] switch { 'P' => 1, 'H' => .5, _ => 0 };
    internal bool Has(char trait) => Kit.AsSpan(1).Contains(trait);

    internal static readonly DraftChampion[] Catalog =
    [
        new("Aatrox", "TJ", "PFCDV"),
        new("Ahri", "M", "MC"),
        new("Akali", "TM", "MV"),
        new("Akshan", "M", "PD"),
        new("Alistar", "S", "MFECVR"),
        new("Ambessa", "TJ", "PFCV"),
        new("Amumu", "JS", "MFECV"),
        new("Anivia", "TM", "MCDR"),
        new("Annie", "M", "MEC"),
        new("Aphelios", "B", "PD"),
        new("Ashe", "BS", "PECDP"),
        new("Aurelion Sol", "MB", "MCD"),
        new("Aurora", "TM", "MCV"),
        new("Azir", "M", "MCD"),
        new("Bard", "S", "MECR"),
        new("Bel'Veth", "J", "PCDV"),
        new("Blitzcrank", "S", "MFEC"),
        new("Brand", "MS", "MD"),
        new("Braum", "S", "MFCR"),
        new("Briar", "J", "PFECDV"),
        new("Caitlyn", "B", "PCDP"),
        new("Camille", "TS", "PCDV"),
        new("Cassiopeia", "M", "MCD"),
        new("Cho'Gath", "TJ", "MFC"),
        new("Corki", "MB", "PDP"),
        new("Darius", "TJ", "PFCD"),
        new("Diana", "JM", "MECDV"),
        new("Draven", "B", "PCD"),
        new("Dr. Mundo", "TJ", "PF"),
        new("Ekko", "JM", "MCV"),
        new("Elise", "JS", "MCV"),
        new("Evelynn", "J", "MCV"),
        new("Ezreal", "MB", "PDP"),
        new("Fiddlesticks", "J", "MECV"),
        new("Fiora", "T", "PD"),
        new("Fizz", "JM", "MCV"),
        new("Galio", "TMS", "MFECR"),
        new("Gangplank", "T", "PP"),
        new("Garen", "T", "PF"),
        new("Gnar", "T", "PFECV"),
        new("Gragas", "TJM", "MFECVR"),
        new("Graves", "J", "PD"),
        new("Gwen", "TJM", "MD"),
        new("Hecarim", "J", "PFECV"),
        new("Heimerdinger", "TMB", "MCD"),
        new("Hwei", "MBS", "MCP"),
        new("Illaoi", "T", "PFD"),
        new("Irelia", "TM", "PCDV"),
        new("Ivern", "J", "MCR"),
        new("Janna", "S", "MCR"),
        new("Jarvan IV", "TJ", "PFECV"),
        new("Jax", "TJ", "HFCDV"),
        new("Jayce", "TJM", "PCP"),
        new("Jhin", "B", "PCP"),
        new("Jinx", "B", "PCD"),
        new("Kai'Sa", "B", "HDV"),
        new("Kalista", "B", "PCD"),
        new("Karma", "MS", "MCPR"),
        new("Karthus", "JB", "MD"),
        new("Kassadin", "M", "MV"),
        new("Katarina", "M", "MV"),
        new("Kayle", "TM", "MDR"),
        new("Kayn", "J", "PFCV"),
        new("Kennen", "TMB", "MECV"),
        new("Kha'Zix", "J", "PV"),
        new("Kindred", "J", "PD"),
        new("Kled", "T", "PFECV"),
        new("Kog'Maw", "B", "HDP"),
        new("K'Sante", "T", "PFCV"),
        new("LeBlanc", "MS", "MCV"),
        new("Lee Sin", "J", "PCV"),
        new("Leona", "S", "MFECV"),
        new("Lillia", "J", "MCD"),
        new("Lissandra", "TM", "MECV"),
        new("Locke", "JM", "MV"),
        new("Lucian", "MB", "PD"),
        new("Lulu", "S", "MCR"),
        new("Lux", "MBS", "MCP"),
        new("Malphite", "TJM", "MFECV"),
        new("Malzahar", "TM", "MC"),
        new("Maokai", "TJS", "MFECVR"),
        new("Master Yi", "J", "PDV"),
        new("Mel", "MB", "MCP"),
        new("Milio", "S", "MR"),
        new("Miss Fortune", "B", "PD"),
        new("Wukong", "TJ", "PFECV"),
        new("Mordekaiser", "T", "MFCD"),
        new("Morgana", "S", "MCPR"),
        new("Naafiri", "JM", "PV"),
        new("Nami", "S", "MECR"),
        new("Nasus", "T", "HFD"),
        new("Nautilus", "S", "MFECV"),
        new("Neeko", "MS", "MEC"),
        new("Nidalee", "J", "MP"),
        new("Nilah", "B", "PDV"),
        new("Nocturne", "J", "PECV"),
        new("Nunu & Willump", "J", "MFECV"),
        new("Olaf", "T", "PFD"),
        new("Orianna", "M", "MCR"),
        new("Ornn", "T", "MFEC"),
        new("Pantheon", "TJMS", "PCV"),
        new("Poppy", "TJS", "PFCR"),
        new("Pyke", "S", "PECV"),
        new("Qiyana", "JM", "PCV"),
        new("Quinn", "TJ", "PCD"),
        new("Rakan", "S", "MECVR"),
        new("Rammus", "J", "MFECV"),
        new("Rek'Sai", "J", "PFECV"),
        new("Rell", "JS", "MFECV"),
        new("Renata Glasc", "S", "MCR"),
        new("Renekton", "TM", "PFCV"),
        new("Rengar", "J", "PCV"),
        new("Riven", "TM", "PCV"),
        new("Rumble", "T", "MD"),
        new("Ryze", "TM", "MCD"),
        new("Samira", "B", "PDV"),
        new("Sejuani", "J", "MFEC"),
        new("Senna", "BS", "PCP"),
        new("Seraphine", "MBS", "MECPR"),
        new("Sett", "T", "PFC"),
        new("Shaco", "JS", "HCV"),
        new("Shen", "TS", "MFECR"),
        new("Shyvana", "TJ", "HDV"),
        new("Singed", "T", "MFCD"),
        new("Sion", "TJM", "PFEC"),
        new("Sivir", "B", "PD"),
        new("Skarner", "TJ", "HFECV"),
        new("Smolder", "B", "PD"),
        new("Sona", "S", "MCR"),
        new("Soraka", "S", "MCR"),
        new("Swain", "TMBS", "MFCD"),
        new("Sylas", "TJMS", "MCV"),
        new("Syndra", "MB", "MC"),
        new("Tahm Kench", "TS", "MFCR"),
        new("Taliyah", "JMB", "MC"),
        new("Talon", "JM", "PV"),
        new("Taric", "S", "MFCR"),
        new("Teemo", "TJ", "MD"),
        new("Thresh", "S", "MECR"),
        new("Tristana", "MB", "PCD"),
        new("Trundle", "TJ", "PFD"),
        new("Tryndamere", "T", "PDV"),
        new("Twisted Fate", "M", "MC"),
        new("Twitch", "B", "PD"),
        new("Udyr", "TJ", "HFCD"),
        new("Urgot", "T", "PFCD"),
        new("Varus", "B", "HECDP"),
        new("Vayne", "TB", "PCD"),
        new("Veigar", "MB", "MC"),
        new("Vel'Koz", "MBS", "MCP"),
        new("Vex", "M", "MECV"),
        new("Vi", "J", "PFECV"),
        new("Viego", "J", "PCDV"),
        new("Viktor", "MB", "MCD"),
        new("Vladimir", "TM", "MDV"),
        new("Volibear", "TJ", "HFECV"),
        new("Warwick", "TJ", "HFECDV"),
        new("Xayah", "B", "PCD"),
        new("Xerath", "MBS", "MCP"),
        new("Xin Zhao", "J", "PFCDV"),
        new("Yasuo", "TMB", "PCDV"),
        new("Yone", "TM", "HECDV"),
        new("Yorick", "T", "PD"),
        new("Yunara", "B", "PD"),
        new("Yuumi", "S", "MR"),
        new("Zaahen", "TJ", "PFCDV"),
        new("Zac", "TJ", "MFECV"),
        new("Zed", "TJM", "PV"),
        new("Zeri", "B", "PD"),
        new("Ziggs", "MB", "MCDP"),
        new("Zilean", "S", "MCR"),
        new("Zoe", "MS", "MCP"),
        new("Zyra", "JMS", "MCP"),
    ];

    private static readonly Dictionary<string, DraftChampion> Index = Catalog.ToDictionary(c => OpGg.Slug(c.Name));
    internal static DraftChampion? Find(string name) => Index.GetValueOrDefault(OpGg.Slug(name));
    internal static string Display(string name) => Find(name)?.Name ?? name;
}

internal sealed record DraftShape(int Front, int Engage, int Control, int Sustained, int Poke, int Dive,
    int Peel, double Physical, double Magic, string[] Unusual)
{
    internal string Overview => $"{Front} frontline   ·   {Engage} engage   ·   {Control} hard CC   ·   {Sustained} sustained damage";
}

internal static class DraftComposition
{
    internal static DraftShape? Shape(IReadOnlyList<DraftLane> lanes, bool enemy)
    {
        if (lanes.Count != 5 || LaneMatchups.Roles.Any(role => lanes.Count(l => l.Role == role) != 1)) return null;
        var picks = new List<DraftChampion>();
        var unusual = new List<string>();
        double physical = 0, magic = 0;
        foreach (var lane in lanes)
        {
            var champion = DraftChampion.Find(enemy ? lane.Enemy : lane.Ally);
            if (champion == null) return null;
            picks.Add(champion);
            // Low-economy supports and tank damage do not balance a team's carries.
            double weight = lane.Role == "Support" ? .15 : champion.Has('F') && !champion.Has('D') ? .25 : 1;
            physical += weight * champion.Physical;
            magic += weight * (1 - champion.Physical);
            var global = enemy ? lane.EnemyGlobal : lane.AllyGlobal;
            if (!champion.Fits(lane.Role) && global?.Champion is not { Games: >= 500 })
                unusual.Add($"{champion.Name} {lane.Role}");
        }
        int Count(char tag) => picks.Count(c => c.Has(tag));
        return new(Count('F'), Count('E'), Count('C'), Count('D'), Count('P'), Count('V'), Count('R'),
            physical, magic, unusual.ToArray());
    }

    internal static IEnumerable<DraftEvidence> Assess(DraftShape own, DraftShape opponent, bool enemy)
    {
        string side = enemy ? "Enemy" : "Ally";
        DraftEvidence Risk(string title, string detail, double cost) =>
            new(DraftFactor.Composition, $"{side} · {title}", detail, enemy ? cost : -cost);

        // Do not treat every ranged draft as a failed engage composition.
        if (own.Front == 0)
            yield return Risk("No frontline", $"{opponent.Dive} opposing dive threats · {own.Peel} protective picks",
                opponent.Dive >= 2 && own.Peel == 0 ? .054 : own.Poke >= 2 || own.Peel >= 2 ? .012 : .029);
        if (own.Engage == 0 && own.Poke < 2)
            yield return Risk("Limited engage", "No primary initiator and fewer than two long-range poke threats", .021);
        if (own.Control < 2)
            yield return Risk("Limited lockdown", $"{own.Control} hard CC sources against {opponent.Dive} dive threats",
                (own.Control == 0 ? .034 : .017) + (opponent.Dive >= 2 ? .010 : 0));
        if (own.Sustained == 0)
            yield return Risk("Low sustained damage", $"{opponent.Front} opposing frontline picks", opponent.Front >= 2 ? .047 : .024);
        if (Math.Min(own.Physical, own.Magic) < .7 && Math.Max(own.Physical, own.Magic) >= 2)
            yield return Risk(own.Physical > own.Magic ? "Physical-heavy damage" : "Magic-heavy damage",
                $"Limited secondary damage against {opponent.Front} frontline picks", opponent.Front >= 2 ? .049 : .027);
        if (own.Unusual.Length > 0)
            yield return Risk("Unproven role fit", string.Join(" · ", own.Unusual), Math.Min(.055, .014 * own.Unusual.Length));
    }
}
