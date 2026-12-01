using System;
using System.IO;
using System.Text.Json;

namespace VAR
{
    /// <summary>
    /// Simpro connection settings, read from simpro.json next to Varistor.exe
    /// (X:\BMS\Programs\VAR\simpro.json). The real file holds the API key, so it is
    /// never committed - only config-templates\simpro.json (no key) lives in git.
    /// </summary>
    public class SimproSettings
    {
        public const string FileName = "simpro.json";

        /// <summary>e.g. https://ljservices.simprosuite.com</summary>
        public string BuildUrl { get; set; } = "";

        /// <summary>API key from Simpro: System Setup > API > Applications.</summary>
        public string ApiKey { get; set; } = "";

        /// <summary>Simpro company ID. Single-company builds use 0.</summary>
        public int CompanyId { get; set; } = 0;

        /// <summary>Name of the Simpro cost centre (Setup > Accounts > Cost Centres) used for variation cost centres.</summary>
        public string CostCenterName { get; set; } = "Onsite";

        /// <summary>Simpro cost centre stage given to an approved variation.</summary>
        public string ApprovedStage { get; set; } = "InProgress";

        /// <summary>Lock type applied after the lines are pushed (Items, Estimates or Revised). Empty = don't lock.</summary>
        public string LockType { get; set; } = "Items";

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(BuildUrl) &&
            !string.IsNullOrWhiteSpace(ApiKey) &&
            !ApiKey.StartsWith("PASTE", StringComparison.OrdinalIgnoreCase);

        public static string SettingsPath => Path.Combine(AppContext.BaseDirectory, FileName);

        public static SimproSettings Load()
        {
            if (!File.Exists(SettingsPath))
                return new SimproSettings();

            try
            {
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                };
                return JsonSerializer.Deserialize<SimproSettings>(File.ReadAllText(SettingsPath), options)
                       ?? new SimproSettings();
            }
            catch (Exception ex)
            {
                throw new SimproException($"Couldn't read {SettingsPath}:\n{ex.Message}");
            }
        }
    }

    public class SimproException : Exception
    {
        public int? StatusCode { get; }

        public SimproException(string message, int? statusCode = null) : base(message)
        {
            StatusCode = statusCode;
        }
    }
}
