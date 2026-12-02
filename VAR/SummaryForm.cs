using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VAR
{
    public class SummaryForm : Form
    {
        private DatabaseHelper _dbHelper;
        private ProjectInfo _projectInfo;
        private bool _isLoadingData = false;

        private Label lblProjectInfo;
        private Label lblDate;
        private Label lblVersion;
        private DataGridView dgvVariations;
        private GroupBox grpAllVariations;
        private GroupBox grpApprovedVariations;
        private GroupBox grpVoidedVariations;
        private Label lblTotalAdditions;
        private Label lblTotalCredits;
        private Label lblNetValue;
        private Label lblApprovedAdditions;
        private Label lblApprovedCredits;
        private Label lblApprovedNetValue;
        private Label lblVoidedAdditions;
        private Label lblVoidedCredits;
        private Label lblVoidedNetValue;
        private Button btnNewVariation;
        private Button btnEditVariation;
        private Button btnDeleteVariation;
        private Button btnDuplicateVariation;
        private Button btnMoveUp;
        private Button btnMoveDown;
        private Button btnPrintSummary;
        private Button btnSendToSimpro;
        private Button btnSimproJob;
        private Button btnRates;
        private SimproSettings? _simproSettings;
        private string? _simproSettingsError;
        private int _selectedRowIndex = -1;

        // Buttons row + the three summary boxes are pinned to the bottom of the window; the
        // grid fills whatever vertical space is left above them (with a floor so it never
        // collapses to nothing - the grid's own scrollbar takes over past that point).
        private const int ButtonRowHeight = 35;
        private const int SummaryBoxHeight = 150;
        private const int GapGridToButtons = 10;
        private const int GapButtonsToSummary = 15;
        private const int GapAllToApprovedVoided = 10;
        private const int BottomMargin = 20;
        private const int MinGridHeight = 150;

        public SummaryForm()
        {
            // Use current working directory so shortcuts work correctly
            string dbPath = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "project.db");
            _dbHelper = new DatabaseHelper(dbPath);
            _projectInfo = _dbHelper.GetProjectInfo();

            InitializeComponent();
            LoadData();
        }

        private void InitializeComponent()
        {
            this.Text = "Varistor - Variations Manager";
            this.Size = new Size(1920, 1080);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.WindowState = FormWindowState.Maximized;
            this.BackColor = Color.FromArgb(240, 240, 245);

            // WinForms doesn't pick up ApplicationIcon for the running window/taskbar icon
            // on its own (only for the exe's file/Explorer icon) - it must be set explicitly.
            try
            {
                this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { /* fall back to the default WinForms icon if extraction fails */ }
            this.Shown += SummaryForm_Shown;
            this.Resize += SummaryForm_Resize;

            // Project Info
            lblProjectInfo = new Label
            {
                Location = new Point(20, 20),
                Size = new Size(800, 25),
                Font = new Font("Arial", 12, FontStyle.Bold),
                Text = ProjectLabelText(),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };

            lblDate = new Label
            {
                Location = new Point(850, 20),
                Size = new Size(300, 25),
                Font = new Font("Arial", 10),
                Text = $"Date: {DateTime.Now:dd-MM-yyyy}",
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            lblVersion = new Label
            {
                Location = new Point(850, 48),
                Size = new Size(300, 20),
                Font = new Font("Arial", 8),
                ForeColor = Color.Gray,
                Text = GetVersionText(),
                TextAlign = ContentAlignment.MiddleRight,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            // DataGridView for variations
            dgvVariations = new DataGridView
            {
                Location = new Point(20, 70),
                Size = new Size(this.ClientSize.Width - 40, 350),
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                ReadOnly = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                EditMode = DataGridViewEditMode.EditOnEnter,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                RowHeadersVisible = false,
                BorderStyle = BorderStyle.FixedSingle,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = Color.FromArgb(225, 225, 230),
                EnableHeadersVisualStyles = false,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
                ColumnHeadersHeight = 34,
                RowTemplate = { Height = 28 }
            };
            dgvVariations.DefaultCellStyle.SelectionBackColor = dgvVariations.DefaultCellStyle.BackColor;
            dgvVariations.DefaultCellStyle.SelectionForeColor = dgvVariations.DefaultCellStyle.ForeColor;
            dgvVariations.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(68, 88, 120);
            dgvVariations.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            dgvVariations.ColumnHeadersDefaultCellStyle.Font = new Font("Arial", 9, FontStyle.Bold);
            dgvVariations.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            dgvVariations.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 0, 0);
            dgvVariations.CellContentClick += DgvVariations_CellContentClick;
            dgvVariations.CellClick += DgvVariations_CellClick;
            dgvVariations.CellValueChanged += DgvVariations_CellValueChanged;
            dgvVariations.CurrentCellDirtyStateChanged += DgvVariations_CurrentCellDirtyStateChanged;
            dgvVariations.CellDoubleClick += DgvVariations_CellDoubleClick;
            dgvVariations.CellEndEdit += DgvVariations_CellEndEdit;
            dgvVariations.RowPrePaint += DgvVariations_RowPrePaint;
            dgvVariations.RowPostPaint += DgvVariations_RowPostPaint;
            dgvVariations.EditingControlShowing += DgvVariations_EditingControlShowing;

            // Buttons
            btnNewVariation = new Button
            {
                Location = new Point(20, 420),
                Size = new Size(150, 35),
                Text = "New Variation",
                BackColor = Color.FromArgb(60, 179, 113),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnNewVariation.FlatAppearance.BorderSize = 0;
            btnNewVariation.Click += BtnNewVariation_Click;

            btnEditVariation = new Button
            {
                Location = new Point(180, 420),
                Size = new Size(150, 35),
                Text = "Edit Variation",
                BackColor = Color.FromArgb(255, 193, 7),
                ForeColor = Color.Black,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnEditVariation.FlatAppearance.BorderSize = 0;
            btnEditVariation.Click += BtnEditVariation_Click;

            btnDeleteVariation = new Button
            {
                Location = new Point(340, 420),
                Size = new Size(150, 35),
                Text = "Delete Variation",
                BackColor = Color.FromArgb(178, 34, 34),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnDeleteVariation.FlatAppearance.BorderSize = 0;
            btnDeleteVariation.Click += BtnDeleteVariation_Click;

            btnDuplicateVariation = new Button
            {
                Location = new Point(500, 420),
                Size = new Size(150, 35),
                Text = "Duplicate Variation",
                BackColor = Color.FromArgb(100, 149, 237),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnDuplicateVariation.FlatAppearance.BorderSize = 0;
            btnDuplicateVariation.Click += BtnDuplicateVariation_Click;

            btnMoveUp = new Button
            {
                Location = new Point(660, 420),
                Size = new Size(100, 35),
                Text = "Move Up",
                BackColor = Color.FromArgb(100, 149, 237),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnMoveUp.FlatAppearance.BorderSize = 0;
            btnMoveUp.Click += BtnMoveUp_Click;

            btnMoveDown = new Button
            {
                Location = new Point(770, 420),
                Size = new Size(100, 35),
                Text = "Move Down",
                BackColor = Color.FromArgb(100, 149, 237),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnMoveDown.FlatAppearance.BorderSize = 0;
            btnMoveDown.Click += BtnMoveDown_Click;

            btnPrintSummary = new Button
            {
                Location = new Point(880, 420),
                Size = new Size(150, 35),
                Text = "📄 Print Summary",
                BackColor = Color.FromArgb(70, 130, 180),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnPrintSummary.FlatAppearance.BorderSize = 0;
            btnPrintSummary.Click += BtnPrintSummary_Click;

            btnSendToSimpro = new Button
            {
                Location = new Point(1040, 420),
                Size = new Size(160, 35),
                Text = "Send to Simpro",
                BackColor = Color.FromArgb(0, 120, 212),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 10, FontStyle.Bold),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnSendToSimpro.FlatAppearance.BorderSize = 0;
            btnSendToSimpro.Click += BtnSendToSimpro_Click;

            btnSimproJob = new Button
            {
                Location = new Point(1210, 420),
                Size = new Size(170, 35),
                Text = SimproJobButtonText(),
                BackColor = Color.FromArgb(225, 230, 240),
                ForeColor = Color.Black,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 9),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnSimproJob.FlatAppearance.BorderSize = 0;
            btnSimproJob.Click += BtnSimproJob_Click;

            btnRates = new Button
            {
                Location = new Point(1390, 420),
                Size = new Size(140, 35),
                Text = "Hourly Rates",
                BackColor = Color.FromArgb(225, 230, 240),
                ForeColor = Color.Black,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Arial", 9),
                Anchor = AnchorStyles.Top | AnchorStyles.Left
            };
            btnRates.FlatAppearance.BorderSize = 0;
            btnRates.Click += (s, e) =>
            {
                using var ratesForm = new RatesForm(_dbHelper, () => GetSimproSettings(showMessage: true));
                ratesForm.ShowDialog(this);
            };

            // Summary boxes
            grpAllVariations = new GroupBox
            {
                Location = new Point(20, 470),
                Size = new Size(this.ClientSize.Width - 40, 150),
                Text = "All Variations Summary",
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            lblTotalAdditions = new Label
            {
                Location = new Point(20, 30),
                Size = new Size(500, 25),
                Font = new Font("Arial", 10)
            };

            lblTotalCredits = new Label
            {
                Location = new Point(20, 60),
                Size = new Size(500, 25),
                Font = new Font("Arial", 10)
            };

            lblNetValue = new Label
            {
                Location = new Point(20, 90),
                Size = new Size(500, 25),
                Font = new Font("Arial", 11, FontStyle.Bold)
            };

            grpAllVariations.Controls.Add(lblTotalAdditions);
            grpAllVariations.Controls.Add(lblTotalCredits);
            grpAllVariations.Controls.Add(lblNetValue);

            grpApprovedVariations = new GroupBox
            {
                Location = new Point(20, 630),
                Size = new Size((this.ClientSize.Width - 60) / 2, 150),
                Text = "Approved Variations Summary",
                BackColor = Color.FromArgb(230, 255, 230),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            lblApprovedAdditions = new Label
            {
                Location = new Point(20, 30),
                Size = new Size(500, 25),
                Font = new Font("Arial", 10)
            };

            lblApprovedCredits = new Label
            {
                Location = new Point(20, 60),
                Size = new Size(500, 25),
                Font = new Font("Arial", 10)
            };

            lblApprovedNetValue = new Label
            {
                Location = new Point(20, 90),
                Size = new Size(500, 25),
                Font = new Font("Arial", 11, FontStyle.Bold)
            };

            grpApprovedVariations.Controls.Add(lblApprovedAdditions);
            grpApprovedVariations.Controls.Add(lblApprovedCredits);
            grpApprovedVariations.Controls.Add(lblApprovedNetValue);

            // Voided Variations Summary GroupBox
            grpVoidedVariations = new GroupBox
            {
                Location = new Point((this.ClientSize.Width / 2) + 10, 630),
                Size = new Size((this.ClientSize.Width - 60) / 2, 150),
                Text = "Voided Variations Summary",
                BackColor = Color.FromArgb(255, 230, 230),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };

            lblVoidedAdditions = new Label
            {
                Location = new Point(20, 30),
                Size = new Size(500, 25),
                Font = new Font("Arial", 10)
            };

            lblVoidedCredits = new Label
            {
                Location = new Point(20, 60),
                Size = new Size(500, 25),
                Font = new Font("Arial", 10)
            };

            lblVoidedNetValue = new Label
            {
                Location = new Point(20, 90),
                Size = new Size(500, 25),
                Font = new Font("Arial", 11, FontStyle.Bold)
            };

            grpVoidedVariations.Controls.Add(lblVoidedAdditions);
            grpVoidedVariations.Controls.Add(lblVoidedCredits);
            grpVoidedVariations.Controls.Add(lblVoidedNetValue);

            this.Controls.Add(lblProjectInfo);
            this.Controls.Add(lblDate);
            this.Controls.Add(lblVersion);
            this.Controls.Add(dgvVariations);
            this.Controls.Add(btnNewVariation);
            this.Controls.Add(btnEditVariation);
            this.Controls.Add(btnDeleteVariation);
            this.Controls.Add(btnDuplicateVariation);
            this.Controls.Add(btnMoveUp);
            this.Controls.Add(btnMoveDown);
            this.Controls.Add(btnPrintSummary);
            this.Controls.Add(btnSendToSimpro);
            this.Controls.Add(btnSimproJob);
            this.Controls.Add(btnRates);
            this.Shown += async (s, e) => await RefreshCostCentreCacheQuietlyAsync();
            this.Controls.Add(grpAllVariations);
            this.Controls.Add(grpApprovedVariations);
            this.Controls.Add(grpVoidedVariations);
        }

        private static string GetVersionText()
        {
            // VAR.csproj's ComputeVersionFromGit target sets Version to "1.<commit count>",
            // so this reads as a normal, auto-incrementing version number.
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version == null ? "Version unknown" : $"Version {version.Major}.{version.Minor}";
        }

        private void SummaryForm_Shown(object? sender, EventArgs e)
        {
            // Reload data when form is shown to ensure button text is visible
            LoadData();
            ApplySummaryLayout();
        }

        private void SummaryForm_Resize(object? sender, EventArgs e)
        {
            // Adjust lblDate position to stay on the right side
            if (lblDate != null)
            {
                lblDate.Left = this.ClientSize.Width - lblDate.Width - 20;
            }

            if (lblVersion != null)
            {
                lblVersion.Left = this.ClientSize.Width - lblVersion.Width - 20;
            }

            // Adjust group box widths
            if (grpAllVariations != null)
            {
                grpAllVariations.Width = this.ClientSize.Width - 40;
            }

            if (grpApprovedVariations != null)
            {
                grpApprovedVariations.Width = (this.ClientSize.Width - 60) / 2;
            }

            if (grpVoidedVariations != null)
            {
                grpVoidedVariations.Width = (this.ClientSize.Width - 60) / 2;
                grpVoidedVariations.Left = (this.ClientSize.Width / 2) + 10;
            }

            ApplySummaryLayout();
        }

        private void ApplySummaryLayout()
        {
            if (dgvVariations == null || grpAllVariations == null || grpApprovedVariations == null || grpVoidedVariations == null)
                return;

            int reservedBelowGrid = GapGridToButtons + ButtonRowHeight + GapButtonsToSummary
                + SummaryBoxHeight + GapAllToApprovedVoided + SummaryBoxHeight + BottomMargin;

            int availableGridHeight = this.ClientSize.Height - dgvVariations.Top - reservedBelowGrid;
            dgvVariations.Height = Math.Max(MinGridHeight, availableGridHeight);

            int gridBottom = dgvVariations.Top + dgvVariations.Height;

            int buttonsTop = gridBottom + GapGridToButtons;
            btnNewVariation.Top = buttonsTop;
            btnEditVariation.Top = buttonsTop;
            btnDeleteVariation.Top = buttonsTop;
            btnDuplicateVariation.Top = buttonsTop;
            btnMoveUp.Top = buttonsTop;
            btnMoveDown.Top = buttonsTop;
            btnPrintSummary.Top = buttonsTop;
            btnSendToSimpro.Top = buttonsTop;
            btnSimproJob.Top = buttonsTop;
            btnRates.Top = buttonsTop;

            int allVariationsTop = buttonsTop + ButtonRowHeight + GapButtonsToSummary;
            grpAllVariations.Top = allVariationsTop;

            int approvedVoidedTop = allVariationsTop + SummaryBoxHeight + GapAllToApprovedVoided;
            grpApprovedVariations.Top = approvedVoidedTop;
            grpVoidedVariations.Top = approvedVoidedTop;
        }

        private void LoadData()
        {
            _isLoadingData = true;
            var variations = _dbHelper.GetAllVariations();

            dgvVariations.Columns.Clear();
            dgvVariations.AutoGenerateColumns = false;

            // Add columns with FillWeight to control proportions
            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "VariationNumber",
                HeaderText = "Variation #",
                FillWeight = 81,
                ReadOnly = true
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "VariationName",
                HeaderText = "Name",
                FillWeight = 351,
                ReadOnly = true
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "VariationDate",
                HeaderText = "Date",
                FillWeight = 81,
                ReadOnly = true
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "VariationType",
                HeaderText = "Type",
                FillWeight = 72,
                ReadOnly = true
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "TotalValue",
                HeaderText = "Total Value",
                FillWeight = 90,
                DefaultCellStyle = new DataGridViewCellStyle { Format = "C2" },
                ReadOnly = true
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "ApprovedBy",
                HeaderText = "Approved By / Void Reason",
                FillWeight = 108,
                ReadOnly = false,
                Name = "ApprovedBy"
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "PurchaseOrder",
                HeaderText = "Purchase Order",
                FillWeight = 108,
                ReadOnly = false,
                Name = "PurchaseOrder"
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "JobNumber",
                HeaderText = "Job Number",
                FillWeight = 108,
                ReadOnly = false,
                Name = "JobNumber"
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "ApprovedDate",
                HeaderText = "Approved/Voided Date",
                FillWeight = 117,
                ReadOnly = true,
                Name = "ApprovedDate"
            });

            dgvVariations.Columns.Add(new DataGridViewTextBoxColumn
            {
                DataPropertyName = "SimproStatus",
                HeaderText = "Simpro",
                FillWeight = 117,
                ReadOnly = true,
                Name = "SimproStatus"
            });

            // Add print button column
            var printButtonColumn = new DataGridViewButtonColumn
            {
                HeaderText = "Print",
                Text = "📄",
                UseColumnTextForButtonValue = true,
                FillWeight = 54,
                Name = "PrintButton"
            };
            dgvVariations.Columns.Add(printButtonColumn);

            // Add action ComboBox column
            var actionComboColumn = new DataGridViewComboBoxColumn
            {
                HeaderText = "Action",
                FillWeight = 90,
                Name = "ActionCombo",
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox
            };
            actionComboColumn.Items.Add("Pending");
            actionComboColumn.Items.Add("Approved");
            actionComboColumn.Items.Add("Voided");
            dgvVariations.Columns.Add(actionComboColumn);

            dgvVariations.DataSource = variations;

            // Update summary
            var summary = _dbHelper.GetVariationSummary();
            lblTotalAdditions.Text = $"Total Additions: {summary.TotalAdditions:C2}";
            lblTotalCredits.Text = $"Total Credits: {summary.TotalCredits:C2}";
            lblNetValue.Text = $"Net Value: {summary.NetValue:C2}";

            lblApprovedAdditions.Text = $"Approved Additions: {summary.ApprovedAdditions:C2}";
            lblApprovedCredits.Text = $"Approved Credits: {summary.ApprovedCredits:C2}";
            lblApprovedNetValue.Text = $"Approved Net Value: {summary.ApprovedNetValue:C2}";

            lblVoidedAdditions.Text = $"Voided Additions: {summary.VoidedAdditions:C2}";
            lblVoidedCredits.Text = $"Voided Credits: {summary.VoidedCredits:C2}";
            lblVoidedNetValue.Text = $"Voided Net Value: {summary.VoidedNetValue:C2}";

            // Update ComboBox values and cell readonly status based on variation state
            for (int i = 0; i < dgvVariations.Rows.Count; i++)
            {
                var variation = variations[i];

                // Set ComboBox value based on variation state
                if (variation.IsVoided)
                {
                    dgvVariations.Rows[i].Cells["ActionCombo"].Value = "Voided";
                }
                else if (variation.IsApproved)
                {
                    dgvVariations.Rows[i].Cells["ActionCombo"].Value = "Approved";
                }
                else
                {
                    dgvVariations.Rows[i].Cells["ActionCombo"].Value = "Pending";
                }

                // Make ApprovedBy, PurchaseOrder, and JobNumber editable if approved OR voided
                bool isEditableState = variation.IsApproved || variation.IsVoided;
                dgvVariations.Rows[i].Cells["ApprovedBy"].ReadOnly = !isEditableState;
                dgvVariations.Rows[i].Cells["PurchaseOrder"].ReadOnly = !isEditableState;
                dgvVariations.Rows[i].Cells["JobNumber"].ReadOnly = !isEditableState;

                if (!isEditableState)
                {
                    dgvVariations.Rows[i].Cells["ApprovedBy"].Style.BackColor = Color.LightGray;
                    dgvVariations.Rows[i].Cells["ApprovedBy"].Style.SelectionBackColor = Color.LightGray;
                    dgvVariations.Rows[i].Cells["PurchaseOrder"].Style.BackColor = Color.LightGray;
                    dgvVariations.Rows[i].Cells["PurchaseOrder"].Style.SelectionBackColor = Color.LightGray;
                    dgvVariations.Rows[i].Cells["JobNumber"].Style.BackColor = Color.LightGray;
                    dgvVariations.Rows[i].Cells["JobNumber"].Style.SelectionBackColor = Color.LightGray;
                }
                else
                {
                    Color cellBackColor = variation.IsVoided ? Color.FromArgb(255, 230, 230) : Color.FromArgb(230, 255, 230);
                    dgvVariations.Rows[i].Cells["ApprovedBy"].Style.BackColor = cellBackColor;
                    dgvVariations.Rows[i].Cells["ApprovedBy"].Style.SelectionBackColor = cellBackColor;
                    dgvVariations.Rows[i].Cells["PurchaseOrder"].Style.BackColor = cellBackColor;
                    dgvVariations.Rows[i].Cells["PurchaseOrder"].Style.SelectionBackColor = cellBackColor;
                    dgvVariations.Rows[i].Cells["JobNumber"].Style.BackColor = cellBackColor;
                    dgvVariations.Rows[i].Cells["JobNumber"].Style.SelectionBackColor = cellBackColor;
                }
            }

            // Restore selection if we had one
            if (_selectedRowIndex >= 0 && _selectedRowIndex < dgvVariations.Rows.Count)
            {
                dgvVariations.ClearSelection();
                dgvVariations.Rows[_selectedRowIndex].Selected = true;
                dgvVariations.FirstDisplayedScrollingRowIndex = _selectedRowIndex;
            }

            _isLoadingData = false;
        }

        private void DgvVariations_RowPrePaint(object? sender, DataGridViewRowPrePaintEventArgs e)
        {
            var variations = _dbHelper.GetAllVariations();
            if (e.RowIndex >= 0 && e.RowIndex < variations.Count)
            {
                var variation = variations[e.RowIndex];
                var actionCell = dgvVariations.Rows[e.RowIndex].Cells["ActionCombo"];

                if (variation.IsVoided)
                {
                    actionCell.Style.ForeColor = Color.FromArgb(190, 0, 0);
                    actionCell.Style.Font = new Font(dgvVariations.Font, FontStyle.Bold);
                }
                else if (variation.IsApproved)
                {
                    actionCell.Style.ForeColor = Color.FromArgb(0, 130, 0);
                    actionCell.Style.Font = new Font(dgvVariations.Font, FontStyle.Bold);
                }
                else
                {
                    actionCell.Style.ForeColor = dgvVariations.DefaultCellStyle.ForeColor;
                    actionCell.Style.Font = dgvVariations.Font;
                }
            }
        }

        private void DgvVariations_RowPostPaint(object? sender, DataGridViewRowPostPaintEventArgs e)
        {
            // Draw a border around the selected row
            if (dgvVariations.Rows[e.RowIndex].Selected)
            {
                using (Pen pen = new Pen(Color.DarkBlue, 2))
                {
                    Rectangle rect = e.RowBounds;
                    rect.Width -= 1;
                    rect.Height -= 1;
                    e.Graphics.DrawRectangle(pen, rect);
                }
            }
        }

        private void DgvVariations_CellEndEdit(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            var columnName = dgvVariations.Columns[e.ColumnIndex].Name;
            var variations = _dbHelper.GetAllVariations();
            var variation = variations[e.RowIndex];

            if (columnName == "PurchaseOrder")
            {
                var newPurchaseOrder = dgvVariations.Rows[e.RowIndex].Cells["PurchaseOrder"].Value?.ToString();
                if ((newPurchaseOrder ?? "") != (variation.PurchaseOrder ?? ""))
                {
                    _dbHelper.UpdatePurchaseOrder(variation.Id, newPurchaseOrder);
                    if (variation.IsApproved && variation.IsInSimpro)
                    {
                        int variationId = variation.Id;
                        BeginInvoke(new Action(() => OfferSimproResend(variationId, "The purchase order has changed.")));
                    }
                }
            }
            else if (columnName == "JobNumber")
            {
                var newJobNumber = dgvVariations.Rows[e.RowIndex].Cells["JobNumber"].Value?.ToString();
                _dbHelper.UpdateJobNumber(variation.Id, newJobNumber);
            }
            else if (columnName == "ApprovedBy")
            {
                var newApprovedBy = dgvVariations.Rows[e.RowIndex].Cells["ApprovedBy"].Value?.ToString();
                if (!string.IsNullOrWhiteSpace(newApprovedBy))
                {
                    _dbHelper.UpdateApprovedBy(variation.Id, newApprovedBy);
                }
            }
        }

        private void DgvVariations_CellContentClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            var columnName = dgvVariations.Columns[e.ColumnIndex].Name;
            var variations = _dbHelper.GetAllVariations();
            var variation = variations[e.RowIndex];

            // Handle Print button click
            if (columnName == "PrintButton")
            {
                PrintVariation(variation.Id);
                return;
            }
        }

        private void DgvVariations_CellClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (dgvVariations.Columns[e.ColumnIndex].Name != "ActionCombo") return;

            var targetCell = dgvVariations.Rows[e.RowIndex].Cells[e.ColumnIndex];

            // EditMode.EditOnEnter already opens the dropdown when CurrentCell changes to
            // this cell. Only force it here for the edge case where the cell was already
            // current (e.g. its dropdown was closed without changing row/column).
            if (dgvVariations.CurrentCell == targetCell && dgvVariations.IsCurrentCellInEditMode)
            {
                return;
            }

            dgvVariations.CurrentCell = targetCell;
            dgvVariations.BeginEdit(true);
        }

        private void DgvVariations_CurrentCellDirtyStateChanged(object? sender, EventArgs e)
        {
            if (dgvVariations.IsCurrentCellDirty && dgvVariations.CurrentCell.OwningColumn.Name == "ActionCombo")
            {
                dgvVariations.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        }

        private void DgvVariations_EditingControlShowing(object? sender, DataGridViewEditingControlShowingEventArgs e)
        {
            if (dgvVariations.CurrentCell.OwningColumn.Name == "ActionCombo")
            {
                if (e.Control is ComboBox comboBox)
                {
                    comboBox.DropDownStyle = ComboBoxStyle.DropDownList;

                    // The shared editing control isn't repositioned to the new cell until
                    // after this event returns, so opening it immediately drops it down at
                    // the previous cell's stale location. Defer until the control has been
                    // moved and painted at the correct spot.
                    comboBox.BeginInvoke(new Action(() =>
                    {
                        if (!comboBox.IsDisposed)
                        {
                            comboBox.DroppedDown = true;
                        }
                    }));
                }
            }
        }

        private void DgvVariations_CellValueChanged(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            // Don't handle events while loading data
            if (_isLoadingData) return;

            string? columnName = dgvVariations.Columns[e.ColumnIndex].Name;

            // Only handle ActionCombo changes
            if (columnName != "ActionCombo") return;

            var variation = _dbHelper.GetAllVariations()[e.RowIndex];
            var selectedValue = dgvVariations.Rows[e.RowIndex].Cells["ActionCombo"].Value?.ToString();

            string currentState = variation.IsVoided ? "Voided" : variation.IsApproved ? "Approved" : "Pending";
            if (selectedValue == currentState)
            {
                return;
            }

            if (selectedValue == "Approved")
            {
                var approvalForm = new ApprovalForm(_dbHelper.GetClientContacts());
                bool approved = approvalForm.ShowDialog() == DialogResult.OK;
                if (approved)
                {
                    _dbHelper.ApproveVariation(variation.Id, approvalForm.ApprovedBy);
                }
                LoadData();
                if (approved)
                {
                    int variationId = variation.Id;
                    BeginInvoke(new Action(() => OfferSimproSendAfterApproval(variationId)));
                }
            }
            else if (selectedValue == "Voided")
            {
                var voidForm = new VoidReasonForm();
                bool voided = voidForm.ShowDialog() == DialogResult.OK;
                if (voided)
                {
                    _dbHelper.VoidVariation(variation.Id, voidForm.VoidReason);
                }
                LoadData();
                if (voided && variation.IsInSimpro)
                {
                    int variationId = variation.Id;
                    BeginInvoke(new Action(() => OfferSimproNotApproved(variationId, voided: true)));
                }
            }
            else if (selectedValue == "Pending")
            {
                var result = MessageBox.Show(
                    "Are you sure you want to set this variation back to pending?",
                    "Revert to Pending",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (result == DialogResult.Yes)
                {
                    _dbHelper.UnapproveVariation(variation.Id);
                }
                LoadData();
                if (result == DialogResult.Yes && variation.IsInSimpro)
                {
                    int variationId = variation.Id;
                    BeginInvoke(new Action(() => OfferSimproNotApproved(variationId, voided: false)));
                }
            }
        }

        private void DgvVariations_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            // Find the column index of "ApprovedBy"
            int approvedByIndex = -1;
            for (int i = 0; i < dgvVariations.Columns.Count; i++)
            {
                if (dgvVariations.Columns[i].Name == "ApprovedBy")
                {
                    approvedByIndex = i;
                    break;
                }
            }

            // If e.ColumnIndex >= ApprovedBy index, return early (don't open editor)
            if (approvedByIndex >= 0 && e.ColumnIndex >= approvedByIndex)
            {
                return;
            }

            BtnEditVariation_Click(sender, e);
        }

        private void BtnNewVariation_Click(object? sender, EventArgs e)
        {
            var editorForm = new VariationEditorForm(_dbHelper);
            editorForm.ShowDialog();
            // Always refresh when editor closes, regardless of save status
            LoadData();
        }

        private void BtnEditVariation_Click(object? sender, EventArgs e)
        {
            if (dgvVariations.SelectedRows.Count == 0)
            {
                MessageBox.Show("Please select a variation to edit.", "No Selection",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _selectedRowIndex = dgvVariations.SelectedRows[0].Index;
            var variations = _dbHelper.GetAllVariations();
            var selectedVariation = variations[_selectedRowIndex];

            var editorForm = new VariationEditorForm(_dbHelper, selectedVariation.Id);
            editorForm.ShowDialog();
            // Always refresh when editor closes, regardless of save status
            LoadData();

            if (editorForm.SavedAnyChanges && selectedVariation.IsApproved && selectedVariation.IsInSimpro)
            {
                OfferSimproResend(selectedVariation.Id, "You've changed this variation.");
            }
        }

        private void BtnDeleteVariation_Click(object? sender, EventArgs e)
        {
            if (dgvVariations.SelectedRows.Count == 0)
            {
                MessageBox.Show("Please select a variation to delete.", "No Selection",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _selectedRowIndex = dgvVariations.SelectedRows[0].Index;
            var variations = _dbHelper.GetAllVariations();
            var selectedVariation = variations[_selectedRowIndex];

            string simproNote = selectedVariation.IsInSimpro
                ? $"\n\nIt is also in Simpro job #{selectedVariation.SimproJobId}. Deleting it here won't remove it from Simpro - do that in Simpro if needed."
                : "";
            var result = MessageBox.Show(
                $"Are you sure you want to delete variation '{selectedVariation.VariationNumber} - {selectedVariation.VariationName}'?{simproNote}",
                "Confirm Delete",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (result == DialogResult.Yes)
            {
                _dbHelper.DeleteVariation(selectedVariation.Id);
                _selectedRowIndex = -1;
                LoadData();
            }
        }

        private void BtnDuplicateVariation_Click(object? sender, EventArgs e)
        {
            if (dgvVariations.SelectedRows.Count == 0)
            {
                MessageBox.Show("Please select a variation to duplicate.", "No Selection",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _selectedRowIndex = dgvVariations.SelectedRows[0].Index;
            var variations = _dbHelper.GetAllVariations();
            var selectedVariation = variations[_selectedRowIndex];

            try
            {
                int newVariationId = _dbHelper.DuplicateVariation(selectedVariation.Id);
                LoadData();

                // Select the newly duplicated variation
                for (int i = 0; i < dgvVariations.Rows.Count; i++)
                {
                    var vars = _dbHelper.GetAllVariations();
                    if (vars[i].Id == newVariationId)
                    {
                        _selectedRowIndex = i;
                        dgvVariations.ClearSelection();
                        dgvVariations.Rows[i].Selected = true;
                        dgvVariations.FirstDisplayedScrollingRowIndex = i;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error duplicating variation: {ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void BtnMoveUp_Click(object? sender, EventArgs e)
        {
            if (dgvVariations.SelectedRows.Count == 0)
            {
                MessageBox.Show("Please select a variation to move.", "No Selection",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int currentIndex = dgvVariations.SelectedRows[0].Index;
            if (currentIndex == 0)
            {
                MessageBox.Show("This variation is already at the top.", "Cannot Move",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var variations = _dbHelper.GetAllVariations();

            // Ensure all display orders are set correctly
            for (int i = 0; i < variations.Count; i++)
            {
                if (variations[i].DisplayOrder != i)
                {
                    _dbHelper.UpdateDisplayOrder(variations[i].Id, i);
                    variations[i].DisplayOrder = i;
                }
            }

            var currentVariation = variations[currentIndex];
            var previousVariation = variations[currentIndex - 1];

            // Swap display orders
            _dbHelper.UpdateDisplayOrder(currentVariation.Id, currentIndex - 1);
            _dbHelper.UpdateDisplayOrder(previousVariation.Id, currentIndex);

            _selectedRowIndex = currentIndex - 1;
            LoadData();
        }

        private void BtnMoveDown_Click(object? sender, EventArgs e)
        {
            if (dgvVariations.SelectedRows.Count == 0)
            {
                MessageBox.Show("Please select a variation to move.", "No Selection",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var variations = _dbHelper.GetAllVariations();
            int currentIndex = dgvVariations.SelectedRows[0].Index;

            if (currentIndex >= variations.Count - 1)
            {
                MessageBox.Show("This variation is already at the bottom.", "Cannot Move",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Ensure all display orders are set correctly
            for (int i = 0; i < variations.Count; i++)
            {
                if (variations[i].DisplayOrder != i)
                {
                    _dbHelper.UpdateDisplayOrder(variations[i].Id, i);
                    variations[i].DisplayOrder = i;
                }
            }

            var currentVariation = variations[currentIndex];
            var nextVariation = variations[currentIndex + 1];

            // Swap display orders
            _dbHelper.UpdateDisplayOrder(currentVariation.Id, currentIndex + 1);
            _dbHelper.UpdateDisplayOrder(nextVariation.Id, currentIndex);

            _selectedRowIndex = currentIndex + 1;
            LoadData();
        }

        private void BtnPrintSummary_Click(object? sender, EventArgs e)
        {
            try
            {
                string outputFolder = System.IO.Directory.GetCurrentDirectory();
                var pdfGenerator = new PdfGenerator(_dbHelper, outputFolder);
                string filePath = pdfGenerator.GenerateSummaryPdf();

                MessageBox.Show($"Summary PDF generated successfully!\n\nSaved to: {filePath}", "Success",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);

                // Open the PDF
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error generating PDF: {ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ===================== Simpro =====================

        private string ProjectLabelText()
        {
            return $"Project: {_projectInfo.ProjectName} {_projectInfo.ProjectNumber} - Client: {_projectInfo.ClientName}";
        }

        private string SimproJobButtonText()
        {
            int? job = SimproSync.ResolveJobNumber(_projectInfo);
            return job.HasValue ? $"Simpro Job: #{job}" : "Simpro Job: not set";
        }

        /// <summary>Loads simpro.json once. Returns null (after telling the user why) if Simpro isn't set up.</summary>
        private SimproSettings? GetSimproSettings(bool showMessage)
        {
            if (_simproSettings == null && _simproSettingsError == null)
            {
                try { _simproSettings = SimproSettings.Load(); }
                catch (SimproException ex) { _simproSettingsError = ex.Message; }
            }

            if (_simproSettings != null && _simproSettings.IsConfigured)
                return _simproSettings;

            if (showMessage)
            {
                string why = _simproSettingsError ??
                    $"Simpro isn't set up on this computer yet.\n\nAdd your Simpro details to:\n{SimproSettings.SettingsPath}";
                MessageBox.Show(why, "Simpro", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return null;
        }

        private Variation? GetSelectedVariation()
        {
            if (dgvVariations.SelectedRows.Count == 0) return null;
            _selectedRowIndex = dgvVariations.SelectedRows[0].Index;
            var variations = _dbHelper.GetAllVariations();
            return _selectedRowIndex < variations.Count ? variations[_selectedRowIndex] : null;
        }

        private async void BtnSendToSimpro_Click(object? sender, EventArgs e)
        {
            var variation = GetSelectedVariation();
            if (variation == null)
            {
                MessageBox.Show("Please select a variation to send.", "No Selection",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (variation.IsVoided || !variation.IsApproved)
            {
                if (variation.IsInSimpro)
                {
                    await RunSimproAsync(sync => sync.SetNotApprovedAsync(variation, variation.IsVoided));
                }
                else
                {
                    MessageBox.Show("Only approved variations are sent to Simpro.\n\nApprove it first (Action column).",
                        "Simpro", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }

            await SendToSimproAsync(variation.Id, confirm: true);
        }

        /// <summary>Keeps the editor's Cost Centre list current. Silent - it's fine to be offline.</summary>
        private async Task RefreshCostCentreCacheQuietlyAsync()
        {
            var settings = GetSimproSettings(showMessage: false);
            if (settings == null) return;
            try { await new SimproSync(_dbHelper, settings).RefreshCostCentreCacheAsync(); }
            catch { /* offline or Simpro unavailable - the cached list is used */ }
        }

        private void BtnSimproJob_Click(object? sender, EventArgs e)
        {
            int? current = SimproSync.ResolveJobNumber(_projectInfo);
            string? input = Prompt.Show(
                "Simpro job number for this project.\n\nApproved variations are added to this job as embedded variations.\nLeave blank to use the project number.",
                "Simpro Job",
                current?.ToString() ?? "");
            if (input == null) return;

            input = input.Trim();
            if (input.Length > 0 && !input.All(char.IsDigit))
            {
                MessageBox.Show("Enter the job number only, e.g. 1017.", "Simpro Job", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _dbHelper.UpdateSimproJobNumber(input.Length == 0 ? null : input);
            _projectInfo = _dbHelper.GetProjectInfo();
            btnSimproJob.Text = SimproJobButtonText();
        }

        private async void OfferSimproSendAfterApproval(int variationId)
        {
            if (GetSimproSettings(showMessage: false) == null) return;
            var variation = _dbHelper.GetVariation(variationId);
            if (variation == null || !variation.IsApproved) return;

            string jobText = SimproSync.ResolveJobNumber(_projectInfo)?.ToString() ?? "?";
            var answer = MessageBox.Show(
                $"Send {variation.VariationNumber} to Simpro job #{jobText} now?\n\n" +
                "If you still need to enter the purchase order, choose No - enter the PO, then use Send to Simpro.",
                "Send to Simpro", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes)
                await SendToSimproAsync(variationId, confirm: false);
        }

        private async void OfferSimproResend(int variationId, string reason)
        {
            if (GetSimproSettings(showMessage: false) == null) return;
            var variation = _dbHelper.GetVariation(variationId);
            if (variation == null || !variation.IsApproved || !variation.IsInSimpro) return;

            var answer = MessageBox.Show(
                $"{reason}\n\n{variation.VariationNumber} is in Simpro job #{variation.SimproJobId}. Update Simpro now?",
                "Update Simpro", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes)
                await SendToSimproAsync(variationId, confirm: false);
        }

        private async void OfferSimproNotApproved(int variationId, bool voided)
        {
            if (GetSimproSettings(showMessage: false) == null) return;
            var variation = _dbHelper.GetVariation(variationId);
            if (variation == null || !variation.IsInSimpro) return;

            string what = voided ? "mark it Declined" : "set it back to Awaiting Approval";
            var answer = MessageBox.Show(
                $"{variation.VariationNumber} is in Simpro job #{variation.SimproJobId}.\n\nUpdate Simpro to {what}? Nothing is deleted in Simpro.",
                "Update Simpro", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes)
                await RunSimproAsync(sync => sync.SetNotApprovedAsync(variation, voided));
        }

        private async Task SendToSimproAsync(int variationId, bool confirm)
        {
            var settings = GetSimproSettings(showMessage: true);
            if (settings == null) return;

            var variation = _dbHelper.GetVariation(variationId);
            if (variation == null) return;

            if (confirm)
            {
                int? job = SimproSync.ResolveJobNumber(_projectInfo);
                if (!job.HasValue)
                {
                    MessageBox.Show("Set this project's Simpro job number first (Simpro Job button).", "Simpro",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                string po = string.IsNullOrWhiteSpace(variation.PurchaseOrder) ? "(none entered)" : variation.PurchaseOrder!;
                string action = variation.IsInSimpro && variation.SimproJobId == job ? "Update" : "Send";
                var answer = MessageBox.Show(
                    $"{action} {variation.VariationNumber} - {variation.VariationName}\n\n" +
                    $"Simpro job: #{job}\nValue: {variation.TotalValue:C2} ex GST\nPO: {po}",
                    "Send to Simpro", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                if (answer != DialogResult.OK) return;
            }

            await RunSimproAsync(sync => sync.SendApprovedAsync(_projectInfo, variation));
        }

        private async Task RunSimproAsync(Func<SimproSync, Task<string>> action)
        {
            var settings = GetSimproSettings(showMessage: true);
            if (settings == null) return;

            var sync = new SimproSync(_dbHelper, settings);
            Cursor = Cursors.WaitCursor;
            btnSendToSimpro.Enabled = false;
            string originalText = btnSendToSimpro.Text;
            btnSendToSimpro.Text = "Sending...";
            try
            {
                string message = await action(sync);
                LoadData();
                if (!string.IsNullOrEmpty(message))
                    MessageBox.Show(message, "Simpro", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (SimproException ex)
            {
                LoadData();
                MessageBox.Show(ex.Message, "Simpro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                LoadData();
                MessageBox.Show($"Unexpected error talking to Simpro:\n{ex.Message}", "Simpro",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
                btnSendToSimpro.Text = originalText;
                btnSendToSimpro.Enabled = true;
            }
        }

        private void PrintVariation(int variationId)
        {
            try
            {
                string outputFolder = System.IO.Directory.GetCurrentDirectory();
                var pdfGenerator = new PdfGenerator(_dbHelper, outputFolder);
                string filePath = pdfGenerator.GenerateVariationPdf(variationId);

                MessageBox.Show($"Variation PDF generated successfully!\n\nSaved to: {filePath}", "Success",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);

                // Open the PDF
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error generating PDF: {ex.Message}", "Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    public class ApprovalForm : Form
    {
        private ComboBox cboApprovedBy;
        private Button btnOK;
        private Button btnCancel;

        public string ApprovedBy { get; private set; } = "";

        public ApprovalForm(List<string> clientContacts)
        {
            InitializeComponent(clientContacts);
        }

        private void InitializeComponent(List<string> clientContacts)
        {
            this.Text = "Approve Variation";
            this.Size = new Size(400, 150);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;

            Label lblApprovedBy = new Label
            {
                Text = "Approved By:",
                Location = new Point(20, 20),
                Size = new Size(100, 20)
            };

            // DropDown (not DropDownList) so a name can be typed in manually as well as
            // picked from the list of client contacts seeded for this project.
            cboApprovedBy = new ComboBox
            {
                Location = new Point(130, 20),
                Size = new Size(230, 20),
                DropDownStyle = ComboBoxStyle.DropDown
            };
            foreach (var contact in clientContacts)
            {
                cboApprovedBy.Items.Add(contact);
            }

            btnOK = new Button
            {
                Text = "OK",
                Location = new Point(130, 60),
                Size = new Size(100, 30),
                DialogResult = DialogResult.OK
            };
            btnOK.Click += BtnOK_Click;

            btnCancel = new Button
            {
                Text = "Cancel",
                Location = new Point(240, 60),
                Size = new Size(100, 30),
                DialogResult = DialogResult.Cancel
            };

            this.Controls.Add(lblApprovedBy);
            this.Controls.Add(cboApprovedBy);
            this.Controls.Add(btnOK);
            this.Controls.Add(btnCancel);

            this.AcceptButton = btnOK;
            this.CancelButton = btnCancel;
        }

        private void BtnOK_Click(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(cboApprovedBy.Text))
            {
                MessageBox.Show("Please enter your name.", "Validation Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                this.DialogResult = DialogResult.None;
                return;
            }

            ApprovedBy = cboApprovedBy.Text.Trim();
        }
    }

    public class VoidReasonForm : Form
    {
        private TextBox txtVoidReason;
        private Button btnOK;
        private Button btnCancel;

        public string VoidReason { get; private set; } = "";

        public VoidReasonForm()
        {
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            this.Text = "Void Variation";
            this.Size = new Size(400, 200);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;

            Label lblVoidReason = new Label
            {
                Text = "Void Reason:",
                Location = new Point(20, 20),
                Size = new Size(100, 20)
            };

            txtVoidReason = new TextBox
            {
                Location = new Point(20, 50),
                Size = new Size(340, 60),
                Multiline = true
            };

            btnOK = new Button
            {
                Text = "OK",
                Location = new Point(130, 120),
                Size = new Size(100, 30),
                DialogResult = DialogResult.OK
            };
            btnOK.Click += BtnOK_Click;

            btnCancel = new Button
            {
                Text = "Cancel",
                Location = new Point(240, 120),
                Size = new Size(100, 30),
                DialogResult = DialogResult.Cancel
            };

            this.Controls.Add(lblVoidReason);
            this.Controls.Add(txtVoidReason);
            this.Controls.Add(btnOK);
            this.Controls.Add(btnCancel);

            this.AcceptButton = btnOK;
            this.CancelButton = btnCancel;
        }

        private void BtnOK_Click(object? sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtVoidReason.Text))
            {
                MessageBox.Show("Please enter a void reason.", "Validation Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                this.DialogResult = DialogResult.None;
                return;
            }

            VoidReason = txtVoidReason.Text.Trim();
        }
    }

    /// <summary>Minimal single-line text input dialog.</summary>
    public static class Prompt
    {
        public static string? Show(string message, string title, string defaultValue)
        {
            using var form = new Form
            {
                Text = title,
                Size = new Size(460, 220),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false
            };
            var label = new Label { Text = message, Location = new Point(15, 12), Size = new Size(420, 75) };
            var textBox = new TextBox { Text = defaultValue, Location = new Point(15, 92), Size = new Size(415, 25) };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(260, 130), Size = new Size(80, 30) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(350, 130), Size = new Size(80, 30) };
            form.Controls.AddRange(new Control[] { label, textBox, ok, cancel });
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form.ShowDialog() == DialogResult.OK ? textBox.Text : null;
        }
    }
}
