using System.Diagnostics;

namespace League_Data_Recorder;

public partial class Form1
{
    private async Task EstimateDraftAsync()
    {
        if (draftEstimateRequest != null || BoardPicks().All(string.IsNullOrEmpty) || DraftDuplicates()) return;
        var draft = ReadDraft();
        string key = DraftKey();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(backgroundServices.Token);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        budget.CancelAfter(TimeSpan.FromSeconds(45));
        var token = budget.Token;
        draftEstimateRequest = request;
        draftLoadingFor = key;
        draftEstimatedFor = null;
        EvaluateDraft();
        // Each lookup can fail independently. Keep successful lookups on a
        // timeout, but discard the entire result on a board or roster change.
        async Task<T?> Lookup<T>(Func<Task<T>> load) where T : class
        {
            try { return await load(); }
            catch (Exception ex)
            {
                Debug.WriteLine("OP.GG draft lookup unavailable. " + ex.Message);
                return null;
            }
        }

        async Task<(DraftLane Lane, PublicLane? Data)> Matchup(DraftLane lane)
        {
            var data = await Lookup(() => OpGgDraftStats.LaneAsync(lane.Ally, lane.Role, lane.Enemy, token));
            if (data?.Matchup == null && !token.IsCancellationRequested)
            {
                var reverse = await Lookup(() => OpGgDraftStats.LaneAsync(lane.Enemy, lane.Role, lane.Ally, token));
                if (reverse?.Matchup is { } r && (string.IsNullOrEmpty(data?.Patch) || reverse.Patch == data.Patch))
                    data = new(data?.Champion, new(r.Games - r.Wins, r.Games), reverse.Patch);
            }
            return (lane, data);
        }

        async Task<(string Carry, string Partner, DraftWinRate? Rate)> Pair(string carry, string partner)
        {
            DraftWinRate? rate = null;
            if (carry.Length > 0 && partner.Length > 0)
            {
                try { rate = await OpGgDraftStats.DuoAsync(carry, partner, token); }
                catch (Exception ex) { Debug.WriteLine("OP.GG duo unavailable. " + ex.Message); }
            }
            return (OpGg.Slug(carry), OpGg.Slug(partner), rate);
        }

        bool applied = false;
        try
        {
            var meta = Lookup(() => OpGgDraftStats.MetaAsync(token));
            var matches = Task.WhenAll(draft.Where(l => l.Ally.Length > 0 && l.Enemy.Length > 0).Select(Matchup));
            var accounts = slots.Select(AllyAccount)
                .Concat(importedEnemies.Select(p => (Region: importedEnemyRegion ?? GlobalRegion, Account: (string?)p.Account)))
                .Where(a => a.Account != null).Distinct().ToArray();
            var profiles = Task.WhenAll(accounts.Select(async a =>
                (a.Region, Account: a.Account!, Data: await Lookup(() => OpGgDraftStats.ProfileAsync(a.Account!, a.Region, token)))));
            var adc = draft.First(l => l.Role == "ADC");
            var support = draft.First(l => l.Role == "Support");
            var pairs = Task.WhenAll(Pair(adc.Ally, support.Ally), Pair(adc.Enemy, support.Enemy));
            await Task.WhenAll(meta, matches, profiles, pairs);
            if (IsDisposed || request.IsCancellationRequested || DraftKey() != key) return;
            var table = await meta;
            publicLanes.Clear();
            if (table?.Count > 0)
            {
                foreach (var (entry, rate) in table)
                    publicLanes[(entry.Role, entry.Pick, "")] = new(rate, null, "");
            }
            foreach (var (lane, data) in await matches)
            {
                string pick = OpGg.Slug(lane.Ally), opponent = OpGg.Slug(lane.Enemy);
                var single = (lane.Role, pick, "");
                if (data == null) continue;
                var combined = data.WithRoleRate(publicLanes.GetValueOrDefault(single)?.Champion);
                if (combined.Champion.HasValue) publicLanes.TryAdd(single, combined with { Matchup = null });
                publicLanes[(lane.Role, pick, opponent)] = combined;
            }
            foreach (var (region, account, profile) in await profiles)
            {
                if (profile == null) continue;
                draftProfiles[(region, account.ToUpperInvariant())] = profile;
                if (region != importedEnemyRegion) continue;
                int index = Array.FindIndex(importedEnemies, p => p.Account.Equals(account, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) importedEnemies[index] = profile with { Roles = importedEnemies[index].Roles,
                    HasSeasonRoles = importedEnemies[index].HasSeasonRoles };
            }
            foreach (var (carry, partner, rate) in await pairs)
            {
                if (rate.HasValue) draftDuos[(carry, partner)] = rate.Value;
                else draftDuos.Remove((carry, partner));
            }
            draftEstimatedFor = key;
            applied = true;
        }
        finally
        {
            draftEstimateRequest = null;
            draftLoadingFor = null;
            if (!IsDisposed && !shuttingDownServices)
            {
                EvaluateDraft();
                if (applied && draftBreakdown.Visible) draftScroll.ScrollControlIntoView(draftBreakdown);
            }
        }
    }
}
