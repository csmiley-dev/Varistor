using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Text.Json;

namespace PDC
{
    public class ClientConfig
    {
        public string Name { get; set; } = "";
        public List<string> Contacts { get; set; } = new();
    }

    public class HourlyRateConfig
    {
        public string Name { get; set; } = "";
        public double Value { get; set; }
    }

    public class DatabaseHelper
    {
        private static readonly JsonSerializerOptions ConfigJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public static void CreateClientsDatabase(string dbPath)
        {
            if (!File.Exists(dbPath))
            {
                SQLiteConnection.CreateFile(dbPath);
            }

            using var connection = new SQLiteConnection($"Data Source={dbPath};Version=3;");
            connection.Open();

            string createClientsTable = @"
                CREATE TABLE IF NOT EXISTS Clients (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ClientName TEXT NOT NULL UNIQUE
                );";

            string createContactsTable = @"
                CREATE TABLE IF NOT EXISTS ClientContacts (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ClientName TEXT NOT NULL,
                    ContactName TEXT NOT NULL,
                    FOREIGN KEY(ClientName) REFERENCES Clients(ClientName)
                );";

            using (var command = new SQLiteCommand(createClientsTable, connection))
            {
                command.ExecuteNonQuery();
            }

            using (var command = new SQLiteCommand(createContactsTable, connection))
            {
                command.ExecuteNonQuery();
            }

            // Add any clients/contacts from clients.json that aren't in the database yet.
            // Never removes or overwrites existing rows, so it's safe to run on every launch.
            string configPath = Path.Combine(Path.GetDirectoryName(dbPath) ?? "", "clients.json");
            SyncClientsFromConfig(connection, configPath);
        }

        private static void SyncClientsFromConfig(SQLiteConnection connection, string configPath)
        {
            if (!File.Exists(configPath))
                return;

            List<ClientConfig>? clients;
            try
            {
                string json = File.ReadAllText(configPath);
                clients = JsonSerializer.Deserialize<List<ClientConfig>>(json, ConfigJsonOptions);
            }
            catch
            {
                // Malformed JSON shouldn't block the app from starting with whatever is already in the database.
                return;
            }

            if (clients == null)
                return;

            foreach (var client in clients)
            {
                if (string.IsNullOrWhiteSpace(client.Name))
                    continue;

                string insertClient = "INSERT OR IGNORE INTO Clients (ClientName) VALUES (@clientName)";
                using (var command = new SQLiteCommand(insertClient, connection))
                {
                    command.Parameters.AddWithValue("@clientName", client.Name);
                    command.ExecuteNonQuery();
                }

                foreach (var contact in client.Contacts)
                {
                    if (string.IsNullOrWhiteSpace(contact))
                        continue;

                    string checkExists = "SELECT COUNT(*) FROM ClientContacts WHERE ClientName = @clientName AND ContactName = @contactName";
                    using var checkCommand = new SQLiteCommand(checkExists, connection);
                    checkCommand.Parameters.AddWithValue("@clientName", client.Name);
                    checkCommand.Parameters.AddWithValue("@contactName", contact);
                    bool exists = Convert.ToInt32(checkCommand.ExecuteScalar()) > 0;

                    if (!exists)
                    {
                        string insertContact = "INSERT INTO ClientContacts (ClientName, ContactName) VALUES (@clientName, @contactName)";
                        using var insertCommand = new SQLiteCommand(insertContact, connection);
                        insertCommand.Parameters.AddWithValue("@clientName", client.Name);
                        insertCommand.Parameters.AddWithValue("@contactName", contact);
                        insertCommand.ExecuteNonQuery();
                    }
                }
            }
        }

        public static List<string> GetClients(string dbPath)
        {
            var clients = new List<string>();

            if (!File.Exists(dbPath))
                return clients;

            using var connection = new SQLiteConnection($"Data Source={dbPath};Version=3;");
            connection.Open();

            string query = "SELECT ClientName FROM Clients ORDER BY ClientName";
            using var command = new SQLiteCommand(query, connection);
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                clients.Add(reader.GetString(0));
            }

            return clients;
        }

        public static List<string> GetClientContacts(string dbPath, string clientName)
        {
            var contacts = new List<string>();

            if (!File.Exists(dbPath))
                return contacts;

            using var connection = new SQLiteConnection($"Data Source={dbPath};Version=3;");
            connection.Open();

            string query = "SELECT ContactName FROM ClientContacts WHERE ClientName = @clientName ORDER BY ContactName";
            using var command = new SQLiteCommand(query, connection);
            command.Parameters.AddWithValue("@clientName", clientName);
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                contacts.Add(reader.GetString(0));
            }

            return contacts;
        }

        /// <summary>
        /// Creates a project's project.db. Hourly rates come from Simpro's labour rates when
        /// <paramref name="simproRates"/> is given, otherwise from hourly-rates.json.
        /// </summary>
        public static void CreateProjectDatabase(string dbPath, string projectName, string projectNumber, string clientName, string configFolder,
            List<VAR.SimproLaborRate>? simproRates = null, List<(int Id, string Name)>? simproCostCentres = null)
        {
            if (File.Exists(dbPath))
                File.Delete(dbPath);

            SQLiteConnection.CreateFile(dbPath);

            using var connection = new SQLiteConnection($"Data Source={dbPath};Version=3;");
            connection.Open();

            string createProjectTable = @"
                CREATE TABLE IF NOT EXISTS Project (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ProjectName TEXT NOT NULL,
                    ProjectNumber TEXT NOT NULL,
                    ClientName TEXT NOT NULL,
                    SimproJobNumber TEXT,
                    RatesSource TEXT
                );";

            string createVariationsTable = @"
                CREATE TABLE IF NOT EXISTS Variations (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    VariationNumber TEXT NOT NULL UNIQUE,
                    VariationName TEXT NOT NULL,
                    VariationDate TEXT NOT NULL,
                    ClientContact TEXT,
                    IsApproved INTEGER DEFAULT 0,
                    IsVoided INTEGER DEFAULT 0,
                    ApprovedBy TEXT,
                    ApprovedDate TEXT,
                    PurchaseOrder TEXT,
                    JobNumber TEXT,
                    TotalValue REAL DEFAULT 0,
                    DisplayOrder INTEGER DEFAULT 0
                );";

            string createLineItemsTable = @"
                CREATE TABLE IF NOT EXISTS LineItems (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    VariationId INTEGER NOT NULL,
                    ItemNumber INTEGER NOT NULL,
                    ItemDescription TEXT,
                    ItemType TEXT NOT NULL,
                    MaterialQty REAL,
                    MaterialCost REAL,
                    MaterialTotal REAL,
                    HourlyQty REAL,
                    HourlyRate REAL,
                    LabourTotal REAL,
                    LineTotal REAL,
                    RateName TEXT,
                    CostCentre TEXT,
                    OrigRateName TEXT,
                    OrigHourlyRate REAL,
                    FOREIGN KEY(VariationId) REFERENCES Variations(Id)
                );";

            string createHourlyRatesTable = @"
                CREATE TABLE IF NOT EXISTS HourlyRates (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    RateName TEXT NOT NULL UNIQUE,
                    RateValue REAL NOT NULL,
                    SimproLaborTypeId INTEGER,
                    CostRate REAL,
                    Markup REAL
                );
                CREATE TABLE IF NOT EXISTS OriginalHourlyRates (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    RateName TEXT NOT NULL UNIQUE,
                    RateValue REAL NOT NULL,
                    SimproLaborTypeId INTEGER,
                    CostRate REAL,
                    Markup REAL
                );
                CREATE TABLE IF NOT EXISTS SimproCostCentreList (
                    Id INTEGER PRIMARY KEY,
                    Name TEXT NOT NULL
                );";

            using (var command = new SQLiteCommand(createProjectTable, connection))
            {
                command.ExecuteNonQuery();
            }

            using (var command = new SQLiteCommand(createVariationsTable, connection))
            {
                command.ExecuteNonQuery();
            }

            using (var command = new SQLiteCommand(createLineItemsTable, connection))
            {
                command.ExecuteNonQuery();
            }

            using (var command = new SQLiteCommand(createHourlyRatesTable, connection))
            {
                command.ExecuteNonQuery();
            }

            // Insert project info
            bool fromSimpro = simproRates != null && simproRates.Count > 0;
            string ratesSource = fromSimpro
                ? $"Simpro (at project setup {DateTime.Now:dd-MM-yyyy})"
                : "hourly-rates.json (at project setup)";

            string insertProject = "INSERT INTO Project (ProjectName, ProjectNumber, ClientName, RatesSource) VALUES (@name, @number, @client, @source)";
            using (var command = new SQLiteCommand(insertProject, connection))
            {
                command.Parameters.AddWithValue("@name", projectName);
                command.Parameters.AddWithValue("@number", projectNumber);
                command.Parameters.AddWithValue("@client", clientName);
                command.Parameters.AddWithValue("@source", ratesSource);
                command.ExecuteNonQuery();
            }

            // Seed this project's hourly rates: Simpro's current labour rates if we have them,
            // otherwise hourly-rates.json. Also kept as the "original" rates for Revert in Varistor.
            if (fromSimpro)
            {
                foreach (var table in new[] { "HourlyRates", "OriginalHourlyRates" })
                {
                    foreach (var rate in simproRates!)
                    {
                        string insertRate = $@"INSERT OR REPLACE INTO {table} (RateName, RateValue, SimproLaborTypeId, CostRate, Markup)
                            VALUES (@name, @value, @typeId, @cost, @markup)";
                        using var command = new SQLiteCommand(insertRate, connection);
                        command.Parameters.AddWithValue("@name", rate.Name);
                        command.Parameters.AddWithValue("@value", rate.SellRate);
                        command.Parameters.AddWithValue("@typeId", rate.Id);
                        command.Parameters.AddWithValue("@cost", rate.CostRate);
                        command.Parameters.AddWithValue("@markup", rate.Markup);
                        command.ExecuteNonQuery();
                    }
                }
            }
            else
            {
                SeedHourlyRates(connection, configFolder);
                using var copy = new SQLiteCommand(
                    "INSERT INTO OriginalHourlyRates (RateName, RateValue) SELECT RateName, RateValue FROM HourlyRates", connection);
                copy.ExecuteNonQuery();
            }

            // Cache Simpro's cost centres for Varistor's Cost Centre column
            if (simproCostCentres != null)
            {
                foreach (var cc in simproCostCentres)
                {
                    using var command = new SQLiteCommand("INSERT OR REPLACE INTO SimproCostCentreList (Id, Name) VALUES (@id, @name)", connection);
                    command.Parameters.AddWithValue("@id", cc.Id);
                    command.Parameters.AddWithValue("@name", cc.Name);
                    command.ExecuteNonQuery();
                }
            }
        }

        private static void SeedHourlyRates(SQLiteConnection connection, string configFolder)
        {
            List<HourlyRateConfig>? rates = null;
            string configPath = Path.Combine(configFolder ?? "", "hourly-rates.json");

            if (File.Exists(configPath))
            {
                try
                {
                    string json = File.ReadAllText(configPath);
                    rates = JsonSerializer.Deserialize<List<HourlyRateConfig>>(json, ConfigJsonOptions);
                }
                catch
                {
                    rates = null;
                }
            }

            // Fall back to built-in defaults if hourly-rates.json is missing or invalid,
            // so a new project always gets usable rate options.
            rates ??= new List<HourlyRateConfig>
            {
                new() { Name = "Standard", Value = 100.0 },
                new() { Name = "Senior", Value = 150.0 },
                new() { Name = "Specialist", Value = 200.0 }
            };

            foreach (var rate in rates)
            {
                if (string.IsNullOrWhiteSpace(rate.Name))
                    continue;

                string insertRate = "INSERT INTO HourlyRates (RateName, RateValue) VALUES (@name, @value)";
                using var command = new SQLiteCommand(insertRate, connection);
                command.Parameters.AddWithValue("@name", rate.Name);
                command.Parameters.AddWithValue("@value", rate.Value);
                command.ExecuteNonQuery();
            }
        }
    }
}
