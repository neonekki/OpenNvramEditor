using NvramEditor.Core;

var sampleNvram = string.Join("\r\n",
[
    "//**********************************************************************//",
    "//     AMI SCEWIN NVRAM Export                                         //",
    "//**********************************************************************//",
    "HIICrc32= 0x1234ABCD",
    "",
    "Setup Question\t= Above 4G Decoding",
    "Help String\t= Enables or Disables 64bit capable Devices to be Decoded in Above 4G Address Space.",
    "\tOnly if System supports 64 bit PCI Decoding.",
    "Token\t= 1A2B\t// Do NOT change this line",
    "Offset\t= 0145",
    "Width\t= 01",
    "BIOS Default\t= [00]Disabled",
    "Options\t=*[00]Disabled\t// Move \"*\" to the desired Option",
    "\t=[01]Enabled",
    "",
    "Setup Question\t= Power Limit 1",
    "Help String\t= ",
    "Token\t= 0F10\t// Do NOT change this line",
    "Offset\t= 0210",
    "Width\t= 02",
    "Value\t=<0>\t// 0 = Auto",
    "",
    "Setup Question\t= Power Limit 1",
    "Token\t= 0F11\t// Do NOT change this line",
    "Offset\t= 0212",
    "Width\t= 02",
    "BIOS Default\t= [01]Enabled",
    "Options\t=[00]Disabled\t// Move \"*\" to the desired Option",
    "\t*[01]Enabled",
    ""
]);

int passed = 0;

void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception($"ASSERTION FAILED: {message}");
}

void RunTest(string name, Action test)
{
    test();
    passed++;
    Console.WriteLine($"[PASS] {name}");
}

RunTest("Lossless round-trip when unmodified", () =>
{
    var doc = ScewinParser.Parse(sampleNvram);
    var output = ScewinWriter.Serialize(doc);
    Assert(output == sampleNvram, "Unmodified output should match input byte-for-byte.");
    Assert(doc.Questions.Count == 3, $"Expected 3 questions, got {doc.Questions.Count}");
});

RunTest("Multi-line Help String and Duplicate Names", () =>
{
    var doc = ScewinParser.Parse(sampleNvram);
    Assert(doc.Questions[0].HelpString.Contains("Only if System supports 64 bit PCI Decoding."), "Multi-line help string missing.");
    Assert(!doc.Questions[0].HasDuplicateName, "Question 0 should not be duplicate.");
    Assert(doc.Questions[1].HasDuplicateName && doc.Questions[2].HasDuplicateName, "Questions 1 & 2 share name and should be marked duplicate.");
});

RunTest("Option modification moves star cleanly and preserves comments", () =>
{
    var doc = ScewinParser.Parse(sampleNvram);
    var q0 = doc.Questions[0];
    q0.Options[0].IsSelected = false;
    q0.Options[1].IsSelected = true;

    Assert(q0.IsModified, "q0 should be marked modified.");
    var output = ScewinWriter.Serialize(doc);
    Assert(output.Contains("Options\t=[00]Disabled\t// Move \"*\" to the desired Option\r\n\t*[01]Enabled"),
        $"Option lines not formatted as expected:\n{output}");

    // Re-parse the saved output and verify selection persisted
    var reparsed = ScewinParser.Parse(output);
    Assert(!reparsed.Questions[0].Options[0].IsSelected, "Option 00 should be unselected after reparse.");
    Assert(reparsed.Questions[0].Options[1].IsSelected, "Option 01 should be selected after reparse.");
});

RunTest("Value modification preserves trailing comment", () =>
{
    var doc = ScewinParser.Parse(sampleNvram);
    var q1 = doc.Questions[1];
    q1.CurrentValue = "<65>";

    var output = ScewinWriter.Serialize(doc);
    Assert(output.Contains("Value\t=<65>\t// 0 = Auto"), $"Value line comment not preserved:\n{output}");

    var reparsed = ScewinParser.Parse(output);
    Assert(reparsed.Questions[1].CurrentValue == "<65>", "Reparsed value mismatch.");
});

RunTest("Reset to BIOS Default works for Options", () =>
{
    var doc = ScewinParser.Parse(sampleNvram);
    var q0 = doc.Questions[0];
    q0.Options[0].IsSelected = false;
    q0.Options[1].IsSelected = true;
    Assert(q0.TryResetToBiosDefault(), "Reset to BIOS Default should succeed.");
    Assert(q0.Options[0].IsSelected && !q0.Options[1].IsSelected, "Option 00 should be re-selected.");
});

RunTest("ScewinRunner wrapper script sets working directory and captures log", () =>
{
    var script = ScewinRunner.BuildWrapperScript(@"C:\Tools\SCEWIN\SCEWIN_64.exe", "/o /s \"C:\\out\\nvram.txt\"", @"C:\temp\scewin.log");
    Assert(script.Contains("cd /d \"C:\\Tools\\SCEWIN\""), "Wrapper script must cd into SCEWIN directory for amifldrv64.sys.");
    Assert(script.Contains("\"C:\\Tools\\SCEWIN\\SCEWIN_64.exe\" /o /s \"C:\\out\\nvram.txt\" > \"C:\\temp\\scewin.log\" 2>&1"), "Wrapper script command format mismatch.");
});

Console.WriteLine($"\nAll {passed} tests passed.");
