using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace VAR
{
    /// <summary>
    /// Thin wrapper over the Simpro REST API (v1.0) - only the calls Varistor needs.
    /// </summary>
    public class SimproClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly SimproSettings _settings;

        public SimproClient(SimproSettings settings)
        {
            _settings = settings;
            _http = new HttpClient
            {
                BaseAddress = new Uri(settings.BuildUrl.TrimEnd('/') + "/api/v1.0/"),
                Timeout = TimeSpan.FromSeconds(60)
            };
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey.Trim());
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        private string Co => $"companies/{_settings.CompanyId}";

        // ---------- Jobs / sections / cost centres ----------

        /// <summary>Returns the job's Type ("Project" or "Service") and Name, or null if the job doesn't exist.</summary>
        public async Task<(string Type, string Name)?> GetJobAsync(int jobId)
        {
            var node = await SendAsync(HttpMethod.Get, $"{Co}/jobs/{jobId}?columns=ID,Type,Name", allow404: true);
            if (node == null) return null;
            return (node["Type"]?.GetValue<string>() ?? "", node["Name"]?.GetValue<string>() ?? "");
        }

        public async Task<bool> SectionExistsAsync(int jobId, int sectionId)
        {
            var node = await SendAsync(HttpMethod.Get, $"{Co}/jobs/{jobId}/sections/{sectionId}?columns=ID", allow404: true);
            return node != null;
        }

        public async Task<int> CreateVariationSectionAsync(int jobId, string name)
        {
            var body = new JsonObject
            {
                ["Name"] = name,
                ["IsVariation"] = true,
                ["IsVariationRetention"] = false
            };
            var node = await SendAsync(HttpMethod.Post, $"{Co}/jobs/{jobId}/sections/", body);
            return node!["ID"]!.GetValue<int>();
        }

        public async Task RenameSectionAsync(int jobId, int sectionId, string name)
        {
            await SendAsync(HttpMethod.Patch, $"{Co}/jobs/{jobId}/sections/{sectionId}", new JsonObject { ["Name"] = name });
        }

        public async Task<bool> CostCenterExistsAsync(int jobId, int sectionId, int costCenterId)
        {
            var node = await SendAsync(HttpMethod.Get,
                $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/{costCenterId}?columns=ID", allow404: true);
            return node != null;
        }

        public async Task<int> CreateCostCenterAsync(int jobId, int sectionId, JsonObject body)
        {
            var node = await SendAsync(HttpMethod.Post, $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/", body);
            return node!["ID"]!.GetValue<int>();
        }

        public async Task UpdateCostCenterAsync(int jobId, int sectionId, int costCenterId, JsonObject body)
        {
            await SendAsync(HttpMethod.Patch, $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/{costCenterId}", body);
        }

        /// <summary>Replaces every one-off item in the cost centre with the given list.</summary>
        public async Task ReplaceOneOffsAsync(int jobId, int sectionId, int costCenterId, JsonArray items)
        {
            string path = $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/{costCenterId}/oneOffs/";
            if (items.Count == 0)
                await DeleteAllAsync(path); // Simpro rejects a PUT with an empty list (422)
            else
                await SendAsync(HttpMethod.Put, path, items);
        }

        public async Task LockCostCenterAsync(int jobId, int sectionId, int costCenterId, string lockType)
        {
            await SendAsync(HttpMethod.Post, $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/{costCenterId}/lock/",
                new JsonObject { ["Type"] = lockType });
        }

        /// <summary>Unlocks the cost centre. Errors are ignored - it may simply not be locked.</summary>
        public async Task TryUnlockCostCenterAsync(int jobId, int sectionId, int costCenterId)
        {
            try
            {
                await SendAsync(HttpMethod.Delete, $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/{costCenterId}/lock/");
            }
            catch (SimproException) { }
        }

        /// <summary>Looks up a setup cost centre (Setup > Accounts > Cost Centres) by name.</summary>
        public async Task<int?> FindSetupCostCenterIdAsync(string name)
        {
            foreach (var cc in await GetSetupCostCentersAsync())
            {
                if (string.Equals(cc.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                    return cc.Id;
            }
            return null;
        }

        /// <summary>All setup cost centres (Setup > Accounts > Cost Centres).</summary>
        public async Task<List<(int Id, string Name)>> GetSetupCostCentersAsync()
        {
            var list = new List<(int Id, string Name)>();
            var node = await SendAsync(HttpMethod.Get, $"{Co}/setup/accounts/costCenters/?columns=ID,Name&pageSize=250");
            if (node is JsonArray arr)
            {
                foreach (var item in arr)
                {
                    string? name = item?["Name"]?.GetValue<string>()?.Trim();
                    if (!string.IsNullOrEmpty(name))
                        list.Add((item!["ID"]!.GetValue<int>(), name));
                }
            }
            return list;
        }

        /// <summary>Simpro labour rates (Setup > Labour > Labour Rates), excluding archived ones.</summary>
        public async Task<List<SimproLaborRate>> GetLaborRatesAsync()
        {
            var rates = new List<SimproLaborRate>();
            var node = await SendAsync(HttpMethod.Get,
                $"{Co}/setup/labor/laborRates/?columns=ID,Name,CostRate,Markup,Archived&pageSize=250");
            if (node is not JsonArray arr) return rates;

            foreach (var item in arr)
            {
                if (item == null) continue;
                if (item["Archived"]?.GetValue<bool>() == true) continue;
                string name = item["Name"]?.GetValue<string>()?.Trim() ?? "";
                if (name.Length == 0) continue;

                rates.Add(new SimproLaborRate
                {
                    Id = item["ID"]!.GetValue<int>(),
                    Name = name,
                    CostRate = item["CostRate"]?.GetValue<decimal>() ?? 0m,
                    Markup = item["Markup"]?.GetValue<decimal>() ?? 0m
                });
            }
            return rates;
        }

        /// <summary>Replaces every labour line (Simpro labour types, in hours) in the cost centre.</summary>
        public async Task ReplaceLaborAsync(int jobId, int sectionId, int costCenterId, JsonArray items)
        {
            string path = $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/{costCenterId}/labor/";
            if (items.Count == 0)
                await DeleteAllAsync(path); // Simpro rejects a PUT with an empty list (422)
            else
                await SendAsync(HttpMethod.Put, path, items);
        }

        /// <summary>Deletes every item in a cost centre item list (labour or one-offs), one at a time.</summary>
        private async Task DeleteAllAsync(string listPath)
        {
            var node = await SendAsync(HttpMethod.Get, $"{listPath}?columns=ID&pageSize=250");
            if (node is not JsonArray arr) return;
            foreach (var item in arr)
            {
                int? id = item?["ID"]?.GetValue<int>();
                if (id.HasValue)
                    await SendAsync(HttpMethod.Delete, $"{listPath}{id.Value}", allow404: true);
            }
        }

        /// <summary>Deletes a job cost centre. Returns false if Simpro refuses (e.g. it has been claimed).</summary>
        public async Task<bool> TryDeleteCostCenterAsync(int jobId, int sectionId, int costCenterId)
        {
            try
            {
                await SendAsync(HttpMethod.Delete, $"{Co}/jobs/{jobId}/sections/{sectionId}/costCenters/{costCenterId}");
                return true;
            }
            catch (SimproException)
            {
                return false;
            }
        }

        // ---------- plumbing ----------

        private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonNode? body = null, bool allow404 = false)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body != null)
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request);
            }
            catch (TaskCanceledException)
            {
                throw new SimproException("Simpro didn't respond in time. Check your internet connection and try again.");
            }
            catch (HttpRequestException ex)
            {
                throw new SimproException($"Couldn't reach Simpro ({_settings.BuildUrl}).\n{ex.Message}");
            }

            using (response)
            {
                string text = await response.Content.ReadAsStringAsync();

                if (allow404 && response.StatusCode == HttpStatusCode.NotFound)
                    return null;

                if (!response.IsSuccessStatusCode)
                    throw new SimproException(DescribeError(response.StatusCode, method, path, text), (int)response.StatusCode);

                if (string.IsNullOrWhiteSpace(text))
                {
                    // Some creates (e.g. job sections) return 201 with an empty body and the new ID in a header.
                    if (response.Headers.TryGetValues("Resource-ID", out var ids) &&
                        int.TryParse(ids.FirstOrDefault(), out int newId))
                    {
                        return new JsonObject { ["ID"] = newId };
                    }
                    return null;
                }

                try { return JsonNode.Parse(text); }
                catch (JsonException) { return null; }
            }
        }

        private static string DescribeError(HttpStatusCode status, HttpMethod method, string path, string body)
        {
            string detail = body;
            try
            {
                var node = JsonNode.Parse(body);
                if (node?["errors"] is JsonArray errors)
                {
                    detail = string.Join("\n", errors.Select(e =>
                    {
                        string msg = e?["message"]?.ToString() ?? "";
                        string path2 = e?["path"]?.ToString() ?? "";
                        return string.IsNullOrEmpty(path2) ? msg : $"{path2}: {msg}";
                    }));
                }
                else if (node?["message"] != null)
                {
                    detail = node["message"]!.ToString();
                }
            }
            catch (JsonException) { }

            string hint = status switch
            {
                HttpStatusCode.Unauthorized => "\n\nThe API key was rejected. Check ApiKey in simpro.json.",
                HttpStatusCode.Forbidden => "\n\nThe API key doesn't have permission for this.",
                _ => ""
            };

            if (detail.Length > 800) detail = detail.Substring(0, 800) + "...";
            return $"Simpro returned {(int)status} {status} for {method} {path}\n{detail}{hint}";
        }

        public void Dispose() => _http.Dispose();
    }

    /// <summary>A Simpro labour rate. Simpro stores cost + markup; the sell rate is worked out from them.</summary>
    public class SimproLaborRate
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public decimal CostRate { get; set; }
        public decimal Markup { get; set; }

        /// <summary>Sell rate per hour, rounded to cents (cost x (1 + markup%)).</summary>
        public decimal SellRate => Math.Round(CostRate * (1m + Markup / 100m), 2, MidpointRounding.AwayFromZero);

        public static List<SimproLaborRate> Filter(IEnumerable<SimproLaborRate> rates, IEnumerable<string>? excludeContaining)
        {
            var excludes = (excludeContaining ?? Enumerable.Empty<string>()).Where(e => !string.IsNullOrWhiteSpace(e)).ToList();
            return rates
                .Where(r => r.SellRate > 0)
                .Where(r => !excludes.Any(e => r.Name.IndexOf(e, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
