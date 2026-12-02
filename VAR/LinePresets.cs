using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VAR
{
    /// <summary>
    /// Quick-pick line presets (description + hourly rate + Simpro cost centre), read from
    /// line-presets.json next to Varistor.exe so they can be edited without a rebuild.
    /// </summary>
    public static class LinePresets
    {
        public const string FileName = "line-presets.json";

        public static string FilePath => Path.Combine(AppContext.BaseDirectory, FileName);

        /// <summary>Used when line-presets.json is missing or unreadable.</summary>
        public static List<LinePreset> Defaults => new()
        {
            new() { Description = "Administration", HourlyRate = "Administration Rate", CostCentre = "Onsite", Hours = 1 },
            new() { Description = "Drafting", HourlyRate = "Junior Engineer", CostCentre = "Offsite_Engineering" },
            new() { Description = "Programming & Graphics", HourlyRate = "Junior Engineer", CostCentre = "Offsite_Engineering" },
            new() { Description = "Commissioning", HourlyRate = "Service Tech_Normal", CostCentre = "Offsite_Engineering" },
            new() { Description = "Project Management", HourlyRate = "Project_Manager", CostCentre = "Onsite" },
            new() { Description = "Modify Switchboard", HourlyRate = "Const_Normal_Tradesperson", CostCentre = "Offsite_Manufacture" }
        };

        public static List<LinePreset> Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        ReadCommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true
                    };
                    var presets = JsonSerializer.Deserialize<List<LinePreset>>(File.ReadAllText(FilePath), options);
                    if (presets != null)
                        return presets.Where(p => !string.IsNullOrWhiteSpace(p.Description)).ToList();
                }
            }
            catch
            {
                // fall through to the defaults
            }
            return Defaults;
        }
    }
}
