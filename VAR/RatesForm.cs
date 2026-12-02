using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VAR
{
    /// <summary>
    /// Project hourly rates: view them, sync them from Simpro's labour rates, or revert to the
    /// rates the project was set up with. Only affects NEW variations - existing variations keep
    /// their rates until "Sync Rates" is used inside that variation.
    /// </summary>
    public class RatesForm : Form
    {
        private readonly DatabaseHelper _db;
        private readonly Func<SimproSettings?> _getSettings;
        private DataGridView dgvRates = null!;
        private Label lblSource = null!;
        private Button btnSync = null!;
        private Button btnRevert = null!;

        private const string ExistingVariationsNote =
            "Variations that already exist will NOT change. To update one of those, open it and click " +
            "Sync Rates (it can be reverted from there with Revert Rates).";

        public RatesForm(DatabaseHelper db, Func<SimproSettings?> getSettings)
        {
            _db = db;
            _getSettings = getSettings;
            BuildUi();
            LoadRates();
        }

        private void BuildUi()
        {
            Text = "Project Hourly Rates";
            Size = new Size(720, 560);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            BackColor = Color.FromArgb(240, 240, 245);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            lblSource = new Label
            {
                Location = new Point(15, 12),
                Size = new Size(670, 20),
                Font = new Font("Arial", 10, FontStyle.Bold)
            };

            var lblInfo = new Label
            {
                Location = new Point(15, 35),
                Size = new Size(670, 36),
                Font = new Font("Arial", 9),
                ForeColor = Color.FromArgb(90, 90, 90),
                Text = "These rates are used for new variations. " + ExistingVariationsNote
            };

            dgvRates = new DataGridView
            {
                Location = new Point(15, 75),
                Size = new Size(675, 380),
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            dgvRates.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Rate", FillWeight = 220 });
            dgvRates.Columns.Add(new DataGridViewTextBoxColumn { Name = "Sell", HeaderText = "Sell $/hr", FillWeight = 90 });
            dgvRates.Columns.Add(new DataGridViewTextBoxColumn { Name = "Cost", HeaderText = "Simpro Cost $/hr", FillWeight = 100 });
            dgvRates.Columns.Add(new DataGridViewTextBoxColumn { Name = "Markup", HeaderText = "Markup %", FillWeight = 80 });

            btnSync = MakeButton("Sync from Simpro", Color.FromArgb(0, 120, 212), 15);
            btnSync.Click += async (s, e) => await SyncFromSimproAsync();

            btnRevert = MakeButton("Revert to Original", Color.FromArgb(205, 133, 63), 185);
            btnRevert.Click += (s, e) => RevertToOriginal();

            var btnClose = MakeButton("Close", Color.FromArgb(128, 128, 128), 545);
            btnClose.Click += (s, e) => Close();

            Controls.AddRange(new Control[] { lblSource, lblInfo, dgvRates, btnSync, btnRevert, btnClose });
        }

        private Button MakeButton(string text, Color color, int left)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(left, 465),
                Size = new Size(160, 35),
                BackColor = color,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 9, FontStyle.Bold),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private void LoadRates()
        {
            lblSource.Text = $"Current rates: {_db.GetRatesSource()}";
            dgvRates.Rows.Clear();
            foreach (var r in _db.GetHourlyRates())
            {
                dgvRates.Rows.Add(
                    r.RateName,
                    r.RateValue.ToString("C2"),
                    r.CostRate.HasValue ? r.CostRate.Value.ToString("C2") : "",
                    r.Markup.HasValue ? r.Markup.Value.ToString("0.##") : "");
            }
        }

        private async Task SyncFromSimproAsync()
        {
            var settings = _getSettings();
            if (settings == null) return;

            var answer = MessageBox.Show(
                "Replace this project's hourly rates with the current labour rates from Simpro?\n\n" +
                "New variations will use the Simpro rates.\n\n" + ExistingVariationsNote +
                "\n\nYou can go back to the original project rates any time with Revert to Original.",
                "Sync Rates from Simpro", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (answer != DialogResult.OK) return;

            Cursor = Cursors.WaitCursor;
            btnSync.Enabled = false;
            try
            {
                var sync = new SimproSync(_db, settings);
                var rates = await sync.FetchSimproRatesAsync();
                if (rates.Count == 0)
                {
                    MessageBox.Show("Simpro didn't return any labour rates, so nothing was changed.", "Simpro",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                _db.ReplaceHourlyRates(rates, $"Simpro (synced {DateTime.Now:dd-MM-yyyy})");
                try { await sync.RefreshCostCentreCacheAsync(); } catch (SimproException) { }
                LoadRates();
                MessageBox.Show($"{rates.Count} rates synced from Simpro.\n\n{ExistingVariationsNote}", "Simpro",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (SimproException ex)
            {
                MessageBox.Show(ex.Message, "Simpro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't sync rates:\n{ex.Message}", "Simpro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
                btnSync.Enabled = true;
            }
        }

        private void RevertToOriginal()
        {
            var originals = _db.GetOriginalHourlyRates();
            if (originals.Count == 0)
            {
                MessageBox.Show("No original rates are stored for this project.", "Revert Rates",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string list = string.Join("\n", originals.Take(12).Select(r => $"  {r.RateName}: {r.RateValue:C2}"));
            if (originals.Count > 12) list += "\n  ...";
            var answer = MessageBox.Show(
                $"Revert to the rates this project was set up with?\n\n{list}\n\n{ExistingVariationsNote}",
                "Revert Rates", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK) return;

            _db.RevertHourlyRatesToOriginal();
            LoadRates();
        }
    }
}
