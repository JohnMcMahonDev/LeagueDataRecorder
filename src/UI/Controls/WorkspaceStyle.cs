namespace League_Data_Recorder;

// Keep palette and density choices independent of Windows handles.
internal sealed record WorkspaceStyle(string Name, bool Light, bool DarkInk, string Description, string Hex)
{
    internal Color[] Colors { get; } = Hex.Split(' ').Select(v =>
        Color.FromArgb(unchecked((int)0xff000000) | Convert.ToInt32(v, 16))).ToArray();

    // Background, surface, inset, raised, border, field edge, hover, selection,
    // primary, pressed, text, secondary text, accent, positive, negative, secondary accent.
    internal static readonly WorkspaceStyle[] All =
    [
        new("Classic blue", false, false, "Slate and sky blue",
            "12151b 191d25 14181f 27303e 343f4f 5c6e88 334256 244163 2560a7 2c6db6 eef2f9 aebbce 8dc9ff 72dab5 ff99a2 f9bd75"),
        new("Ivory & teal", true, false, "Warm paper and deep teal",
            "efece3 fffefa f7f6ee e2ebe5 c4cfc9 74877d d7e8e1 c0e4d8 006453 004b40 152c29 415a54 00584c 006144 922035 974307"),
        new("Carbon & gold", false, true, "Black with high-contrast gold",
            "090909 171717 101010 262626 404040 828282 363636 473613 ffc533 ffde75 fffdf4 c9c5bb ffd45c 65edce ff8999 9cbffd"),
        new("Night court", false, true, "Midnight indigo and apricot",
            "10101b 1b1b2c 161624 292941 3a3b56 737592 33334e 3e365b ffb87d ffcda0 f8f6ff bdbdd5 c8b7ff 61e0bc ff929f ffb87e"),
        new("Glacier", true, false, "Cool white and cobalt",
            "eaf0f7 fffffe f5f8fc e3ebf7 c2d0e3 7085a4 dae6fb d3e3ff 264eca 163eaf 12213d 435576 1b43ac 006751 a92549 933c0f")
    ];

    internal static int Resolve(string? name) => name switch
    {
        "Evergreen" => 1, "Twilight" => 2,
        _ => Math.Max(0, Array.FindIndex(All, scheme => scheme.Name == name))
    };
    internal static int RowHeight(bool compact, bool portrait) => (compact, portrait) switch
    {
        (true, true) => 38, (true, false) => 34, (false, true) => 52, _ => 46
    };
}
