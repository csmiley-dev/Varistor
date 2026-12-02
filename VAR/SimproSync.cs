using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace VAR
{
    /// <summary>
    /// Pushes a Varistor variation into its Simpro project job as an embedded (standard)
    /// variation: one variation section, with one cost centre per Simpro cost centre used by
    /// its lines (Onsite, Offsite_Engineering, ...). Each cost centre carries the variation's
    /// PO, approval date and scope/exclusions (in Info). Materials go in as one-off lines;
    /// hours go in as Simpro labour lines (in hours) at the Simpro labour type whose sell rate
    /// matches, or as one-off labour lines with a worked-back cost when no Simpro rate matches.
    /// Re-sending updates the same section/cost centres rather than creating duplicates.
    /// </summary>
    public class SimproSync
    {
        private readonly DatabaseHelper _db;
        private readonly SimproSettings _settings;

        public SimproSync(DatabaseHelper db, SimproSettings settings)
        {
            _db = db;
            _settings = settings;
        }

        /// <summary>The Simpro job number for this project: the override if set, otherwise the project number.</summary>
        public static int? ResolveJobNumber(ProjectInfo project)
        {
            string raw = !string.IsNullOrWhiteSpace(project.SimproJobNumber) ? project.SimproJobNumber! : project.ProjectNumber;
            string digits = new string((raw ?? "").Where(char.IsDigit).ToArray());
            return int.TryParse(digits, out int n) && n > 0 ? n : null;
        }

        public static string SectionName(Variation v) => $"{v.VariationNumber} - {v.VariationName}";

        public string DefaultCostCentre => string.IsNullOrWhiteSpace(_settings.CostCenterName) ? "Onsite" : _settings.CostCenterName.Trim();

        // ===================== rates / cost centre lists =====================

        /// <summary>Current Simpro labour rates as project hourly rates (sell rate = cost x markup).</summary>
        public async Task<List<HourlyRate>> FetchSimproRatesAsync()
        {
            using var client = new SimproClient(_settings);
            var rates = SimproLaborRate.Filter(await client.GetLaborRatesAsync(), _settings.ExcludeRatesContaining);
            return rates.Select(r => new HourlyRate
            {
                RateName = r.Name,
                RateValue = r.SellRate,
                SimproLaborTypeId = r.Id,
                CostRate = r.CostRate,
                Markup = r.Markup
            }).ToList();
        }

        /// <summary>Refreshes the project's cached list of Simpro cost centres. Returns the names.</summary>
        public async Task<List<string>> RefreshCostCentreCacheAsync()
        {
            using var client = new SimproClient(_settings);
            var list = await client.GetSetupCostCentersAsync();
            _db.SaveCachedCostCentres(list);
            return list.Select(c => c.Name).ToList();
        }

        // ===================== send =====================

        /// <summary>Creates or updates the variation in Simpro. Returns a short description of what happened.</summary>
        public async Task<string> SendApprovedAsync(ProjectInfo project, Variation variation)
        {
            if (!variation.IsApproved)
                throw new SimproException("Only approved variations can be sent to Simpro.");

            int jobId = ResolveJobNumber(project)
                ?? throw new SimproException($"This project has no Simpro job number. Project number is '{project.ProjectNumber}'.\nSet it with the Simpro Job button.");

            var lineItems = _db.GetLineItems(variation.Id)
                .Where(l => l.LineTotal != 0 || l.MaterialQty != 0 || l.HourlyQty != 0)
                .OrderBy(l => l.ItemNumber)
                .ToList();

            using var client = new SimproClient(_settings);

            var job = await client.GetJobAsync(jobId)
                ?? throw new SimproException($"Simpro job #{jobId} wasn't found. Check the project's Simpro job number.");
            if (!string.Equals(job.Type, "Project", StringComparison.OrdinalIgnoreCase))
                throw new SimproException($"Simpro job #{jobId} ({job.Name}) is a {job.Type} job. Variations can only be added to Project jobs.");

            var setupCostCentres = await client.GetSetupCostCentersAsync();
            _db.SaveCachedCostCentres(setupCostCentres);
            var simproRates = await client.GetLaborRatesAsync();
            // Project rates (current + original) let older lines saved without a rate name be identified by value.
            var projectRates = _db.GetHourlyRates().Concat(_db.GetOriginalHourlyRates()).ToList();

            // Group the lines by Simpro cost centre, checking every name exists in Simpro first.
            var groups = new Dictionary<string, List<LineItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lineItems)
            {
                string name = string.IsNullOrWhiteSpace(line.CostCentre) ? DefaultCostCentre : line.CostCentre!.Trim();
                if (!groups.TryGetValue(name, out var list)) groups[name] = list = new List<LineItem>();
                list.Add(line);
            }
            if (groups.Count == 0) groups[DefaultCostCentre] = new List<LineItem>();

            var unknown = groups.Keys.Where(k => !setupCostCentres.Any(c => c.Name.Equals(k, StringComparison.OrdinalIgnoreCase))).ToList();
            if (unknown.Count > 0)
                throw new SimproException($"These cost centres don't exist in Simpro: {string.Join(", ", unknown)}\n\n" +
                    $"Simpro has: {string.Join(", ", setupCostCentres.Select(c => c.Name))}");

            // ---- section ----
            int? sectionId = variation.SimproJobId == jobId ? variation.SimproSectionId : null;
            if (sectionId.HasValue && !await client.SectionExistsAsync(jobId, sectionId.Value))
                sectionId = null;

            var existing = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (sectionId.HasValue)
            {
                existing = _db.GetSimproCostCenters(variation.Id);

                // Variations sent by the first version of the integration only stored one cost centre.
                if (existing.Count == 0 && variation.SimproCostCenterId.HasValue)
                {
                    existing[DefaultCostCentre] = variation.SimproCostCenterId.Value;
                    _db.SetSimproCostCenter(variation.Id, DefaultCostCentre, variation.SimproCostCenterId.Value);
                }

                // Drop links to cost centres someone has deleted in Simpro.
                foreach (var kv in existing.ToList())
                {
                    if (!await client.CostCenterExistsAsync(jobId, sectionId.Value, kv.Value))
                    {
                        existing.Remove(kv.Key);
                        _db.SetSimproCostCenter(variation.Id, kv.Key, null);
                    }
                }
            }
            else
            {
                _db.ClearSimproCostCenters(variation.Id);
            }

            bool isUpdate = sectionId.HasValue;

            if (!sectionId.HasValue)
            {
                sectionId = await client.CreateVariationSectionAsync(jobId, SectionName(variation));
                // Save straight away so a later failure doesn't leave an orphaned section on retry.
                _db.SaveSimproLink(variation.Id, jobId, sectionId, null, null);
            }
            else
            {
                await client.RenameSectionAsync(jobId, sectionId.Value, SectionName(variation));
            }

            // ---- one cost centre per group ----
            int? firstCostCenterId = null;
            int customLabourLines = 0;
            foreach (var group in groups)
            {
                string ccName = setupCostCentres.First(c => c.Name.Equals(group.Key, StringComparison.OrdinalIgnoreCase)).Name;
                int setupId = setupCostCentres.First(c => c.Name == ccName).Id;

                var body = BuildCostCenterBody(variation, ccName, _settings.ApprovedStage, approved: true);

                if (!existing.TryGetValue(ccName, out int costCenterId))
                {
                    body["CostCenter"] = setupId;
                    body["AutoCalculateLabor"] = false;
                    costCenterId = await client.CreateCostCenterAsync(jobId, sectionId.Value, body);
                    _db.SetSimproCostCenter(variation.Id, ccName, costCenterId);
                }
                else
                {
                    await client.TryUnlockCostCenterAsync(jobId, sectionId.Value, costCenterId);
                    await client.UpdateCostCenterAsync(jobId, sectionId.Value, costCenterId, body);
                }

                var (oneOffs, labour, custom) = BuildItems(group.Value, simproRates, projectRates);
                customLabourLines += custom;
                await client.ReplaceOneOffsAsync(jobId, sectionId.Value, costCenterId, oneOffs);
                await client.ReplaceLaborAsync(jobId, sectionId.Value, costCenterId, labour);

                if (!string.IsNullOrWhiteSpace(_settings.LockType))
                    await client.LockCostCenterAsync(jobId, sectionId.Value, costCenterId, _settings.LockType);

                firstCostCenterId ??= costCenterId;
            }

            // ---- cost centres no longer used by any line ----
            var leftOver = new List<string>();
            foreach (var kv in existing.Where(kv => !groups.Keys.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)).ToList())
            {
                if (await client.TryDeleteCostCenterAsync(jobId, sectionId.Value, kv.Value))
                {
                    _db.SetSimproCostCenter(variation.Id, kv.Key, null);
                }
                else
                {
                    // Probably already claimed - empty it instead so the totals stay right.
                    await client.TryUnlockCostCenterAsync(jobId, sectionId.Value, kv.Value);
                    await client.ReplaceOneOffsAsync(jobId, sectionId.Value, kv.Value, new JsonArray());
                    await client.ReplaceLaborAsync(jobId, sectionId.Value, kv.Value, new JsonArray());
                    leftOver.Add(kv.Key);
                }
            }

            string syncedAt = DateTime.Now.ToString("dd-MM-yyyy");
            _db.SaveSimproLink(variation.Id, jobId, sectionId, firstCostCenterId, syncedAt);

            var msg = new StringBuilder(isUpdate
                ? $"Updated {variation.VariationNumber} in Simpro job #{jobId}."
                : $"Added {variation.VariationNumber} to Simpro job #{jobId}.");
            msg.Append($"\n\nCost centres: {string.Join(", ", groups.Keys)}");
            if (customLabourLines > 0)
                msg.Append($"\n\n{customLabourLines} labour line(s) use a rate that isn't a Simpro labour rate. They went in as Simpro labour at your sell rate, with the cost worked back at {_settings.CustomLabourMarkup:0.##}% markup.");
            if (leftOver.Count > 0)
                msg.Append($"\n\nNo lines use {string.Join(", ", leftOver)} any more, but Simpro wouldn't delete it (it may have been claimed), so it has been emptied instead.");
            return msg.ToString();
        }

        /// <summary>
        /// For a variation already in Simpro that has gone back to Pending or been voided in Varistor:
        /// sets its Simpro cost centres to Awaiting Approval (pending) or Declined (voided). Nothing is deleted.
        /// </summary>
        public async Task<string> SetNotApprovedAsync(Variation variation, bool voided)
        {
            if (!variation.IsInSimpro || !variation.SimproJobId.HasValue)
                return "";

            using var client = new SimproClient(_settings);
            int jobId = variation.SimproJobId.Value;
            int sectionId = variation.SimproSectionId!.Value;

            var costCentres = _db.GetSimproCostCenters(variation.Id);
            if (costCentres.Count == 0 && variation.SimproCostCenterId.HasValue)
                costCentres[DefaultCostCentre] = variation.SimproCostCenterId.Value;

            string stage = voided ? "Declined" : "AwaitingApproval";
            int updated = 0;
            foreach (var kv in costCentres)
            {
                if (!await client.CostCenterExistsAsync(jobId, sectionId, kv.Value))
                {
                    _db.SetSimproCostCenter(variation.Id, kv.Key, null);
                    continue;
                }

                await client.TryUnlockCostCenterAsync(jobId, sectionId, kv.Value);
                await client.UpdateCostCenterAsync(jobId, sectionId, kv.Value,
                    BuildCostCenterBody(variation, kv.Key, stage, approved: false));
                if (!string.IsNullOrWhiteSpace(_settings.LockType))
                    await client.LockCostCenterAsync(jobId, sectionId, kv.Value, _settings.LockType);
                updated++;
            }

            if (updated == 0)
            {
                _db.SaveSimproLink(variation.Id, null, null, null, null);
                _db.ClearSimproCostCenters(variation.Id);
                return $"{variation.VariationNumber} is no longer in Simpro job #{jobId}, so the link has been cleared.";
            }

            _db.SaveSimproLink(variation.Id, jobId, sectionId, variation.SimproCostCenterId, DateTime.Now.ToString("dd-MM-yyyy"));
            return voided
                ? $"{variation.VariationNumber} marked Declined in Simpro job #{jobId}."
                : $"{variation.VariationNumber} set to Awaiting Approval in Simpro job #{jobId}.";
        }

        // ===================== payloads =====================

        private static JsonObject BuildCostCenterBody(Variation v, string costCentreName, string stage, bool approved)
        {
            var body = new JsonObject
            {
                ["Name"] = Truncate(costCentreName, 100),
                ["Stage"] = stage,
                // "Description" is the cost centre's Info tab; Notes is left empty.
                ["Description"] = BuildInfoHtml(v),
                ["Notes"] = "",
                ["OrderNo"] = approved ? (v.PurchaseOrder ?? "") : ""
            };

            // Simpro: approval date must be set for Pending/InProgress/Complete and null for Declined/AwaitingApproval.
            if (approved)
                body["VariationApprovalDate"] = ToSimproDate(v.ApprovedDate) ?? DateTime.Today.ToString("yyyy-MM-dd");
            else
                body["VariationApprovalDate"] = null;

            return body;
        }

        /// <summary>
        /// Splits lines into Simpro one-off items (materials, plus hours at non-Simpro rates) and
        /// labour items (hours at a Simpro labour type). Returns how many labour lines were custom.
        /// </summary>
        private (JsonArray OneOffs, JsonArray Labour, int CustomLabour) BuildItems(List<LineItem> lines, List<SimproLaborRate> simproRates, List<HourlyRate>? projectRates = null)
        {
            var oneOffs = new JsonArray();
            var labour = new JsonArray();
            int custom = 0;

            foreach (var line in lines)
            {
                bool refund = line.ItemType == "Refund";
                decimal sign = refund ? -1m : 1m;
                string desc = string.IsNullOrWhiteSpace(line.ItemDescription) ? $"Item {line.ItemNumber}" : line.ItemDescription.Trim();
                if (refund) desc = "CREDIT: " + desc;

                if (line.MaterialQty != 0 && line.MaterialCost != 0)
                {
                    oneOffs.Add(new JsonObject
                    {
                        ["Type"] = "Material",
                        ["Description"] = Truncate(desc, 1000),
                        ["BillableStatus"] = "Billable",
                        ["SellPriceExDiscount"] = Math.Round(line.MaterialCost, 2),
                        ["Total"] = new JsonObject { ["Qty"] = line.MaterialQty * sign }
                    });
                }

                if (line.HourlyQty != 0 && line.HourlyRate != 0)
                {
                    decimal sell = Math.Round(line.HourlyRate, 2);
                    var match = MatchLaborRate(line, simproRates);
                    if (match != null)
                    {
                        // Simpro labour type at its own rate: keeps Simpro's cost; sell set exactly to
                        // Varistor's rate (Simpro's cost x markup can be a fraction of a cent off).
                        labour.Add(new JsonObject
                        {
                            ["LaborType"] = match.Id,
                            ["SellPriceExDiscount"] = sell,
                            ["Total"] = new JsonObject { ["Qty"] = line.HourlyQty * sign }
                        });
                        continue;
                    }

                    custom++;
                    decimal markup = _settings.CustomLabourMarkup;
                    decimal cost = Math.Round(sell / (1m + markup / 100m), 2, MidpointRounding.AwayFromZero);
                    var labourType = PickLabourTypeForCustomRate(line, simproRates, projectRates);
                    if (labourType != null)
                    {
                        // Rate isn't a Simpro rate: still real labour hours, at the closest Simpro labour
                        // type, with Varistor's sell rate and a cost worked back from it.
                        labour.Add(new JsonObject
                        {
                            ["LaborType"] = labourType.Id,
                            ["LaborRate"] = cost,
                            ["SellPriceExDiscount"] = sell,
                            ["Total"] = new JsonObject { ["Qty"] = line.HourlyQty * sign }
                        });
                    }
                    else
                    {
                        // No usable Simpro labour type at all - fall back to a one-off labour line.
                        oneOffs.Add(new JsonObject
                        {
                            ["Type"] = "Labor",
                            ["Description"] = Truncate($"Labour - {desc}", 1000),
                            ["BillableStatus"] = "Billable",
                            ["EstimatedCost"] = cost,
                            ["SellPriceExDiscount"] = sell,
                            ["Total"] = new JsonObject { ["Qty"] = line.HourlyQty * sign }
                        });
                    }
                }
            }

            return (oneOffs, labour, custom);
        }

        /// <summary>
        /// The Simpro labour rate for a line: same name and sell rate, or (for lines without a
        /// rate name) the Simpro rate whose sell rate equals the line's rate. Null = no match.
        /// </summary>
        public static SimproLaborRate? MatchLaborRate(LineItem line, List<SimproLaborRate> simproRates)
        {
            const decimal tolerance = 0.005m;

            if (!string.IsNullOrWhiteSpace(line.RateName))
            {
                var byName = simproRates.FirstOrDefault(r => r.Name.Equals(line.RateName!.Trim(), StringComparison.OrdinalIgnoreCase));
                if (byName != null && Math.Abs(byName.SellRate - line.HourlyRate) < tolerance)
                    return byName;
            }

            return simproRates
                .Where(r => Math.Abs(r.SellRate - line.HourlyRate) < tolerance)
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        /// <summary>
        /// Simpro labour type for hours at a rate that doesn't match a Simpro rate: the line's rate
        /// name if Simpro has it, else LabourTypeMap for that name, else DefaultLabourType.
        /// </summary>
        private SimproLaborRate? PickLabourTypeForCustomRate(LineItem line, List<SimproLaborRate> simproRates, List<HourlyRate>? projectRates)
        {
            SimproLaborRate? ByName(string? n) => string.IsNullOrWhiteSpace(n) ? null :
                simproRates.FirstOrDefault(r => r.Name.Equals(n.Trim(), StringComparison.OrdinalIgnoreCase));

            string? name = line.RateName;
            if (string.IsNullOrWhiteSpace(name) && projectRates != null)
                name = projectRates.FirstOrDefault(r => r.RateValue == line.HourlyRate)?.RateName;

            var type = ByName(name);
            if (type != null) return type;

            if (!string.IsNullOrWhiteSpace(name) && _settings.LabourTypeMap != null)
            {
                var mapped = _settings.LabourTypeMap.FirstOrDefault(kv => kv.Key.Trim().Equals(name!.Trim(), StringComparison.OrdinalIgnoreCase));
                type = ByName(mapped.Value);
                if (type != null) return type;
            }

            return ByName(_settings.DefaultLabourType) ?? simproRates.FirstOrDefault();
        }

        private static string BuildInfoHtml(Variation v)
        {
            var sb = new StringBuilder();
            sb.Append($"<p><strong>{Html(v.VariationNumber)} - {Html(v.VariationName)}</strong></p>");
            if (!string.IsNullOrWhiteSpace(v.Notes))
                sb.Append($"<p><strong>Scope of Works</strong><br>{Html(v.Notes).Replace("\n", "<br>")}</p>");
            if (!string.IsNullOrWhiteSpace(v.Exclusions))
                sb.Append($"<p><strong>Exclusions</strong><br>{Html(v.Exclusions).Replace("\n", "<br>")}</p>");
            if (v.IsApproved)
                sb.Append($"<p>Approved by {Html(v.ApprovedBy)} on {Html(v.ApprovedDate)}. PO: {Html(v.PurchaseOrder)}</p>");
            return sb.ToString();
        }

        /// <summary>Varistor stores dates as dd-MM-yyyy; Simpro wants yyyy-MM-dd.</summary>
        public static string? ToSimproDate(string? varistorDate)
        {
            if (string.IsNullOrWhiteSpace(varistorDate)) return null;
            string[] formats = { "dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" };
            return DateTime.TryParseExact(varistorDate.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.ToString("yyyy-MM-dd")
                : null;
        }

        private static string Html(string? s) => WebUtility.HtmlEncode(s ?? "");

        private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max);
    }
}
