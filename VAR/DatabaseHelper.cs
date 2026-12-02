using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VAR
{
    public class DatabaseHelper
    {
        private readonly string _dbPath;

        public DatabaseHelper(string dbPath)
        {
            _dbPath = dbPath;
            MigrateDatabase();
        }

        private void MigrateDatabase()
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            EnsureColumnExists(connection, "IsVoided", "INTEGER DEFAULT 0");
            EnsureColumnExists(connection, "CreatedBy", "TEXT");
            EnsureColumnExists(connection, "Notes", "TEXT");
            EnsureColumnExists(connection, "Exclusions", "TEXT");
            EnsureColumnExists(connection, "SimproJobId", "INTEGER");
            EnsureColumnExists(connection, "SimproSectionId", "INTEGER");
            EnsureColumnExists(connection, "SimproCostCenterId", "INTEGER");
            EnsureColumnExists(connection, "SimproSyncedAt", "TEXT");
            EnsureColumnExists(connection, "SimproJobNumber", "TEXT", "Project");
            EnsureColumnExists(connection, "RatesSource", "TEXT", "Project");

            // Line items: which named rate / Simpro cost centre each line uses, plus the
            // pre-sync rate so "Sync Rates" in the editor can be reverted.
            EnsureColumnExists(connection, "RateName", "TEXT", "LineItems");
            EnsureColumnExists(connection, "CostCentre", "TEXT", "LineItems");
            EnsureColumnExists(connection, "OrigRateName", "TEXT", "LineItems");
            EnsureColumnExists(connection, "OrigHourlyRate", "REAL", "LineItems");

            // Hourly rates: Simpro labour type details when a rate came from Simpro
            Execute(connection, @"CREATE TABLE IF NOT EXISTS HourlyRates (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    RateName TEXT NOT NULL UNIQUE,
                    RateValue REAL NOT NULL)");
            EnsureColumnExists(connection, "SimproLaborTypeId", "INTEGER", "HourlyRates");
            EnsureColumnExists(connection, "CostRate", "REAL", "HourlyRates");
            EnsureColumnExists(connection, "Markup", "REAL", "HourlyRates");

            // Snapshot of the rates the project was set up with, for "Revert to original".
            // Projects created before this existed: their current rates ARE the originals.
            bool hadOriginals = TableExists(connection, "OriginalHourlyRates");
            Execute(connection, @"CREATE TABLE IF NOT EXISTS OriginalHourlyRates (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    RateName TEXT NOT NULL UNIQUE,
                    RateValue REAL NOT NULL,
                    SimproLaborTypeId INTEGER,
                    CostRate REAL,
                    Markup REAL)");
            if (!hadOriginals)
            {
                Execute(connection, @"INSERT INTO OriginalHourlyRates (RateName, RateValue, SimproLaborTypeId, CostRate, Markup)
                    SELECT RateName, RateValue, SimproLaborTypeId, CostRate, Markup FROM HourlyRates");
            }

            // Simpro cost centres created for each variation (one per cost centre used by its lines)
            Execute(connection, @"CREATE TABLE IF NOT EXISTS SimproCostCenters (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    VariationId INTEGER NOT NULL,
                    CostCentreName TEXT NOT NULL,
                    SimproCostCenterId INTEGER NOT NULL)");

            // Cached list of Simpro's setup cost centres, so the editor works offline
            Execute(connection, @"CREATE TABLE IF NOT EXISTS SimproCostCentreList (
                    Id INTEGER PRIMARY KEY,
                    Name TEXT NOT NULL)");
        }

        private static void Execute(SQLiteConnection connection, string sql)
        {
            using var command = new SQLiteCommand(sql, connection);
            command.ExecuteNonQuery();
        }

        private static bool TableExists(SQLiteConnection connection, string tableName)
        {
            using var command = new SQLiteCommand("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name", connection);
            command.Parameters.AddWithValue("@name", tableName);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        private static void EnsureColumnExists(SQLiteConnection connection, string columnName, string columnDefinition, string tableName = "Variations")
        {
            string checkColumn = $"PRAGMA table_info({tableName})";
            using var checkCommand = new SQLiteCommand(checkColumn, connection);
            using var reader = checkCommand.ExecuteReader();

            bool hasColumn = false;
            while (reader.Read())
            {
                if (reader.GetString(1) == columnName)
                {
                    hasColumn = true;
                    break;
                }
            }
            reader.Close();

            if (!hasColumn)
            {
                string addColumn = $"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnDefinition}";
                using var alterCommand = new SQLiteCommand(addColumn, connection);
                alterCommand.ExecuteNonQuery();
            }
        }

        public List<string> GetStaffNames()
        {
            var names = new List<string>();

            try
            {
                string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "staff.json");
                if (!File.Exists(configPath))
                    return names;

                string json = File.ReadAllText(configPath);
                var parsed = JsonSerializer.Deserialize<List<string>>(json);
                if (parsed != null)
                    names.AddRange(parsed);
            }
            catch
            {
                // Malformed staff.json shouldn't block the editor from opening
            }

            return names;
        }

        public ProjectInfo GetProjectInfo()
        {
            var projectInfo = new ProjectInfo();

            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string query = "SELECT ProjectName, ProjectNumber, ClientName, SimproJobNumber FROM Project LIMIT 1";
            using var command = new SQLiteCommand(query, connection);
            using var reader = command.ExecuteReader();

            if (reader.Read())
            {
                projectInfo.ProjectName = reader.GetString(0);
                projectInfo.ProjectNumber = reader.GetString(1);
                projectInfo.ClientName = reader.GetString(2);
                projectInfo.SimproJobNumber = reader.IsDBNull(3) ? null : reader.GetString(3);
            }

            return projectInfo;
        }

        public List<Variation> GetAllVariations()
        {
            var variations = new List<Variation>();

            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string query = @"SELECT Id, VariationNumber, VariationName, VariationDate, ClientContact,
                            IsApproved, IsVoided, ApprovedBy, ApprovedDate, PurchaseOrder, JobNumber, TotalValue, DisplayOrder,
                            CreatedBy, Notes, Exclusions,
                            SimproJobId, SimproSectionId, SimproCostCenterId, SimproSyncedAt
                            FROM Variations ORDER BY DisplayOrder, Id";

            using var command = new SQLiteCommand(query, connection);
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                variations.Add(new Variation
                {
                    Id = reader.GetInt32(0),
                    VariationNumber = reader.GetString(1),
                    VariationName = reader.GetString(2),
                    VariationDate = reader.GetString(3),
                    ClientContact = reader.IsDBNull(4) ? null : reader.GetString(4),
                    IsApproved = reader.GetInt32(5) == 1,
                    IsVoided = reader.GetInt32(6) == 1,
                    ApprovedBy = reader.IsDBNull(7) ? null : reader.GetString(7),
                    ApprovedDate = reader.IsDBNull(8) ? null : reader.GetString(8),
                    PurchaseOrder = reader.IsDBNull(9) ? null : reader.GetString(9),
                    JobNumber = reader.IsDBNull(10) ? null : reader.GetString(10),
                    TotalValue = reader.GetDecimal(11),
                    DisplayOrder = reader.IsDBNull(12) ? 0 : reader.GetInt32(12),
                    CreatedBy = reader.IsDBNull(13) ? null : reader.GetString(13),
                    Notes = reader.IsDBNull(14) ? null : reader.GetString(14),
                    Exclusions = reader.IsDBNull(15) ? null : reader.GetString(15),
                    SimproJobId = reader.IsDBNull(16) ? null : reader.GetInt32(16),
                    SimproSectionId = reader.IsDBNull(17) ? null : reader.GetInt32(17),
                    SimproCostCenterId = reader.IsDBNull(18) ? null : reader.GetInt32(18),
                    SimproSyncedAt = reader.IsDBNull(19) ? null : reader.GetString(19)
                });
            }

            return variations;
        }

        public VariationSummary GetVariationSummary()
        {
            var summary = new VariationSummary();
            var variations = GetAllVariations();

            foreach (var variation in variations)
            {
                if (variation.TotalValue > 0)
                {
                    summary.TotalAdditions += variation.TotalValue;
                    if (variation.IsApproved)
                        summary.ApprovedAdditions += variation.TotalValue;
                    if (variation.IsVoided)
                        summary.VoidedAdditions += variation.TotalValue;
                }
                else if (variation.TotalValue < 0)
                {
                    summary.TotalCredits += variation.TotalValue;
                    if (variation.IsApproved)
                        summary.ApprovedCredits += variation.TotalValue;
                    if (variation.IsVoided)
                        summary.VoidedCredits += variation.TotalValue;
                }
            }

            return summary;
        }

        public Variation? GetVariation(int variationId)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string query = @"SELECT Id, VariationNumber, VariationName, VariationDate, ClientContact,
                            IsApproved, IsVoided, ApprovedBy, ApprovedDate, PurchaseOrder, JobNumber, TotalValue, DisplayOrder,
                            CreatedBy, Notes, Exclusions,
                            SimproJobId, SimproSectionId, SimproCostCenterId, SimproSyncedAt
                            FROM Variations WHERE Id = @id";

            using var command = new SQLiteCommand(query, connection);
            command.Parameters.AddWithValue("@id", variationId);
            using var reader = command.ExecuteReader();

            if (reader.Read())
            {
                return new Variation
                {
                    Id = reader.GetInt32(0),
                    VariationNumber = reader.GetString(1),
                    VariationName = reader.GetString(2),
                    VariationDate = reader.GetString(3),
                    ClientContact = reader.IsDBNull(4) ? null : reader.GetString(4),
                    IsApproved = reader.GetInt32(5) == 1,
                    IsVoided = reader.GetInt32(6) == 1,
                    ApprovedBy = reader.IsDBNull(7) ? null : reader.GetString(7),
                    ApprovedDate = reader.IsDBNull(8) ? null : reader.GetString(8),
                    PurchaseOrder = reader.IsDBNull(9) ? null : reader.GetString(9),
                    JobNumber = reader.IsDBNull(10) ? null : reader.GetString(10),
                    TotalValue = reader.GetDecimal(11),
                    DisplayOrder = reader.IsDBNull(12) ? 0 : reader.GetInt32(12),
                    CreatedBy = reader.IsDBNull(13) ? null : reader.GetString(13),
                    Notes = reader.IsDBNull(14) ? null : reader.GetString(14),
                    Exclusions = reader.IsDBNull(15) ? null : reader.GetString(15),
                    SimproJobId = reader.IsDBNull(16) ? null : reader.GetInt32(16),
                    SimproSectionId = reader.IsDBNull(17) ? null : reader.GetInt32(17),
                    SimproCostCenterId = reader.IsDBNull(18) ? null : reader.GetInt32(18),
                    SimproSyncedAt = reader.IsDBNull(19) ? null : reader.GetString(19)
                };
            }

            return null;
        }

        public List<LineItem> GetLineItems(int variationId)
        {
            var lineItems = new List<LineItem>();

            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string query = @"SELECT Id, VariationId, ItemNumber, ItemDescription, ItemType,
                            MaterialQty, MaterialCost, MaterialTotal, HourlyQty, HourlyRate,
                            LabourTotal, LineTotal, RateName, CostCentre, OrigRateName, OrigHourlyRate
                            FROM LineItems WHERE VariationId = @variationId ORDER BY ItemNumber";

            using var command = new SQLiteCommand(query, connection);
            command.Parameters.AddWithValue("@variationId", variationId);
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                lineItems.Add(new LineItem
                {
                    Id = reader.GetInt32(0),
                    VariationId = reader.GetInt32(1),
                    ItemNumber = reader.GetInt32(2),
                    ItemDescription = reader.GetString(3),
                    ItemType = reader.GetString(4),
                    MaterialQty = reader.GetDecimal(5),
                    MaterialCost = reader.GetDecimal(6),
                    HourlyQty = reader.GetDecimal(8),
                    HourlyRate = reader.GetDecimal(9),
                    RateName = reader.IsDBNull(12) ? null : reader.GetString(12),
                    CostCentre = reader.IsDBNull(13) ? null : reader.GetString(13),
                    OrigRateName = reader.IsDBNull(14) ? null : reader.GetString(14),
                    OrigHourlyRate = reader.IsDBNull(15) ? null : reader.GetDecimal(15)
                });
            }

            return lineItems;
        }

        public int SaveVariation(Variation variation, List<LineItem> lineItems)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            using var transaction = connection.BeginTransaction();

            try
            {
                int variationId;

                if (variation.Id == 0)
                {
                    // Get the maximum DisplayOrder and add 1 for new variation (ensures it goes to the bottom)
                    string getMaxOrder = "SELECT COALESCE(MAX(DisplayOrder), -1) FROM Variations";
                    using (var maxCommand = new SQLiteCommand(getMaxOrder, connection))
                    {
                        int maxDisplayOrder = Convert.ToInt32(maxCommand.ExecuteScalar());
                        variation.DisplayOrder = maxDisplayOrder + 1;
                    }

                    // Insert new variation
                    string insertVariation = @"INSERT INTO Variations
                        (VariationNumber, VariationName, VariationDate, ClientContact, IsApproved, IsVoided, ApprovedBy, ApprovedDate, PurchaseOrder, JobNumber, TotalValue, DisplayOrder, CreatedBy, Notes, Exclusions)
                        VALUES (@number, @name, @date, @contact, @approved, @voided, @approvedBy, @approvedDate, @purchaseOrder, @jobNumber, @totalValue, @displayOrder, @createdBy, @notes, @exclusions)";

                    using var command = new SQLiteCommand(insertVariation, connection);
                    command.Parameters.AddWithValue("@number", variation.VariationNumber);
                    command.Parameters.AddWithValue("@name", variation.VariationName);
                    command.Parameters.AddWithValue("@date", variation.VariationDate);
                    command.Parameters.AddWithValue("@contact", (object?)variation.ClientContact ?? DBNull.Value);
                    command.Parameters.AddWithValue("@approved", variation.IsApproved ? 1 : 0);
                    command.Parameters.AddWithValue("@voided", variation.IsVoided ? 1 : 0);
                    command.Parameters.AddWithValue("@approvedBy", (object?)variation.ApprovedBy ?? DBNull.Value);
                    command.Parameters.AddWithValue("@approvedDate", (object?)variation.ApprovedDate ?? DBNull.Value);
                    command.Parameters.AddWithValue("@purchaseOrder", (object?)variation.PurchaseOrder ?? DBNull.Value);
                    command.Parameters.AddWithValue("@jobNumber", (object?)variation.JobNumber ?? DBNull.Value);
                    command.Parameters.AddWithValue("@totalValue", variation.TotalValue);
                    command.Parameters.AddWithValue("@displayOrder", variation.DisplayOrder);
                    command.Parameters.AddWithValue("@createdBy", (object?)variation.CreatedBy ?? DBNull.Value);
                    command.Parameters.AddWithValue("@notes", (object?)variation.Notes ?? DBNull.Value);
                    command.Parameters.AddWithValue("@exclusions", (object?)variation.Exclusions ?? DBNull.Value);
                    command.ExecuteNonQuery();

                    variationId = (int)connection.LastInsertRowId;
                }
                else
                {
                    // Update existing variation
                    string updateVariation = @"UPDATE Variations SET
                        VariationNumber = @number, VariationName = @name, VariationDate = @date,
                        ClientContact = @contact, IsApproved = @approved, IsVoided = @voided, ApprovedBy = @approvedBy,
                        ApprovedDate = @approvedDate, PurchaseOrder = @purchaseOrder, JobNumber = @jobNumber, TotalValue = @totalValue, DisplayOrder = @displayOrder,
                        CreatedBy = @createdBy, Notes = @notes, Exclusions = @exclusions
                        WHERE Id = @id";

                    using var command = new SQLiteCommand(updateVariation, connection);
                    command.Parameters.AddWithValue("@id", variation.Id);
                    command.Parameters.AddWithValue("@number", variation.VariationNumber);
                    command.Parameters.AddWithValue("@name", variation.VariationName);
                    command.Parameters.AddWithValue("@date", variation.VariationDate);
                    command.Parameters.AddWithValue("@contact", (object?)variation.ClientContact ?? DBNull.Value);
                    command.Parameters.AddWithValue("@approved", variation.IsApproved ? 1 : 0);
                    command.Parameters.AddWithValue("@voided", variation.IsVoided ? 1 : 0);
                    command.Parameters.AddWithValue("@approvedBy", (object?)variation.ApprovedBy ?? DBNull.Value);
                    command.Parameters.AddWithValue("@approvedDate", (object?)variation.ApprovedDate ?? DBNull.Value);
                    command.Parameters.AddWithValue("@purchaseOrder", (object?)variation.PurchaseOrder ?? DBNull.Value);
                    command.Parameters.AddWithValue("@jobNumber", (object?)variation.JobNumber ?? DBNull.Value);
                    command.Parameters.AddWithValue("@totalValue", variation.TotalValue);
                    command.Parameters.AddWithValue("@displayOrder", variation.DisplayOrder);
                    command.Parameters.AddWithValue("@createdBy", (object?)variation.CreatedBy ?? DBNull.Value);
                    command.Parameters.AddWithValue("@notes", (object?)variation.Notes ?? DBNull.Value);
                    command.Parameters.AddWithValue("@exclusions", (object?)variation.Exclusions ?? DBNull.Value);
                    command.ExecuteNonQuery();

                    variationId = variation.Id;

                    // Delete existing line items
                    string deleteLineItems = "DELETE FROM LineItems WHERE VariationId = @variationId";
                    using var deleteCommand = new SQLiteCommand(deleteLineItems, connection);
                    deleteCommand.Parameters.AddWithValue("@variationId", variationId);
                    deleteCommand.ExecuteNonQuery();
                }

                // Insert line items
                foreach (var lineItem in lineItems)
                {
                    string insertLineItem = @"INSERT INTO LineItems
                        (VariationId, ItemNumber, ItemDescription, ItemType, MaterialQty, MaterialCost,
                        MaterialTotal, HourlyQty, HourlyRate, LabourTotal, LineTotal,
                        RateName, CostCentre, OrigRateName, OrigHourlyRate)
                        VALUES (@variationId, @itemNumber, @description, @type, @matQty, @matCost,
                        @matTotal, @hourQty, @hourRate, @labourTotal, @lineTotal,
                        @rateName, @costCentre, @origRateName, @origHourlyRate)";

                    using var command = new SQLiteCommand(insertLineItem, connection);
                    command.Parameters.AddWithValue("@variationId", variationId);
                    command.Parameters.AddWithValue("@itemNumber", lineItem.ItemNumber);
                    command.Parameters.AddWithValue("@description", lineItem.ItemDescription);
                    command.Parameters.AddWithValue("@type", lineItem.ItemType);
                    command.Parameters.AddWithValue("@matQty", lineItem.MaterialQty);
                    command.Parameters.AddWithValue("@matCost", lineItem.MaterialCost);
                    command.Parameters.AddWithValue("@matTotal", lineItem.MaterialTotal);
                    command.Parameters.AddWithValue("@hourQty", lineItem.HourlyQty);
                    command.Parameters.AddWithValue("@hourRate", lineItem.HourlyRate);
                    command.Parameters.AddWithValue("@labourTotal", lineItem.LabourTotal);
                    command.Parameters.AddWithValue("@lineTotal", lineItem.LineTotal);
                    AddLineItemExtras(command, lineItem);
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
                return variationId;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public void ApproveVariation(int variationId, string approvedBy)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = @"UPDATE Variations SET
                IsApproved = 1, IsVoided = 0, ApprovedBy = @approvedBy, ApprovedDate = @approvedDate
                WHERE Id = @id";

            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@id", variationId);
            command.Parameters.AddWithValue("@approvedBy", approvedBy);
            command.Parameters.AddWithValue("@approvedDate", DateTime.Now.ToString("dd-MM-yyyy"));
            command.ExecuteNonQuery();
        }

        public void UnapproveVariation(int variationId)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = @"UPDATE Variations SET
                IsApproved = 0, IsVoided = 0, ApprovedBy = NULL, ApprovedDate = NULL, PurchaseOrder = NULL, JobNumber = NULL
                WHERE Id = @id";

            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@id", variationId);
            command.ExecuteNonQuery();
        }

        public void VoidVariation(int variationId, string voidReason)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = @"UPDATE Variations SET
                IsVoided = 1, IsApproved = 0, ApprovedBy = @voidReason, ApprovedDate = @voidDate, PurchaseOrder = NULL, JobNumber = NULL
                WHERE Id = @id";

            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@id", variationId);
            command.Parameters.AddWithValue("@voidReason", voidReason);
            command.Parameters.AddWithValue("@voidDate", DateTime.Now.ToString("dd-MM-yyyy"));
            command.ExecuteNonQuery();
        }

        public bool VariationNumberExists(string variationNumber, int? excludeId = null)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string query = excludeId.HasValue
                ? "SELECT COUNT(*) FROM Variations WHERE TRIM(VariationNumber) = TRIM(@number) COLLATE NOCASE AND Id != @excludeId"
                : "SELECT COUNT(*) FROM Variations WHERE TRIM(VariationNumber) = TRIM(@number) COLLATE NOCASE";

            using var command = new SQLiteCommand(query, connection);
            command.Parameters.AddWithValue("@number", variationNumber);
            if (excludeId.HasValue)
                command.Parameters.AddWithValue("@excludeId", excludeId.Value);

            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        public bool VariationNameExists(string variationName, int? excludeId = null)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string query = excludeId.HasValue
                ? "SELECT COUNT(*) FROM Variations WHERE VariationName = @name AND Id != @excludeId"
                : "SELECT COUNT(*) FROM Variations WHERE VariationName = @name";

            using var command = new SQLiteCommand(query, connection);
            command.Parameters.AddWithValue("@name", variationName);
            if (excludeId.HasValue)
                command.Parameters.AddWithValue("@excludeId", excludeId.Value);

            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        public string GetNextVariationNumber()
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            // Based on the highest valid "VAR#X" number seen (X a positive integer), not the
            // row count - otherwise a variation manually renamed to something like "VAR#5A"
            // (e.g. a duplicate of VAR#5) throws off the count and produces a number that
            // collides with or falls behind existing ones.
            string query = "SELECT VariationNumber FROM Variations";
            using var command = new SQLiteCommand(query, connection);
            using var reader = command.ExecuteReader();

            var pattern = new Regex(@"^VAR#(\d+)$", RegexOptions.IgnoreCase);
            int maxNumber = 0;

            while (reader.Read())
            {
                var match = pattern.Match(reader.GetString(0));
                if (match.Success && int.TryParse(match.Groups[1].Value, out int number))
                {
                    maxNumber = Math.Max(maxNumber, number);
                }
            }

            return $"VAR#{maxNumber + 1}";
        }

        public List<string> GetClientContacts()
        {
            var contacts = new List<string>();

            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string query = "SELECT ContactName FROM ClientContacts ORDER BY ContactName";
            using var command = new SQLiteCommand(query, connection);
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                contacts.Add(reader.GetString(0));
            }

            return contacts;
        }

        public List<HourlyRate> GetHourlyRates()
        {
            var rates = new List<HourlyRate>();

            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            return ReadRates(connection, "HourlyRates");
        }

        /// <summary>The rates this project was set up with (for "Revert to original").</summary>
        public List<HourlyRate> GetOriginalHourlyRates()
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            return ReadRates(connection, "OriginalHourlyRates");
        }

        private static List<HourlyRate> ReadRates(SQLiteConnection connection, string table)
        {
            var rates = new List<HourlyRate>();
            string query = $"SELECT Id, RateName, RateValue, SimproLaborTypeId, CostRate, Markup FROM {table} ORDER BY RateName";
            using var command = new SQLiteCommand(query, connection);
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                rates.Add(new HourlyRate
                {
                    Id = reader.GetInt32(0),
                    RateName = reader.GetString(1),
                    RateValue = reader.GetDecimal(2),
                    SimproLaborTypeId = reader.IsDBNull(3) ? null : reader.GetInt32(3),
                    CostRate = reader.IsDBNull(4) ? null : reader.GetDecimal(4),
                    Markup = reader.IsDBNull(5) ? null : reader.GetDecimal(5)
                });
            }

            return rates;
        }

        /// <summary>Replaces the project's current hourly rates (used for new variations).</summary>
        public void ReplaceHourlyRates(List<HourlyRate> rates, string source)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            using var transaction = connection.BeginTransaction();

            using (var delete = new SQLiteCommand("DELETE FROM HourlyRates", connection, transaction))
                delete.ExecuteNonQuery();

            foreach (var rate in rates)
            {
                if (string.IsNullOrWhiteSpace(rate.RateName)) continue;
                using var insert = new SQLiteCommand(@"INSERT OR REPLACE INTO HourlyRates (RateName, RateValue, SimproLaborTypeId, CostRate, Markup)
                    VALUES (@name, @value, @typeId, @cost, @markup)", connection, transaction);
                insert.Parameters.AddWithValue("@name", rate.RateName.Trim());
                insert.Parameters.AddWithValue("@value", rate.RateValue);
                insert.Parameters.AddWithValue("@typeId", (object?)rate.SimproLaborTypeId ?? DBNull.Value);
                insert.Parameters.AddWithValue("@cost", (object?)rate.CostRate ?? DBNull.Value);
                insert.Parameters.AddWithValue("@markup", (object?)rate.Markup ?? DBNull.Value);
                insert.ExecuteNonQuery();
            }

            using (var update = new SQLiteCommand("UPDATE Project SET RatesSource = @source", connection, transaction))
            {
                update.Parameters.AddWithValue("@source", source);
                update.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        public void RevertHourlyRatesToOriginal()
        {
            ReplaceHourlyRates(GetOriginalHourlyRates(), "Original (project setup)");
        }

        public string GetRatesSource()
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            using var command = new SQLiteCommand("SELECT RatesSource FROM Project LIMIT 1", connection);
            var value = command.ExecuteScalar();
            return value == null || value is DBNull ? "Original (project setup)" : value.ToString()!;
        }

        // ---------- Simpro cost centres ----------

        /// <summary>Cached names of Simpro's setup cost centres (for the editor's Cost Centre column).</summary>
        public List<string> GetCachedCostCentres()
        {
            var names = new List<string>();
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            using var command = new SQLiteCommand("SELECT Name FROM SimproCostCentreList ORDER BY Name", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
            return names;
        }

        public void SaveCachedCostCentres(List<(int Id, string Name)> costCentres)
        {
            if (costCentres.Count == 0) return;
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            using var transaction = connection.BeginTransaction();
            using (var delete = new SQLiteCommand("DELETE FROM SimproCostCentreList", connection, transaction))
                delete.ExecuteNonQuery();
            foreach (var cc in costCentres)
            {
                using var insert = new SQLiteCommand("INSERT OR REPLACE INTO SimproCostCentreList (Id, Name) VALUES (@id, @name)", connection, transaction);
                insert.Parameters.AddWithValue("@id", cc.Id);
                insert.Parameters.AddWithValue("@name", cc.Name);
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        /// <summary>Simpro cost centre IDs already created for this variation, keyed by cost centre name.</summary>
        public Dictionary<string, int> GetSimproCostCenters(int variationId)
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            using var command = new SQLiteCommand("SELECT CostCentreName, SimproCostCenterId FROM SimproCostCenters WHERE VariationId = @id", connection);
            command.Parameters.AddWithValue("@id", variationId);
            using var reader = command.ExecuteReader();
            while (reader.Read()) map[reader.GetString(0)] = reader.GetInt32(1);
            return map;
        }

        public void SetSimproCostCenter(int variationId, string costCentreName, int? simproCostCenterId)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            using (var delete = new SQLiteCommand("DELETE FROM SimproCostCenters WHERE VariationId = @id AND CostCentreName = @name COLLATE NOCASE", connection))
            {
                delete.Parameters.AddWithValue("@id", variationId);
                delete.Parameters.AddWithValue("@name", costCentreName);
                delete.ExecuteNonQuery();
            }
            if (simproCostCenterId.HasValue)
            {
                using var insert = new SQLiteCommand("INSERT INTO SimproCostCenters (VariationId, CostCentreName, SimproCostCenterId) VALUES (@id, @name, @ccId)", connection);
                insert.Parameters.AddWithValue("@id", variationId);
                insert.Parameters.AddWithValue("@name", costCentreName);
                insert.Parameters.AddWithValue("@ccId", simproCostCenterId.Value);
                insert.ExecuteNonQuery();
            }
        }

        public void ClearSimproCostCenters(int variationId)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();
            using var delete = new SQLiteCommand("DELETE FROM SimproCostCenters WHERE VariationId = @id", connection);
            delete.Parameters.AddWithValue("@id", variationId);
            delete.ExecuteNonQuery();
        }

        private static void AddLineItemExtras(SQLiteCommand command, LineItem lineItem)
        {
            command.Parameters.AddWithValue("@rateName", string.IsNullOrWhiteSpace(lineItem.RateName) ? DBNull.Value : lineItem.RateName);
            command.Parameters.AddWithValue("@costCentre", string.IsNullOrWhiteSpace(lineItem.CostCentre) ? DBNull.Value : lineItem.CostCentre);
            command.Parameters.AddWithValue("@origRateName", string.IsNullOrWhiteSpace(lineItem.OrigRateName) ? DBNull.Value : lineItem.OrigRateName);
            command.Parameters.AddWithValue("@origHourlyRate", (object?)lineItem.OrigHourlyRate ?? DBNull.Value);
        }

        public void DeleteVariation(int variationId)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            using var transaction = connection.BeginTransaction();

            try
            {
                // Delete line items first
                string deleteLineItems = "DELETE FROM LineItems WHERE VariationId = @variationId";
                using (var command = new SQLiteCommand(deleteLineItems, connection))
                {
                    command.Parameters.AddWithValue("@variationId", variationId);
                    command.ExecuteNonQuery();
                }

                // Delete variation
                string deleteVariation = "DELETE FROM Variations WHERE Id = @id";
                using (var command = new SQLiteCommand(deleteVariation, connection))
                {
                    command.Parameters.AddWithValue("@id", variationId);
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public int DuplicateVariation(int variationId)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            using var transaction = connection.BeginTransaction();

            try
            {
                // Get original variation
                var original = GetVariation(variationId);
                if (original == null)
                    throw new Exception("Variation not found");

                // Generate new variation number
                string newVariationNumber = original.VariationNumber + "_1";
                int suffix = 1;
                while (VariationNumberExists(newVariationNumber))
                {
                    suffix++;
                    newVariationNumber = original.VariationNumber + "_" + suffix;
                }

                // Insert duplicate variation. CreatedBy is left blank since whoever
                // duplicates it may not be the original creator - they'll be prompted
                // for their own name when saving. Notes/Exclusions carry over with the content.
                string insertVariation = @"INSERT INTO Variations
                    (VariationNumber, VariationName, VariationDate, ClientContact, IsApproved, IsVoided, ApprovedBy, ApprovedDate, PurchaseOrder, JobNumber, TotalValue, DisplayOrder, CreatedBy, Notes, Exclusions)
                    VALUES (@number, @name, @date, @contact, 0, 0, NULL, NULL, NULL, NULL, @totalValue, @displayOrder, NULL, @notes, @exclusions)";

                using var command = new SQLiteCommand(insertVariation, connection);
                command.Parameters.AddWithValue("@number", newVariationNumber);
                command.Parameters.AddWithValue("@name", original.VariationName);
                command.Parameters.AddWithValue("@date", DateTime.Now.ToString("dd-MM-yyyy"));
                command.Parameters.AddWithValue("@contact", (object?)original.ClientContact ?? DBNull.Value);
                command.Parameters.AddWithValue("@totalValue", original.TotalValue);
                command.Parameters.AddWithValue("@displayOrder", original.DisplayOrder + 1);
                command.Parameters.AddWithValue("@notes", (object?)original.Notes ?? DBNull.Value);
                command.Parameters.AddWithValue("@exclusions", (object?)original.Exclusions ?? DBNull.Value);
                command.ExecuteNonQuery();

                int newVariationId = (int)connection.LastInsertRowId;

                // Copy line items
                var lineItems = GetLineItems(variationId);
                foreach (var lineItem in lineItems)
                {
                    string insertLineItem = @"INSERT INTO LineItems
                        (VariationId, ItemNumber, ItemDescription, ItemType, MaterialQty, MaterialCost,
                        MaterialTotal, HourlyQty, HourlyRate, LabourTotal, LineTotal,
                        RateName, CostCentre, OrigRateName, OrigHourlyRate)
                        VALUES (@variationId, @itemNumber, @description, @type, @matQty, @matCost,
                        @matTotal, @hourQty, @hourRate, @labourTotal, @lineTotal,
                        @rateName, @costCentre, @origRateName, @origHourlyRate)";

                    using var lineCommand = new SQLiteCommand(insertLineItem, connection);
                    lineCommand.Parameters.AddWithValue("@variationId", newVariationId);
                    lineCommand.Parameters.AddWithValue("@itemNumber", lineItem.ItemNumber);
                    lineCommand.Parameters.AddWithValue("@description", lineItem.ItemDescription);
                    lineCommand.Parameters.AddWithValue("@type", lineItem.ItemType);
                    lineCommand.Parameters.AddWithValue("@matQty", lineItem.MaterialQty);
                    lineCommand.Parameters.AddWithValue("@matCost", lineItem.MaterialCost);
                    lineCommand.Parameters.AddWithValue("@matTotal", lineItem.MaterialTotal);
                    lineCommand.Parameters.AddWithValue("@hourQty", lineItem.HourlyQty);
                    lineCommand.Parameters.AddWithValue("@hourRate", lineItem.HourlyRate);
                    lineCommand.Parameters.AddWithValue("@labourTotal", lineItem.LabourTotal);
                    lineCommand.Parameters.AddWithValue("@lineTotal", lineItem.LineTotal);
                    AddLineItemExtras(lineCommand, lineItem);
                    lineCommand.ExecuteNonQuery();
                }

                transaction.Commit();
                return newVariationId;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public void UpdateDisplayOrder(int variationId, int newDisplayOrder)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = "UPDATE Variations SET DisplayOrder = @displayOrder WHERE Id = @id";
            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@displayOrder", newDisplayOrder);
            command.Parameters.AddWithValue("@id", variationId);
            command.ExecuteNonQuery();
        }

        public void UpdatePurchaseOrder(int variationId, string? purchaseOrder)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = "UPDATE Variations SET PurchaseOrder = @purchaseOrder WHERE Id = @id";
            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@purchaseOrder", (object?)purchaseOrder ?? DBNull.Value);
            command.Parameters.AddWithValue("@id", variationId);
            command.ExecuteNonQuery();
        }

        public void UpdateJobNumber(int variationId, string? jobNumber)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = "UPDATE Variations SET JobNumber = @jobNumber WHERE Id = @id";
            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@jobNumber", (object?)jobNumber ?? DBNull.Value);
            command.Parameters.AddWithValue("@id", variationId);
            command.ExecuteNonQuery();
        }

        public void UpdateApprovedBy(int variationId, string approvedBy)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = "UPDATE Variations SET ApprovedBy = @approvedBy WHERE Id = @id";
            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@approvedBy", approvedBy);
            command.Parameters.AddWithValue("@id", variationId);
            command.ExecuteNonQuery();
        }
    
        public void UpdateSimproJobNumber(string? simproJobNumber)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = "UPDATE Project SET SimproJobNumber = @jobNumber";
            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@jobNumber", string.IsNullOrWhiteSpace(simproJobNumber) ? DBNull.Value : simproJobNumber.Trim());
            command.ExecuteNonQuery();
        }

        public void SaveSimproLink(int variationId, int? jobId, int? sectionId, int? costCenterId, string? syncedAt)
        {
            using var connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
            connection.Open();

            string update = @"UPDATE Variations SET SimproJobId = @jobId, SimproSectionId = @sectionId,
                SimproCostCenterId = @costCenterId, SimproSyncedAt = @syncedAt WHERE Id = @id";
            using var command = new SQLiteCommand(update, connection);
            command.Parameters.AddWithValue("@jobId", (object?)jobId ?? DBNull.Value);
            command.Parameters.AddWithValue("@sectionId", (object?)sectionId ?? DBNull.Value);
            command.Parameters.AddWithValue("@costCenterId", (object?)costCenterId ?? DBNull.Value);
            command.Parameters.AddWithValue("@syncedAt", (object?)syncedAt ?? DBNull.Value);
            command.Parameters.AddWithValue("@id", variationId);
            command.ExecuteNonQuery();
        }
    }

}
