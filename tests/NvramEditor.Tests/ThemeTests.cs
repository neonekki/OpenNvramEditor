using NvramEditor;

static class ThemeTests
{
    public static void Run()
    {
        T.Run("Theme follows Windows, and a black taskbar means OLED", () =>
        {
            var black = new byte[32];
            var gray = new byte[32];
            gray[21] = 1;

            T.Assert(Theme.Resolve(null, 1, 0, 1, black) == ThemeKind.Light, "Light apps win over a black taskbar.");
            T.Assert(Theme.Resolve(null, null, 0, 1, black) == ThemeKind.Light, "A missing value means light.");
            T.Assert(Theme.Resolve(null, 0, 0, 1, black) == ThemeKind.Oled, "Dark apps and a black taskbar mean OLED.");
            T.Assert(Theme.Resolve(null, 0, 0, 1, gray) == ThemeKind.Dark, "Entry 5 is not black.");
            T.Assert(Theme.Resolve(null, 0, 1, 1, black) == ThemeKind.Dark, "A light taskbar is not black.");
            T.Assert(Theme.Resolve(null, 0, 0, 0, black) == ThemeKind.Dark, "No accent color on the taskbar.");
            T.Assert(Theme.Resolve(null, 0, 0, 1, new byte[16]) == ThemeKind.Dark, "A short palette is not black.");
            T.Assert(Theme.Resolve(null, 0, 0, 1, null) == ThemeKind.Dark, "A missing palette is not black.");
            T.Assert(Theme.Resolve("OLED", 1, 1, 0, null) == ThemeKind.Oled, "NEONEKKI_THEME overrides Windows.");
        });
    }
}
