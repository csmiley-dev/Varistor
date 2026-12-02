using System;
using System.Collections.Generic;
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

        /// <summary>Simpro labour rates whose name contains any of these are left out when syncing rates.</summary>
        public List<string> ExcludeRatesContaining { get; set; } = new() { "Site Allowance" };

        /// <summary>Markup (%) used to work back a cost rate for hours at a rate that doesn't match a Simpro labour rate.</summary>
        public decimal CustomLabourMarkup { get; set; } = 10m;

        /// <summary>
        /// For hours at a rate that isn't a Simpro labour rate: which Simpro labour type to use,
        /// keyed by the Varistor rate name (e.g. the original hourly-rates.json names).
        /// </summary>
        public Dictionary<string, string> LabourTypeMap { get; set; } = new()
        {
            ["Administration"] = "Administration Rate",
            ["Construct Norm"] = "Const_Normal_Tradesperson",
            ["Construct O/T"] = "Const_Out of Hours_Tradesperson",
            ["Svc Tech Norm"] = "Service Tech_Normal",
            ["Svc Tech O/T"] = "Service Tech_Out of Hours",
            ["Engineer Norm"] = "Junior Engineer",
            ["Project Manager"] = "Project_Manager",
            ["Senior Engineer"] = "Senior Engineer"
        };

        /// <summary>Simpro labour type used for hours at a non-Simpro rate whose rate name isn't in LabourTypeMap.</summary>
        public string DefaultLabourType { get; set; } = "Const_Normal_Tradesperson";

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(BuildUrl) &&
            !string.IsNullOrWhiteSpace(ApiKey) &&
            !ApiKey.StartsWith("PASTE", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// simpro.json next to the running program, or - for PDC, which lives in
        /// X:\BMS\Programs\PDC - the one in the sibling VAR folder, so there's only one key to manage.
        /// </summary>
        public static string SettingsPath
        {
            get
            {
                string local = Path.Combine(AppContext.BaseDirectory, FileName);
                if (File.Exists(local)) return local;
                string sibling = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "VAR", FileName));
                return File.Exists(sibling) ? sibling : local;
            }
        }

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
