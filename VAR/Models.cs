using System;

namespace VAR
{
    public class ProjectInfo
    {
        public string ProjectName { get; set; } = "";
        public string ProjectNumber { get; set; } = "";
        public string ClientName { get; set; } = "";

        /// <summary>Simpro job number this project's variations go into. Defaults to ProjectNumber.</summary>
        public string? SimproJobNumber { get; set; }
    }

    public class Variation
    {
        public int Id { get; set; }
        public string VariationNumber { get; set; } = "";
        public string VariationName { get; set; } = "";
        public string VariationDate { get; set; } = "";
        public string? ClientContact { get; set; }
        public bool IsApproved { get; set; }
        public bool IsVoided { get; set; }
        public string? ApprovedBy { get; set; }
        public string? ApprovedDate { get; set; }
        public string? PurchaseOrder { get; set; }
        public string? JobNumber { get; set; }
        public decimal TotalValue { get; set; }
        public int DisplayOrder { get; set; }
        public string? CreatedBy { get; set; }
        public string? Notes { get; set; } // displayed to users as "Scope of Works"
        public string? Exclusions { get; set; }

        // Simpro link - set once the variation has been sent to Simpro
        public int? SimproJobId { get; set; }
        public int? SimproSectionId { get; set; }
        public int? SimproCostCenterId { get; set; }
        public string? SimproSyncedAt { get; set; }

        public bool IsInSimpro => SimproSectionId.HasValue && SimproCostCenterId.HasValue;

        public string SimproStatus => IsInSimpro
            ? $"Sent #{SimproJobId} {SimproSyncedAt}"
            : "";

        public string VariationType
        {
            get
            {
                if (TotalValue < 0) return "Credit";
                if (TotalValue == 0) return "Nil-Cost";
                return "Addition";
            }
        }
    }

    public class LineItem
    {
        public int Id { get; set; }
        public int VariationId { get; set; }
        public int ItemNumber { get; set; }
        public string ItemDescription { get; set; } = "";
        public string ItemType { get; set; } = "Cost";  // "Cost" or "Refund"
        public decimal MaterialQty { get; set; }
        public decimal MaterialCost { get; set; }
        public decimal MaterialTotal => MaterialQty * MaterialCost * (ItemType == "Refund" ? -1 : 1);
        public decimal HourlyQty { get; set; }
        public decimal HourlyRate { get; set; }
        public decimal LabourTotal => HourlyQty * HourlyRate * (ItemType == "Refund" ? -1 : 1);

        /// <summary>Name of the project hourly rate this line uses (null = custom rate / legacy line).</summary>
        public string? RateName { get; set; }

        /// <summary>Simpro cost centre (Setup > Accounts > Cost Centres) this line goes into. Null = default (Onsite).</summary>
        public string? CostCentre { get; set; }

        /// <summary>Rate before the last "Sync Rates" in the editor, so it can be reverted. Null = not synced.</summary>
        public string? OrigRateName { get; set; }
        public decimal? OrigHourlyRate { get; set; }
        public decimal LineTotal => MaterialTotal + LabourTotal;
    }

    public class HourlyRate
    {
        public int Id { get; set; }
        public string RateName { get; set; } = "";

        /// <summary>Sell rate per hour (ex GST) - what Varistor charges.</summary>
        public decimal RateValue { get; set; }

        // Simpro labour rate details, when the rate came from Simpro
        public int? SimproLaborTypeId { get; set; }
        public decimal? CostRate { get; set; }
        public decimal? Markup { get; set; }

        /// <summary>Text shown in the editor's Hourly Rate dropdown.</summary>
        public string Label => $"{RateName} (${RateValue:F2})";
    }

    /// <summary>A quick-pick line from line-presets.json (description + rate + cost centre).</summary>
    public class LinePreset
    {
        public string Description { get; set; } = "";
        public string? HourlyRate { get; set; }
        public string? CostCentre { get; set; }
        public decimal? Hours { get; set; }
    }

    public class VariationSummary
    {
        public decimal TotalAdditions { get; set; }
        public decimal TotalCredits { get; set; }
        public decimal NetValue => TotalAdditions + TotalCredits;

        public decimal ApprovedAdditions { get; set; }
        public decimal ApprovedCredits { get; set; }
        public decimal ApprovedNetValue => ApprovedAdditions + ApprovedCredits;

        public decimal VoidedAdditions { get; set; }
        public decimal VoidedCredits { get; set; }
        public decimal VoidedNetValue => VoidedAdditions + VoidedCredits;
    }
}
