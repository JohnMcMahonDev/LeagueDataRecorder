namespace League_Data_Recorder;

// Keep board measurements independent of window handles for checks at different
// scale factors. Padding and margins come from the scaled controls themselves.
internal readonly record struct DraftLayout(int MinWidth, int Header, int Player, int Lane, int Report)
{
    internal int Height => Header + 5 * Lane + Report;

    internal static DraftLayout Measure(int dpi, int playerHeight, int fontHeight, int cardInsets, bool showReport)
    {
        int Px(int n) => (int)Math.Round(n * dpi / 96d);
        int player = Math.Max(Px(33), playerHeight + Px(4));
        int line = Math.Max(Px(21), fontHeight + Px(3));
        int lane = player + 3 * line + Math.Max(Px(18), cardInsets);
        int report = showReport ? Math.Max(Px(340), line * 15 + Px(36)) : 0;
        return new(Px(850), Math.Max(Px(30), fontHeight + Px(9)), player, lane, report);
    }
}
