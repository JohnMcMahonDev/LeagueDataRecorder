namespace League_Data_Recorder;

// These coaching cutoffs are suggestions for interpreting a sample.
// Each rule can be inspected and its underlying metric tracked independently.
internal static class DevelopmentMetrics
{
    private const string Gold = PlayerMoments.Delta, Pct = "P1", Number = "0.00";

    private static Measure One(double? value, double weight = 1)
    {
        var total = new Measure();
        total.Add(value, weight);
        return total;
    }

    private static double? Yes(bool? value) => value.HasValue ? value.Value ? 1 : 0 : null;
    private static Measure Mean(IEnumerable<double?> values)
    {
        var total = new Measure();
        foreach (var value in values) total.Add(value);
        return total;
    }

    private static DevelopmentMetric Team(string key, string label, string format, Func<AnalysisTeamGame, double?> get,
        CoachingCue? good, CoachingCue? review, bool higher = true) =>
        new(key, label, format, x => One(get(x.Team)), good, review, higher);

    private static DevelopmentMetric Events(string key, string label, string format, string unit,
        Func<TeamMoments, Measure> get, CoachingCue? good, CoachingCue? review, bool higher = true) =>
        new(key, label, format, x => get(x.Team.Moments), good, review, higher, unit);

    private static Measure FightRate(TeamMoments m, int band) => Mean(m.Fights
        .Where(f => f.Lead is double lead && TeamMetrics.Band(lead) == band).Select(f => Yes(f.Won)));
    private static Measure Control(TeamMoments m, int band) => Mean(m.Control
        .Where(c => c.Epic && c.Band == band).Select(c => Yes(c.Taken)));
    private static double? TeamCallCount(AnalysisTeamGame game, Func<CommsAnalysisPlayer, int> read) =>
        game.Players.Count == 5 && game.Players.All(p => p.Calls != null) ? game.Players.Sum(p => read(p.Calls!)) : null;

    internal static readonly DevelopmentMetric[] TeamStats =
    [
        Team("win", "Win rate", Pct, g => Yes(g.Won),
            new(.7, "High win rate", "The team wins at least seven in ten games in the selected sample."),
            new(.3, "Low win rate", "The team loses at least seven in ten games in the selected sample.")),
        Team("gd10", "Team gold difference at 10", Gold, g => g.Moments.Gold10,
            new(750, "Opening the map early", "The team has a sizeable gold advantage by the ten-minute mark."),
            new(-600, "Falling behind in the opening", "The opponent has a sizeable gold advantage by the ten-minute mark.", -1250)),
        Team("gd15", "Team gold difference at 15", Gold, g => g.Moments.Gold15,
            new(1300, "Building a midgame lead", "The team enters the midgame with more gold than its opponent."),
            new(-1000, "Entering midgame behind", "The team trails in total gold as the game reaches 15 minutes.", -2250)),
        Team("bridge", "Change in team lead from 10 to 15", Gold, g => g.Moments.Gold15 - g.Moments.Gold10,
            new(700, "Accelerating out of lanes", "The team gains ground in gold between 10 and 15 minutes."),
            new(-600, "Losing ground during rotations", "The opponent earns more gold between 10 and 15 minutes, shrinking a lead or widening a deficit.", -1200)),
        Team("close", "Win rate when up 2k+ at 15", Pct, g => g.Moments.Gold15 >= 2000 ? Yes(g.Won) : null,
            new(.8, "Closing with a lead", "The team wins a large share of games it leads by at least 2,000 gold at 15 minutes."),
            new(.55, "Giving back winning positions", "The team loses nearly half or more of its games with a 2,000-gold lead at 15 minutes.", .4)),
        Team("recover", "Win rate when down 2k+ at 15", Pct, g => g.Moments.Gold15 <= -2000 ? Yes(g.Won) : null,
            new(.4, "Finding comeback windows", "The team still wins a substantial share of games after trailing by 2,000 gold or more at 15 minutes."),
            new(.1, "Playing from a deficit", "The team rarely wins after falling at least 2,000 gold behind by 15 minutes.")),
        Team("tower", "First tower rate", Pct, g => Yes(g.Moments.FirstTower),
            new(.7, "First tower pressure", "The team takes the first tower in most games with a known first tower."),
            new(.3, "Conceding first tower", "The opponent takes the first tower in most games with a known first tower.")),
        Team("dragons", "Elemental dragons per game", Number, g => g.Objectives.GetValueOrDefault("Dragon") is { Complete: true } o ? o.Count : null,
            new(2.8, "Stacking dragons", "The team averages close to three or more elemental dragons per game."),
            new(1.2, "Low dragon count", "The team secures few elemental dragons per game.")),
        Events("convert", "Objectives within 60s of won fights", Pct, "won fights", m => One(m.Converted, m.FightWins),
            new(.68, "Turning fight wins into objectives", "Most fight wins are followed by a tower, inhibitor or epic capture within a minute."),
            new(.4, "Leaving fight wins unconverted", "Most fight wins pass without a tower, inhibitor or epic capture in the next minute.", .25)),
        Events("picks", "Picks conceded 30–60s before epics after 15", Number, "epics", m => One(m.PicksBefore, m.ObjectiveWindows),
            new(.05, "Staying together before epics", "Isolated deaths are rare in the 30–60 seconds before a midgame or late-game epic capture."),
            new(.2, "Getting picked before objectives", "Players die in isolation 30–60 seconds before epic captures after 15 minutes.", .35), false),
        Events("trade", "Objective trades within 60s after 15", Pct, "enemy captures", m => One(m.Trades, m.EnemyAfter15),
            new(.55, "Answering enemy captures", "The team takes an objective within a minute of most enemy captures after 15 minutes."),
            new(.25, "Missing objective trades", "Most enemy captures after 15 minutes have no allied objective within a minute on either side.")),
        Events("free", "Unanswered enemy objectives after 15", Pct, "enemy captures", m => One(m.Unanswered, m.EnemyObjectives),
            new(.2, "Making opponents pay for objectives", "Most enemy captures after 15 minutes coincide with an allied kill or objective within a minute."),
            new(.5, "Giving up objectives for free", "At least half of enemy captures after 15 minutes have no allied kill or objective within a minute on either side.", .7), false),
        Events("baron", "Team gold swing 180s after Baron", Gold, "Barons", m => One(m.BaronSwing, m.BaronWindows),
            new(2000, "Making Baron pushes count", "The team gains substantial ground in gold over the three minutes after taking Baron."),
            new(600, "Stalling with Baron", "The team gains little ground or falls further behind in gold during the three minutes after Baron.", 0)),
        Events("cash", "Unspent gold gap 15s before fights", Gold, "fights",
            m => Mean(m.Fights.Select(f => f.UnspentGap)),
            new(-600, "Spending before contact", "The team holds less unspent gold than its opponent shortly before fights."),
            new(600, "Fighting before spending gold", "More of the team’s gold is sitting unspent than the opponent’s 15 seconds before fights.", 1000), false),
        Events("winSwing", "Gold swing 90s after won fights", Gold, "fights",
            m => Mean(m.Fights.Where(f => f.Won == true).Select(f => f.Swing)),
            new(750, "Extending gains after fights", "The team out-earns the opponent in the 90 seconds after winning a fight."),
            new(100, "Losing tempo after wins", "The gold difference barely improves or gets worse in the 90 seconds after fight wins.", -300)),
        Events("lossSwing", "Gold swing 90s after lost fights", Gold, "fights",
            m => Mean(m.Fights.Where(f => f.Won == false).Select(f => f.Swing)),
            new(-250, "Limiting losses after fights", "The team gives up little additional ground in gold in the 90 seconds after losing fights."),
            new(-1100, "Compounding fight losses", "The gold difference swings further toward the opponent in the 90 seconds after lost fights.", -1700)),
        Events("aheadPace", "Gold difference gained/min while up 2k+", Gold, "minutes", m => m.Ahead,
            new(180, "Growing an existing lead", "The team extends its gold lead during stretches that start at least 2,000 gold ahead."),
            new(-60, "Bleeding a lead", "The team loses ground in gold during stretches that start at least 2,000 gold ahead.", -180)),
        Events("behindPace", "Gold difference gained/min while down 2k+", Gold, "minutes", m => m.Behind,
            new(45, "Recovering gold while behind", "The team narrows the gap during stretches that start at least 2,000 gold behind."),
            new(-225, "Letting a deficit widen", "The opponent extends the gap during stretches that start with the team at least 2,000 gold behind.", -350)),
        Events("fightPlus", "Fight win rate while up 2k+", Pct, "fights", m => FightRate(m, 1),
            new(.7, "Using a gold lead in fights", "The team wins most decided fights that start with a lead of at least 2,000 gold."),
            new(.45, "Dropping fights from ahead", "The team loses most decided fights despite starting at least 2,000 gold ahead.", .3)),
        Events("fightEven", "Fight win rate within 2k", Pct, "fights", m => FightRate(m, 0),
            new(.65, "Winning even fights", "The team wins most decided fights when the gold gap is under 2,000."),
            new(.4, "Losing even fights", "The opponent wins most decided fights when the gold gap is under 2,000.", .25)),
        Events("fightMinus", "Fight win rate while down 2k+", Pct, "fights", m => FightRate(m, -1),
            new(.5, "Choosing fights from behind", "The team wins at least half of decided fights that start at a deficit of 2,000 gold or more."),
            new(.2, "Losing fights from behind", "The team rarely wins fights that start at a deficit of 2,000 gold or more.")),
        Events("epicPlus", "Epic control while up 2k+", Pct, "captures", m => Control(m, 1),
            new(.72, "Denying epics from ahead", "The team secures most epic monsters while at least 2,000 gold ahead."),
            new(.5, "Losing epics with a lead", "The opponent takes at least half of the epic monsters despite trailing by 2,000 gold or more.", .35)),
        Events("epicEven", "Epic control within 2k", Pct, "captures", m => Control(m, 0),
            new(.62, "Taking neutral objectives at parity", "The team takes most epic monsters when the gold gap is under 2,000."),
            new(.38, "Losing epics in close games", "The opponent takes most epic monsters when the gold gap is under 2,000.")),
        Events("epicMinus", "Epic control while down 2k+", Pct, "captures", m => Control(m, -1),
            new(.42, "Finding epics from behind", "The team still takes a substantial share of epic monsters while at least 2,000 gold behind."), null),
        new("overlap", "Overlapping speech", Pct, x => x.Team.Voice?.Overlap, null,
            new(.22, "Overlapping voices", "Multiple voices overlap for a large share of recorded speech time."), false, "speech seconds"),
        Team("conflict", "Opposing engage and retreat calls per game", Number, g => g.Voice?.ConflictingCalls, null,
            new(1, "Conflicting disengage calls", "Different speakers call for an engage and a retreat within seconds of each other."), false),
        Team("tracking", "Assigned jungle tracking calls per game", Number, g => TeamCallCount(g, p => p.JungleMentions ?? 0),
            new(8, "Sharing jungle reads", "The transcript contains frequent calls about the enemy jungler before 15 minutes."),
            new(2, "Few jungle updates", "Few calls about the enemy jungler appear in the first 15 minutes of recorded comms.")),
        Team("timers", "Enemy spell calls per game", Number, g => TeamCallCount(g, p => p.EnemyCallouts),
            new(10, "Sharing enemy cooldowns", "Players frequently call out enemy summoner spells and ultimates."),
            new(3, "Few enemy spell timers", "Recorded comms contain few calls about enemy summoner spells or ultimates.")),
        .. LaneMatchups.Roles.Select(RoleConversion)
    ];

    private static DevelopmentMetric RoleConversion(string role)
    {
        string lane = role switch { "Mid" => "mid lane", "Top" => "top lane", "ADC" => "the ADC", "Jungle" => "jungle", _ => "support" };
        return Team("convert" + role, $"Team gold difference at 15 when {role} led by 500+ at 10", Gold,
            g => g.Players.Count(p => p.Role == role) == 1 &&
                g.Players.First(p => p.Role == role).LaneAt10?.Gold >= PlayerMoments.PersonalLead ? g.Moments.Gold15 : null,
            new(1500, "Playing through " + lane, $"When {role} leads by at least 500 gold at 10 minutes, the team averages a sizeable lead at 15."),
            new(-300, $"{role} ahead, team behind", $"Even when {role} leads by at least 500 gold at 10 minutes, the team trails on average at 15.", -1100));
    }

    private static DevelopmentMetric Player(string key, string label, string format, Func<AnalysisPlayerGame, double?> get,
        CoachingCue? good, CoachingCue? review, bool higher = true) =>
        new(key, label, format, x => x.Player == null ? null : One(get(x.Player)), good, review, higher);

    private static double? WinWhen(AnalysisPlayerGame p, int band) =>
        p.LaneAt15?.Gold is double v && PlayerMoments.GoldBand(v) == band ? Yes(p.Game.Won) : null;

    private static double? Pace(double? value, AnalysisPlayerGame p) => p.Game.Minutes > 0 ? value / p.Game.Minutes : null;

    internal static DevelopmentMetric[] PlayerStats(string role)
    {
        bool support = role == "Support", jungle = role == "Jungle";
        bool mapRole = jungle || support;
        return
        [
            Player("win", "Win rate", Pct, p => Yes(p.Game.Won),
                new(.7, "Strong results in this role", "The team wins most games with this player in the selected role."), null),
            Player("lane10", "Gold difference at 10", Gold, p => p.LaneAt10?.Gold,
                new(350, "Winning the opening", "The player leads their opposing role in gold at 10 minutes."),
                new(-350, "Early gold deficit", "The player trails their opposing role in gold at 10 minutes.", -650)),
            Player("lane15", "Gold difference at 15", Gold, p => p.LaneAt15?.Gold,
                new(600, "Building a role advantage", "The player holds a sizeable gold lead over their counterpart at 15 minutes."),
                new(-500, "Reaching 15 minutes behind", "The player trails their counterpart by a sizeable amount of gold at 15 minutes.", -950)),
            Player("laneBridge", "Change in role lead from 10 to 15", Gold, p => p.LaneAt15?.Gold - p.LaneAt10?.Gold,
                new(350, "Gaining through first rotations", "The player earns more gold than their counterpart between 10 and 15 minutes."),
                new(-350, "Losing ground on rotations", "The opposing role earns more gold between 10 and 15 minutes.", -700)),
            Player("xp10", "XP difference at 10", Gold, p => p.LaneAt10?.Xp,
                new(240, "Finding early experience", "The player has more experience than their counterpart at 10 minutes."),
                new(-240, "Dropping early experience", "The player has less experience than their counterpart at 10 minutes.", -450)),
            Player("xp15", "XP difference at 15", Gold, p => p.LaneAt15?.Xp,
                new(400, "Experience lead at 15", "The player holds a sizeable experience lead over their counterpart at 15 minutes."),
                new(-400, "Experience deficit at 15", "The player has a sizeable experience deficit against their counterpart at 15 minutes.", -800)),
            .. (support ? Array.Empty<DevelopmentMetric>() : new[]
            {
                Player("cs10", "CS difference at 10", Gold, p => p.LaneAt10?.Cs,
                    new(9, "Early farm advantage", "The player has a clear CS advantage over their counterpart at 10 minutes."),
                    new(-9, "Missing early farm", "The opposing role has a clear CS advantage at 10 minutes.", -16)),
                Player("cs15", "CS difference at 15", Gold, p => p.LaneAt15?.Cs,
                    new(14, "Protecting farm through rotations", "The player is ahead of their counterpart in CS at 15 minutes."),
                    new(-14, "Farm gap after laning", "The player trails their counterpart in CS at 15 minutes.", -24)),
                Player("cs", "CS per minute", Number, p => Pace(p.Cs, p),
                    new(jungle ? 7 : 8.5, "Consistent resource collection", "The player averages a high CS per minute for this role."),
                    new(jungle ? 5 : 6.3, "Losing farm between plays", "The player averages a low CS per minute for this role."))
            }),
            Player("ahead", "Win rate when up 500+ at 15", Pct, p => WinWhen(p, 1),
                new(.75, "Converting personal leads", "The team wins most games when the player is at least 500 gold ahead of their counterpart at 15 minutes."),
                new(.4, "Personal leads slipping away", "The team loses most games in which the player leads their role by at least 500 gold at 15 minutes.", .25)),
            Player("even", "Win rate within 500 at 15", Pct, p => WinWhen(p, 0),
                new(.7, "Impact from an even start", "The team wins most games when the player is within 500 gold of their counterpart at 15 minutes."),
                new(.3, "Losses from an even start", "The team loses most games when the player is within 500 gold of their counterpart at 15 minutes.")),
            Player("behind", "Win rate when down 500+ at 15", Pct, p => WinWhen(p, -1),
                new(.5, "Staying useful from behind", "The team wins at least half of games where the player trails their counterpart by 500 gold or more at 15 minutes."),
                new(.1, "Losses from behind", "The team rarely wins when the player trails their role by at least 500 gold at 15 minutes.")),
            Player("kp", "Kill participation", Pct, p => p.KillParticipation,
                new(mapRole ? .75 : .65, "Connecting with team plays", "The player gets a kill or assist on a large share of the team’s kills for this role."),
                new(mapRole ? .5 : role == "Top" ? .3 : .4, "Missing team action", "The player gets a kill or assist on a small share of the team’s kills for this role.")),
            Player("lateKp", "Kill participation from 15:00", Pct, p => p.Moments.KillParticipationAfter15, null, null),
            Player("solo", "Solo deaths per game", Number, p => p.SoloDeaths,
                new(.1, "Limiting solo deaths", "The player rarely dies to a single opponent without an assist."),
                new(.8, "Losing isolated duels", "The player frequently dies to a single opponent without an assist.", 1.4), false),
            Player("picked", "Isolated deaths after 15 per game", Number, p => p.Picks,
                new(.15, "Avoiding late picks", "The player rarely dies in isolation after 15 minutes."),
                new(.7, "Getting caught after laning", "After 15 minutes, the player often dies without another allied death or allied kill in the same fight.", 1.2), false),
            Player("visited", "Deaths to visitors before 15 per game", Number, p => p.GankDeaths,
                new(.15, "Surviving early pressure", "The player rarely dies to an enemy gank or roam before 15 minutes."),
                new(.8, "Dying to early ganks or roams", "An enemy visiting from another role is involved in frequent deaths before 15 minutes.", 1.4), false),
            Player("visits", "Gank or roam kill participations before 15", Number, p => p.Moments.Visits.GetValueOrDefault("Made"),
                new(jungle ? 2 : support ? 1 : .6, jungle ? "Finding productive ganks" : "Impact in other lanes",
                    "The player picks up kills or assists on early visits outside their usual lane or jungle."),
                jungle ? new(.7, "Low early gank participation", "The jungler has few kills or assists in lanes or the river before 15 minutes.", .3) : null),
            new("cash", "Unspent gold 15s before death", "N0", x => x.Player?.Moments.Bank, null,
                new(1150, "Dying before a purchase", "The player holds a large amount of unspent gold 15 seconds before dying.", 1650), false, "deaths"),
            new("pressure", "Team gold swing 30s after death", Gold, x => x.Player?.Moments.Pressure, null,
                new(-480, "Costly death windows", "The team loses substantial ground in gold in the 30 seconds after the player dies.", -800), true, "deaths"),
            new("punish", "Role gold swing 30s after opponent death", Gold, x => x.Player?.Moments.LaneWon,
                new(160, "Using opponent downtime", "The player gains ground in gold over their counterpart in the 30 seconds after that opponent dies."),
                new(10, "Little gain after opponent deaths", "The player gains little or no ground in gold in the 30 seconds after their counterpart dies."), true, "deaths"),
            new("return", "Role gold swing 30s after own death", Gold, x => x.Player?.Moments.LaneLost, null,
                new(-220, "Losing resources after deaths", "The opposing role gains ground in gold in the 30 seconds after the player dies.", -340), true, "deaths"),
            Player("vision", "Vision score per minute", Number, p => Pace(p.Vision, p),
                new(support ? 2.1 : jungle ? 1.25 : .95, "Maintaining vision", "The player earns a high vision score per minute for this role."),
                new(support ? 1.35 : jungle ? .8 : .5, "Low vision activity", "The player earns a low vision score per minute for this role.")),
            Player("deaths", "Deaths per game", Number, p => p.Deaths,
                new(2, "Staying alive", "The player averages two deaths or fewer per game."),
                new(6, "Repeated deaths", "The player averages at least six deaths per game.", 8), false),
            Player("enemyTimers", "Enemy spell calls per game", Number, p => p.Calls?.EnemyCallouts,
                new(3, "Sharing spell windows", "The player frequently calls out enemy summoner spells or ultimates."), null),
            Player("track", "Jungle tracking calls per game", Number, p => p.Calls?.JungleMentions,
                new(2, "Communicating jungle routes", "The player frequently reports the enemy jungler’s movements before 15 minutes."), null),
            Player("objective", "Objective calls per game", Number, p => p.Calls?.ObjectiveCalls,
                new(2, "Calling objective plans", "The player regularly makes calls about objectives."), null),
            Player("roamCalls", "Movement and missing calls per game", Number, p => p.Calls?.RoamCalls,
                new(2, "Sharing movement warnings", "The player regularly calls out enemy movement or missing opponents."), null),
            Player("voiceShift", "Fight vs overall speech share (percentage points)", Number, p => p.Comms?.FightShare - p.Comms?.Share, null,
                new(-12, "Speaking less during fights", "The player accounts for a smaller share of team speech during fights than across the whole game.")),
            .. new[] { (1, "up 500+"), (0, "within 500"), (-1, "down 500+") }.Select(b =>
                new DevelopmentMetric("voice" + b.Item1, "Speech share while " + b.Item2, Pct,
                    x => x.Player?.Comms?.ByGold.GetValueOrDefault(b.Item1), null,
                    new(.05, "Little voice while " + b.Item2, "The player accounts for very little of the team’s recorded speech in this gold range."), true, "speech seconds")),
            Player("gold", "Gold per minute", Number, p => Pace(p.Gold, p), null, null),
            Player("damage", "Damage per minute", Number, p => Pace(p.Damage, p), null, null),
            Player("voiceShare", "Overall speech share", Pct, p => p.Comms?.Share / 100, null, null),
            Player("calls", "Detected callouts per game", Number,
                p => p.Calls is { JungleMentions: int tracking } calls
                    ? calls.SummonerCallouts + calls.UltimateCallouts + tracking + calls.ObjectiveCalls + calls.RoamCalls
                    : null, null, null),
            Player("fightVoice", "Fight speech share", Pct, p => p.Comms?.FightShare / 100, null, null)
        ];
    }
}
