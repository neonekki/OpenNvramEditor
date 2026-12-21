using System.Text;
using NvramEditor.Core;

static class CoreTests
{
    public static readonly string SampleNvram = string.Join("\r\n",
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
        "Map String\t= PL1_MAP",
        "Token\t= 0F10\t// Do NOT change this line",
        "Offset\t= 0210",
        "Width\t= 02",
        "BIOS Default\t= 0",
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

    public static void Run()
    {
        T.Run("Lossless round-trip when unmodified", () =>
        {
            var doc = ScewinParser.Parse(SampleNvram);
            var output = ScewinWriter.Serialize(doc);
            T.Assert(output == SampleNvram, "Unmodified output should match input byte-for-byte.");
            T.Assert(doc.Questions.Count == 3, $"Expected 3 questions, got {doc.Questions.Count}");
            T.Assert(doc.HiiCrc32 == "0x1234ABCD", $"Expected HIICrc32 0x1234ABCD, got '{doc.HiiCrc32}'");
        });

        T.Run("Multi-line Help String, Map String, EndLineIndex, and Duplicate Names", () =>
        {
            var doc = ScewinParser.Parse(SampleNvram);
            T.Assert(doc.Questions[0].HelpString.Contains("Only if System supports 64 bit PCI Decoding."), "Multi-line help string missing.");
            T.Assert(!doc.Questions[0].HasDuplicateName, "Question 0 should not be duplicate.");
            T.Assert(doc.Questions[1].HasDuplicateName && doc.Questions[2].HasDuplicateName, "Questions 1 & 2 share name and should be marked duplicate.");
            T.Assert(doc.Questions[1].MapString == "PL1_MAP", $"Map String should be captured separately, got '{doc.Questions[1].MapString}'");
            T.Assert(!doc.Questions[1].HelpString.Contains("PL1_MAP"), "Map String should not leak into HelpString.");
            // Verify EndLineIndex does not include trailing blank lines
            T.Assert(doc.RawLines[doc.Questions[0].EndLineIndex].Contains("[01]Enabled"), "q0 EndLineIndex should end on last option line.");
            T.Assert(doc.RawLines[doc.Questions[2].EndLineIndex].Contains("[01]Enabled"), "q2 EndLineIndex should end on last option line.");
        });

        T.Run("Option modification moves star cleanly and preserves comments", () =>
        {
            var doc = ScewinParser.Parse(SampleNvram);
            var q0 = doc.Questions[0];
            q0.Options[0].IsSelected = false;
            q0.Options[1].IsSelected = true;

            T.Assert(q0.IsModified, "q0 should be marked modified.");
            T.Assert(q0.IsDifferentFromBiosDefault, "q0 should be marked different from BIOS default.");
            var output = ScewinWriter.Serialize(doc);
            T.Assert(output.Contains("Options\t=[00]Disabled\t// Move \"*\" to the desired Option\r\n\t*[01]Enabled"),
                $"Option lines not formatted as expected:\n{output}");

            // Verify FormatQuestionPreview matches Serialize output exactly
            var preview = ScewinWriter.FormatQuestionPreview(doc, q0);
            T.Assert(preview.Contains("Options\t=[00]Disabled\t// Move \"*\" to the desired Option"),
                "FormatQuestionPreview should match Serialize exactly.");

            var reparsed = ScewinParser.Parse(output);
            T.Assert(!reparsed.Questions[0].Options[0].IsSelected, "Option 00 should be unselected after reparse.");
            T.Assert(reparsed.Questions[0].Options[1].IsSelected, "Option 01 should be selected after reparse.");
        });

        T.Run("Value modification preserves trailing comment and validates width", () =>
        {
            var doc = ScewinParser.Parse(SampleNvram);
            var q1 = doc.Questions[1];
            q1.CurrentValue = "<65>";

            var validInfo = q1.ValidateCurrentValue();
            T.Assert(validInfo.IsNumeric && validInfo.IsValid && validInfo.NumericValue == 65, "65 should be valid for 2-byte width.");

            q1.CurrentValue = "<70000>";
            var overflowInfo = q1.ValidateCurrentValue();
            T.Assert(overflowInfo.IsNumeric && !overflowInfo.IsValid && overflowInfo.WarningText is not null,
                "70000 should trigger 2-byte overflow warning.");

            q1.CurrentValue = "<65>";
            var output = ScewinWriter.Serialize(doc);
            T.Assert(output.Contains("Value\t=<65>\t// 0 = Auto"), $"Value line comment not preserved:\n{output}");

            var reparsed = ScewinParser.Parse(output);
            T.Assert(reparsed.Questions[1].CurrentValue == "<65>", "Reparsed value mismatch.");
        });

        T.Run("Reset to BIOS Default works for Options and angle-bracketed Values", () =>
        {
            var doc = ScewinParser.Parse(SampleNvram);
            var q0 = doc.Questions[0];
            q0.Options[0].IsSelected = false;
            q0.Options[1].IsSelected = true;
            T.Assert(q0.TryResetToBiosDefault(), "Reset to BIOS Default should succeed for Options.");
            T.Assert(q0.Options[0].IsSelected && !q0.Options[1].IsSelected, "Option 00 should be re-selected.");

            var q1 = doc.Questions[1];
            q1.CurrentValue = "<125>";
            T.Assert(q1.IsDifferentFromBiosDefault, "q1 should differ from BIOS default 0.");
            T.Assert(q1.TryResetToBiosDefault(), "Reset to BIOS Default should succeed for Value.");
            T.Assert(q1.CurrentValue == "<0>", $"Expected angle-bracketed '<0>', got '{q1.CurrentValue}'");
        });

        T.Run("Encoding preservation for UTF-8 BOM and legacy ANSI/Latin1", () =>
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"NvramTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var ansiPath = Path.Combine(tempDir, "ansi.txt");
                // Byte 0xB0 is degree symbol in Latin1, invalid UTF-8
                var ansiText = "Setup Question\t= Temp Limit 95\u00B0C\r\nToken\t= 0001\r\nValue\t=<95>\r\n";
                var rawBytes = Encoding.Latin1.GetBytes(ansiText);
                File.WriteAllBytes(ansiPath, rawBytes);

                var doc = ScewinParser.ParseFile(ansiPath);
                T.Assert(doc.EncodingDisplayName == "ANSI/Latin1", $"Expected ANSI/Latin1, got {doc.EncodingDisplayName}");
                var outPath = Path.Combine(tempDir, "ansi_out.txt");
                ScewinWriter.SaveFile(doc, outPath);
                var outBytes = File.ReadAllBytes(outPath);
                T.Assert(rawBytes.SequenceEqual(outBytes), "ANSI/Latin1 round-trip bytes must match exactly.");
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        });

        T.Run("Compare two NVRAM documents and apply differences", () =>
        {
            var docA = ScewinParser.Parse(SampleNvram);
            var docB = ScewinParser.Parse(SampleNvram);
            docB.Questions[0].Options[0].IsSelected = false;
            docB.Questions[0].Options[1].IsSelected = true;
            docB.Questions[1].CurrentValue = "<95>";

            var diffs = NvramComparer.Compare(docA, docB);
            T.Assert(diffs.Count == 2, $"Expected 2 diffs, got {diffs.Count}");
            T.Assert(diffs.All(d => d.Status == NvramDiffStatus.Changed && d.CanApplyFromOther), "All diffs should be applicable.");

            foreach (var d in diffs)
            {
                T.Assert(NvramComparer.TryApplyValueFrom(d.CurrentQuestion!, d.OtherQuestion!), "Apply from other should succeed.");
            }

            T.Assert(docA.Questions[0].Options[1].IsSelected, "docA q0 should now be Enabled.");
            T.Assert(docA.Questions[1].CurrentValue == "<95>", "docA q1 should now be <95>.");
        });

        T.Run("Export and Import Tweak Profile with cross-BIOS name fallback", () =>
        {
            var sourceDoc = ScewinParser.Parse(SampleNvram);
            sourceDoc.Questions[0].Options[0].IsSelected = false;
            sourceDoc.Questions[0].Options[1].IsSelected = true;
            sourceDoc.Questions[1].CurrentValue = "<120>";

            var profile = NvramProfileService.CreateProfile(sourceDoc, "My OC Profile", modifiedOnly: true);
            T.Assert(profile.Entries.Count == 2, $"Expected 2 profile entries, got {profile.Entries.Count}");
            var json = NvramProfileService.SerializeProfile(profile);
            var loaded = NvramProfileService.DeserializeProfile(json);

            // Simulate a BIOS update where Token changed for Above 4G Decoding
            var updatedNvram = SampleNvram.Replace("Token\t= 1A2B", "Token\t= 9999");
            var targetDoc = ScewinParser.Parse(updatedNvram);

            var result = NvramProfileService.ApplyProfile(targetDoc, loaded);
            T.Assert(result.AppliedCount == 2, $"Expected 2 applied, got {result.AppliedCount}");
            T.Assert(targetDoc.Questions[0].Options[1].IsSelected, "Above 4G Decoding should apply via unique name fallback.");
            T.Assert(targetDoc.Questions[1].CurrentValue == "<120>", "Power Limit 1 should apply via exact key match.");
        });
    }
}
