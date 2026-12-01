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
    /// variation: one variation section + one cost centre, carrying the variation's PO,
    /// approval date, scope/exclusions and its line items as fixed-price one-off lines.
    /// Re-sending updates the same section/cost centre rather than creating a duplicate.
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

        /// <summary>Creates or updates the variation in Simpro. Returns a short description of what happened.</summary>
        public async Task<string> SendApprovedAsync(ProjectInfo project, Variation variation)
        {
            if (!variation.IsApproved)
                throw new SimproException("Only approved variations can be sent to Simpro.");

            int jobId = ResolveJobNumber(project)
                ?? throw new SimproException($"This project has no Simpro job number. Project number is '{project.ProjectNumber}'.\nSet it with the Simpro Job button.");

            var lineItems = _db.GetLineItems(variation.Id);

            using var client = new SimproClient(_settings);

            var job = await client.GetJobAsync(jobId)
                ?? throw new SimproException($"Simpro job #{jobId} wasn't found. Check the project's Simpro job number.");
            if (!string.Equals(job.Type, "Project", StringComparison.OrdinalIgnoreCase))
                throw new SimproException($"Simpro job #{jobId} ({job.Name}) is a {job.Type} job. Variations can only be added to Project jobs.");

            int? sectionId = variation.SimproJobId == jobId ? variation.SimproSectionId : null;
            int? costCenterId = variation.SimproJobId == jobId ? variation.SimproCostCenterId : null;

            // The link may be stale if someone deleted the section/cost centre in Simpro.
            if (sectionId.HasValue && !await client.SectionExistsAsync(jobId, sectionId.Value))
            {
                sectionId = null;
                costCenterId = null;
            }
            if (sectionId.HasValue && costCenterId.HasValue &&
                !await client.CostCenterExistsAsync(jobId, sectionId.Value, costCenterId.Value))
            {
                costCenterId = null;
            }

            bool isUpdate = costCenterId.HasValue;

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

            var costCenterBody = BuildCostCenterBody(variation, _settings.ApprovedStage, approved: true);

            if (!costCenterId.HasValue)
            {
                int setupCostCenterId = await client.FindSetupCostCenterIdAsync(_settings.CostCenterName)
                    ?? throw new SimproException($"Couldn't find a Simpro cost centre called '{_settings.CostCenterName}'.\nCheck CostCenterName in simpro.json.");
                costCenterBody["CostCenter"] = setupCostCenterId;
                costCenterBody["AutoCalculateLabor"] = false;

                costCenterId = await client.CreateCostCenterAsync(jobId, sectionId.Value, costCenterBody);
                _db.SaveSimproLink(variation.Id, jobId, sectionId, costCenterId, null);
            }
            else
            {
                await client.TryUnlockCostCenterAsync(jobId, sectionId.Value, costCenterId.Value);
                await client.UpdateCostCenterAsync(jobId, sectionId.Value, costCenterId.Value, costCenterBody);
            }

            await client.ReplaceOneOffsAsync(jobId, sectionId.Value, costCenterId.Value, BuildOneOffs(lineItems));

            if (!string.IsNullOrWhiteSpace(_settings.LockType))
                await client.LockCostCenterAsync(jobId, sectionId.Value, costCenterId.Value, _settings.LockType);

            string syncedAt = DateTime.Now.ToString("dd-MM-yyyy");
            _db.SaveSimproLink(variation.Id, jobId, sectionId, costCenterId, syncedAt);

            return isUpdate
                ? $"Updated {variation.VariationNumber} in Simpro job #{jobId}."
                : $"Added {variation.VariationNumber} to Simpro job #{jobId}.";
        }

        /// <summary>
        /// For a variation already in Simpro that has gone back to Pending or been voided in Varistor:
        /// sets the Simpro cost centre to Awaiting Approval (pending) or Declined (voided). Nothing is deleted.
        /// </summary>
        public async Task<string> SetNotApprovedAsync(Variation variation, bool voided)
        {
            if (!variation.IsInSimpro || !variation.SimproJobId.HasValue)
                return "";

            using var client = new SimproClient(_settings);
            int jobId = variation.SimproJobId.Value;
            int sectionId = variation.SimproSectionId!.Value;
            int costCenterId = variation.SimproCostCenterId!.Value;

            if (!await client.CostCenterExistsAsync(jobId, sectionId, costCenterId))
            {
                _db.SaveSimproLink(variation.Id, null, null, null, null);
                return $"{variation.VariationNumber} is no longer in Simpro job #{jobId}, so the link has been cleared.";
            }

            string stage = voided ? "Declined" : "AwaitingApproval";
            await client.TryUnlockCostCenterAsync(jobId, sectionId, costCenterId);
            await client.UpdateCostCenterAsync(jobId, sectionId, costCenterId, BuildCostCenterBody(variation, stage, approved: false));
            if (!string.IsNullOrWhiteSpace(_settings.LockType))
                await client.LockCostCenterAsync(jobId, sectionId, costCenterId, _settings.LockType);

            _db.SaveSimproLink(variation.Id, jobId, sectionId, costCenterId, DateTime.Now.ToString("dd-MM-yyyy"));
            return voided
                ? $"{variation.VariationNumber} marked Declined in Simpro job #{jobId}."
                : $"{variation.VariationNumber} set to Awaiting Approval in Simpro job #{jobId}.";
        }

        private static JsonObject BuildCostCenterBody(Variation v, string stage, bool approved)
        {
            var body = new JsonObject
            {
                ["Name"] = Truncate(v.VariationName, 100),
                ["Stage"] = stage,
                ["Notes"] = BuildNotesHtml(v),
                ["OrderNo"] = approved ? (v.PurchaseOrder ?? "") : ""
            };

            // Simpro: approval date must be set for Pending/InProgress/Complete and null for Declined/AwaitingApproval.
            if (approved)
                body["VariationApprovalDate"] = ToSimproDate(v.ApprovedDate) ?? DateTime.Today.ToString("yyyy-MM-dd");
            else
                body["VariationApprovalDate"] = null;

            return body;
        }

        private static JsonArray BuildOneOffs(List<LineItem> lineItems)
        {
            var items = new JsonArray();

            foreach (var line in lineItems.OrderBy(l => l.ItemNumber))
            {
                bool refund = line.ItemType == "Refund";
                decimal sign = refund ? -1m : 1m;
                string desc = string.IsNullOrWhiteSpace(line.ItemDescription) ? $"Item {line.ItemNumber}" : line.ItemDescription.Trim();
                if (refund) desc = "CREDIT: " + desc;

                if (line.MaterialQty != 0 && line.MaterialCost != 0)
                {
                    items.Add(OneOff("Material", desc, line.MaterialQty * sign, line.MaterialCost));
                }

                if (line.HourlyQty != 0 && line.HourlyRate != 0)
                {
                    items.Add(OneOff("Labor", $"Labour - {desc}", line.HourlyQty * sign, line.HourlyRate));
                }
            }

            return items;
        }

        private static JsonObject OneOff(string type, string description, decimal qty, decimal unitSell) => new JsonObject
        {
            ["Type"] = type,
            ["Description"] = Truncate(description, 1000),
            ["BillableStatus"] = "Billable",
            ["SellPriceExDiscount"] = Math.Round(unitSell, 2),
            ["Total"] = new JsonObject { ["Qty"] = qty }
        };

        private static string BuildNotesHtml(Variation v)
        {
            var sb = new StringBuilder();
            sb.Append($"<p><strong>{Html(v.VariationNumber)} - {Html(v.VariationName)}</strong></p>");
            if (!string.IsNullOrWhiteSpace(v.Notes))
                sb.Append($"<p><strong>Scope of Works</strong><br>{Html(v.Notes).Replace("\n", "<br>")}</p>");
            if (!string.IsNullOrWhiteSpace(v.Exclusions))
                sb.Append($"<p><strong>Exclusions</strong><br>{Html(v.Exclusions).Replace("\n", "<br>")}</p>");
            if (v.IsApproved)
                sb.Append($"<p>Approved by {Html(v.ApprovedBy)} on {Html(v.ApprovedDate)}. PO: {Html(v.PurchaseOrder)}</p>");
            sb.Append("<p><em>Sent from Varistor - edit the variation in Varistor and re-send rather than editing here.</em></p>");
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
