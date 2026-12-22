
// Fail closed: tests never touch the real settings folder.
Environment.SetEnvironmentVariable("OPENNVRAM_DATA_DIR",
    Path.Combine(Path.GetTempPath(), $"NvramTests_{Guid.NewGuid():N}"));

CoreTests.Run();
BiosTests.Run();
ViewModelTests.Run();
ThemeTests.Run();

Console.WriteLine($"\n{T.Passed} passed, {T.Failed} failed.");
return T.Failed == 0 ? 0 : 1;

static class T
{
    public static int Passed, Failed;

    public static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Run(string name, Action test)
    {
        try
        {
            test();
            Passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            Failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }
}
