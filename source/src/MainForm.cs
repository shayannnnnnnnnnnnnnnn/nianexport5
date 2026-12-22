using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace NianExport
{
    /// <summary>
    /// Sidebar + dashboard launcher and progress window for Nian Export.
    /// The export runs on a separate STA thread so the UI stays responsive.
    /// </summary>
    internal sealed class MainForm : Form, IRunMonitor
    {
        // Sidebar controls
        private readonly SidebarPanel panSidebar = new SidebarPanel();
        private readonly ModernCheck chkDwg = new ModernCheck();
        private readonly ModernCheck chkPdf = new ModernCheck();
        private readonly ModernRadio optSample = new ModernRadio();
        private readonly ModernRadio optProduction = new ModernRadio();
        private readonly ModernRadio optFolder = new ModernRadio();
        private readonly ModernRadio optFiles = new ModernRadio();
        private readonly ModernButton btnStart = new ModernButton();
        private readonly ModernButton btnCancel = new ModernButton();
        private readonly ModernButton btnHelp = new ModernButton();
        private HelpForm helpForm;

        // Dashboard metric cards
        private readonly MetricLabel lblValTotal = new MetricLabel();
        private readonly MetricLabel lblValSuccess = new MetricLabel();
        private readonly MetricLabel lblValFailed = new MetricLabel();
        private readonly MetricLabel lblValSkipped = new MetricLabel();

        // Progress & activity log
        private readonly Label lblStage = new Label();
        private readonly Label lblCurrent = new Label();
        private readonly ModernProgressBar progress = new ModernProgressBar();
        private readonly ActivityLog history = new ActivityLog();
        private readonly Label lblEmpty = new Label();

        // Footer quick actions
        private readonly ModernButton btnOpenOutput = new ModernButton();
        private readonly ModernButton btnOpenReport = new ModernButton();
        private readonly ModernButton btnOpenLog = new ModernButton();

        private volatile bool cancelRequested;
        private bool running;
        private bool closeAfterRun;
        private int stageTotal;
        private int previousOk;
        private int previousFailed;
        private int skippedCount;
        private string currentPath = "";
        private string lastOutputFolder = "";
        private string lastReport = "";

        public MainForm()
        {
            Text = "Nian Export";
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Ui.Window;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1100, 680);
            MinimumSize = new Size(1000, 690);
            Icon = AppIcon.Load();

            InitializeLayout();
            LoadOptions();
        }

        private void InitializeLayout()
        {
            const int innerW = 259;
            var tips = new ToolTip { InitialDelay = 350, ReshowDelay = 150, AutoPopDelay = 9000 };

            // ================= 1. SIDEBAR =================
            panSidebar.Dock = DockStyle.Left;
            panSidebar.Width = 300;
            panSidebar.BackColor = Ui.Surface;
            panSidebar.Padding = new Padding(20, 22, 20, 20);

            var panOptions = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface };
            int y = 0;

            // Brand
            var logo = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Ui.Surface };
            logo.SetBounds(0, 0, 42, 42);
            try { using (var icon = new Icon(AppIcon.Load(), 64, 64)) logo.Image = icon.ToBitmap(); }
            catch { /* the title below is enough */ }
            var lblBrand = new Label
            {
                Text = "Nian Export",
                Font = new Font("Segoe UI Semibold", 15F),
                ForeColor = Ui.Ink,
                BackColor = Ui.Surface,
                AutoSize = false,
                UseMnemonic = false
            };
            lblBrand.SetBounds(52, 1, 205, 26);
            var lblBrandSub = new Label
            {
                Text = "SOLIDWORKS DWG & PDF • Version 8",
                Font = new Font("Segoe UI", 8.25F),
                ForeColor = Ui.Muted,
                BackColor = Ui.Surface,
                AutoSize = false,
                UseMnemonic = false
            };
            lblBrandSub.SetBounds(53, 27, 205, 16);
            panOptions.Controls.AddRange(new Control[] { logo, lblBrand, lblBrandSub });
            y = 58;

            // Info note
            var note = new CardPanel
            {
                Fill = Ui.BlueSoft,
                Line = Ui.BlueLine,
                Radius = 10,
                Padding = new Padding(12, 7, 10, 6)
            };
            note.SetBounds(0, y, innerW, 48);
            note.Controls.Add(new Label
            {
                Text = "Uses its own hidden SOLIDWORKS. Your open SOLIDWORKS is not touched.",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.25F),
                ForeColor = Color.FromArgb(30, 64, 175),
                UseMnemonic = false
            });
            panOptions.Controls.Add(note);
            y += 48 + 20;

            void Section(string title)
            {
                var l = new Label
                {
                    Text = title,
                    AutoSize = false,
                    UseMnemonic = false,
                    ForeColor = Ui.Muted,
                    BackColor = Ui.Surface,
                    Font = new Font("Segoe UI", 7.5F, FontStyle.Bold)
                };
                l.SetBounds(2, y, innerW, 16);
                panOptions.Controls.Add(l);
                y += 22;
            }

            // Each radio group lives in its own container, so the naming method and
            // the input source are independent selections (WinForms groups radios by parent).
            void Option(Control host, int localY, Control row, string text, string hint, string tip)
            {
                row.Text = text;
                if (row is ModernCheck check) check.Hint = hint;
                else if (row is ModernRadio radio) radio.Hint = hint;
                row.SetBounds(0, localY, innerW, 42);
                host.Controls.Add(row);
                tips.SetToolTip(row, tip);
            }

            Panel Group(int rows)
            {
                var g = new Panel { BackColor = Ui.Surface };
                int h = rows * 46 - 4;
                g.SetBounds(0, y, innerW, h);
                panOptions.Controls.Add(g);
                y += rows * 46;
                return g;
            }

            Section("OUTPUT FORMAT");
            var gFormat = Group(2);
            Option(gFormat, 0, chkDwg, "DWG", "SLDPRT / SLDDRW", "DWG files (AutoCAD 2007 format) from Parts and Drawings");
            Option(gFormat, 46, chkPdf, "PDF", "SLDDRW drawings", "PDF files from Drawings (uses the Microsoft Print To PDF printer)");
            y += 10;
            Section("NAMING METHOD");
            var gNaming = Group(2);
            Option(gNaming, 0, optSample, "Sample naming", "Thickness, material, name, weight", "Sample names and folders by thickness");
            Option(gNaming, 46, optProduction, "Production naming", "Doc Number and Revision", "Production names from the Drawing's Doc Number and Revision");
            y += 10;
            Section("INPUT SOURCE");
            var gSource = Group(2);
            Option(gSource, 0, optFolder, "Select folder", "All files in one folder", "Process all files in one folder");
            Option(gSource, 46, optFiles, "Select files", "Pick individual files", "Pick individual files to process");

            // Bottom action buttons
            var panActions = new Panel { Dock = DockStyle.Bottom, Height = 100, BackColor = Ui.Surface };

            btnStart.Kind = ButtonKind.Primary;
            btnStart.Radius = 12;
            btnStart.Text = "START EXPORT";
            btnStart.Font = new Font("Segoe UI Semibold", 11F);
            btnStart.SetBounds(0, 0, innerW, 50);
            AcceptButton = btnStart;

            btnCancel.Kind = ButtonKind.Secondary;
            btnCancel.Text = "Cancel";
            btnCancel.SetBounds(0, 60, 125, 38);
            btnCancel.Enabled = false;

            btnHelp.Kind = ButtonKind.Secondary;
            btnHelp.Text = "Help  (F1)";
            btnHelp.SetBounds(134, 60, 125, 38);

            panActions.Controls.AddRange(new Control[] { btnStart, btnCancel, btnHelp });
            tips.SetToolTip(btnStart, "Choose the files or folder and start (Enter)");
            tips.SetToolTip(btnCancel, "Stop after the current file");
            tips.SetToolTip(btnHelp, "Open the guide (F1)");

            panSidebar.Controls.Add(panOptions);
            panSidebar.Controls.Add(panActions);

            // ================= 2. MAIN DASHBOARD =================
            var panMain = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(26, 24, 26, 18),
                BackColor = Ui.Window
            };

            // Metric cards (equal width, grow with the window)
            var panCards = new Panel { Dock = DockStyle.Top, Height = 106, Padding = new Padding(0, 0, 0, 16), BackColor = Ui.Window };
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = Ui.Window };
            for (int i = 0; i < 4; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            grid.Controls.Add(CreateMetricCard("Total items", lblValTotal, Ui.Blue, false), 0, 0);
            grid.Controls.Add(CreateMetricCard("Successful", lblValSuccess, Ui.Green, false), 1, 0);
            grid.Controls.Add(CreateMetricCard("Skipped", lblValSkipped, Ui.Amber, false), 2, 0);
            grid.Controls.Add(CreateMetricCard("Failed", lblValFailed, Ui.Red, true), 3, 0);
            panCards.Controls.Add(grid);

            // Progress card
            var panProgressWrap = new Panel { Dock = DockStyle.Top, Height = 134, Padding = new Padding(0, 0, 0, 16), BackColor = Ui.Window };
            var cardProgress = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 16, 22, 14) };

            lblStage.Text = "Ready. Choose your options and press Start Export.";
            lblStage.Font = new Font("Segoe UI Semibold", 11.5F);
            lblStage.ForeColor = Ui.Ink;
            lblStage.Dock = DockStyle.Top;
            lblStage.Height = 28;
            lblStage.AutoEllipsis = true;
            lblStage.UseMnemonic = false;

            lblCurrent.Text = "";
            lblCurrent.Font = new Font("Segoe UI", 9F);
            lblCurrent.ForeColor = Ui.Muted;
            lblCurrent.Dock = DockStyle.Top;
            lblCurrent.Height = 26;
            lblCurrent.AutoEllipsis = true;
            lblCurrent.UseMnemonic = false;

            progress.Dock = DockStyle.Top;
            progress.Height = 28;
            progress.Minimum = 0;
            progress.Maximum = 1000;

            cardProgress.Controls.Add(progress);
            cardProgress.Controls.Add(lblCurrent);
            cardProgress.Controls.Add(lblStage);
            panProgressWrap.Controls.Add(cardProgress);

            // Footer buttons
            var panBottom = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(0, 14, 0, 0), BackColor = Ui.Window };
            ConfigureBottomButton(btnOpenOutput, "Open Output Folder", 0, 176);
            ConfigureBottomButton(btnOpenReport, "Open Last Excel Report", 186, 196);
            ConfigureBottomButton(btnOpenLog, "Open Log", 392, 120);
            btnOpenOutput.Visible = btnOpenReport.Visible = false;
            panBottom.Controls.AddRange(new Control[] { btnOpenOutput, btnOpenReport, btnOpenLog });

            // Activity card
            var panLogWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 0, 14), BackColor = Ui.Window };
            var cardLog = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(8, 52, 8, 12) };
            var lblLogTitle = new Label
            {
                Text = "Activity",
                Font = new Font("Segoe UI Semibold", 11F),
                ForeColor = Ui.Ink,
                BackColor = Ui.Surface,
                AutoSize = false,
                UseMnemonic = false
            };
            lblLogTitle.SetBounds(22, 16, 300, 26);

            history.Dock = DockStyle.Fill;
            history.Font = new Font("Segoe UI", 9.5F);
            history.Visible = false;

            lblEmpty.Text = "Nothing here yet. Results appear as soon as an export starts.";
            lblEmpty.Dock = DockStyle.Fill;
            lblEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblEmpty.Font = new Font("Segoe UI", 9.5F);
            lblEmpty.ForeColor = Ui.Faint;
            lblEmpty.UseMnemonic = false;

            cardLog.Controls.Add(history);
            cardLog.Controls.Add(lblEmpty);
            cardLog.Controls.Add(lblLogTitle);
            panLogWrap.Controls.Add(cardLog);

            panMain.Controls.AddRange(new Control[] { panLogWrap, panBottom, panProgressWrap, panCards });

            Controls.Add(panMain);
            Controls.Add(panSidebar);

            btnStart.Click += (s, e) => StartRun();
            btnCancel.Click += (s, e) => RequestCancel();
            btnHelp.Click += (s, e) => ShowHelp();
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F1)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    ShowHelp();
                }
            };
            btnOpenLog.Click += (s, e) => OpenPath(Logger.FilePath);
            btnOpenOutput.Click += (s, e) => OpenPath(lastOutputFolder);
            btnOpenReport.Click += (s, e) => OpenPath(lastReport);
            FormClosing += OnFormClosing;
        }

        private void AddHistory(string line)
        {
            if (history.Items.Count == 0)
            {
                lblEmpty.Visible = false;
                history.Visible = true;
            }
            history.Items.Add(line);
            history.ScrollToEnd();
        }

        private void ClearHistory()
        {
            history.Items.Clear();
            history.Visible = false;
            lblEmpty.Visible = true;
        }

        /// <summary>Opens the Help window (one instance). It is not modal, so it can stay open during an export.</summary>
        private void ShowHelp()
        {
            if (helpForm != null && !helpForm.IsDisposed)
            {
                if (helpForm.WindowState == FormWindowState.Minimized) helpForm.WindowState = FormWindowState.Normal;
                helpForm.Activate();
                return;
            }
            helpForm = new HelpForm(CaptureWindowPicture());
            helpForm.Show(this);
        }

        /// <summary>
        /// Picture of this window's content (sidebar + dashboard) for the Help window. Each panel draws itself,
        /// so the picture does not depend on other windows covering this one. Returns null if it cannot be made.
        /// </summary>
        private Bitmap CaptureWindowPicture()
        {
            try
            {
                int width = ClientSize.Width, height = ClientSize.Height;
                if (width <= 0 || height <= 0) return null;
                var bitmap = new Bitmap(width, height);
                using (var g = Graphics.FromImage(bitmap)) g.Clear(Color.White);
                foreach (Control control in Controls)
                {
                    if (!control.Visible || control.Width <= 0 || control.Height <= 0) continue;
                    control.DrawToBitmap(bitmap, new Rectangle(control.Location, control.Size));
                }
                return bitmap;
            }
            catch (Exception ex)
            {
                Logger.Write("Help picture could not be created: " + ex.Message);
                return null;
            }
        }

        private Control CreateMetricCard(string title, MetricLabel valLabel, Color accent, bool last)
        {
            var card = new CardPanel
            {
                Dock = DockStyle.Fill,
                Accent = accent,
                Margin = new Padding(0, 0, last ? 0 : 14, 0)
            };
            var lblT = new Label
            {
                Text = title,
                ForeColor = Ui.Muted,
                BackColor = Ui.Surface,
                Location = new Point(30, 18),
                AutoSize = true,
                UseMnemonic = false,
                Font = new Font("Segoe UI", 9F)
            };
            valLabel.Text = "0";
            valLabel.Accent = accent;
            valLabel.Font = new Font("Segoe UI Semibold", 22F);
            valLabel.BackColor = Ui.Surface;
            valLabel.Location = new Point(28, 40);
            valLabel.AutoSize = true;
            card.Controls.AddRange(new Control[] { lblT, valLabel });
            return card;
        }

        private void ConfigureBottomButton(ModernButton btn, string text, int left, int width)
        {
            btn.Kind = ButtonKind.Secondary;
            btn.Text = text;
            btn.Font = new Font("Segoe UI Semibold", 9F);
            btn.SetBounds(left, 14, width, 36);
        }

        // ------------------------------------------------------------------ start / input

        private void StartRun()
        {
            if (running) return;
            if (!chkDwg.Checked && !chkPdf.Checked)
            {
                MessageBox.Show(this, "Select DWG, PDF, or both.", Text, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                return;
            }

            var request = new RunRequest
            {
                Dwg = chkDwg.Checked,
                Pdf = chkPdf.Checked,
                Method = optSample.Checked ? NamingMethod.Sample : NamingMethod.Production,
                Source = optFolder.Checked ? SourceMode.Folder : SourceMode.Files
            };
            bool selected = SelectInput(request);
            Program.ReleaseWorkingDirectory();
            if (!selected) return;
            SaveOptions();

            running = true;
            cancelRequested = false;
            skippedCount = 0;
            SetEditing(false);
            ClearHistory();
            btnOpenOutput.Visible = btnOpenReport.Visible = false;
            lastOutputFolder = lastReport = "";
            lblValTotal.Text = lblValSuccess.Text = lblValSkipped.Text = lblValFailed.Text = "0";
            progress.Value = 0;
            Log("Run started. DWG=" + request.Dwg + " PDF=" + request.Pdf + " Method=" + request.Method + " Source=" + request.Source +
                " Input=" + (request.Source == SourceMode.Folder ? request.Folder : request.Files.Count + " file(s)"));

            var worker = new Thread(() => Worker(request)) { IsBackground = true, Name = "SOLIDWORKS export" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private bool SelectInput(RunRequest request)
        {
            bool both = request.Dwg && request.Pdf;
            string key = both ? "LastSharedFolder" : request.Dwg ? "LastDWGFolder" : "LastPDFFolder";
            if (request.Source == SourceMode.Folder)
            {
                string title = both ? "Select folder for DWG and PDF export"
                    : request.Dwg ? "Select the folder containing SLDPRT and SLDDRW files"
                    : "Select the folder containing SOLIDWORKS Drawing files";
                using (var dialog = new FolderBrowserDialog
                {
                    Description = title,
                    UseDescriptionForTitle = true,
                    ShowNewFolderButton = false,
                    InitialDirectory = Settings.GetFolder(key)
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dialog.SelectedPath)) return false;
                    request.Folder = dialog.SelectedPath;
                    Settings.SetFolder(key, request.Folder);
                    return true;
                }
            }

            string fileTitle = both ? "Select Drawings for DWG and PDF"
                : request.Dwg ? "Select Drawings for DWG export"
                : "Select SOLIDWORKS Drawing files for PDF printing";
            using (var dialog = new OpenFileDialog
            {
                Title = fileTitle,
                Multiselect = true,
                Filter = "SOLIDWORKS Drawings (*.slddrw)|*.slddrw",
                CheckFileExists = true,
                RestoreDirectory = true,
                InitialDirectory = Settings.GetFolder(key)
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                request.Files = dialog.FileNames
                    .Where(f => string.Equals(Path.GetExtension(f), ".slddrw", StringComparison.OrdinalIgnoreCase) && Naming.IsRealDocument(f))
                    .ToList();
                if (request.Files.Count == 0) return false;
                Settings.SetFolder(key, Path.GetDirectoryName(request.Files[0]));
                return true;
            }
        }

        // ------------------------------------------------------------------ worker thread

        private void Worker(RunRequest request)
        {
            var results = new List<KeyValuePair<string, StageResult>>();
            string fatal = "";
            SessionProvider providerForNotice = null;
            MessageFilter.Register();
            try
            {
                using (var sessions = new SessionProvider(this))
                {
                    providerForNotice = sessions;
                    try
                    {
                        if (request.Dwg) results.Add(new KeyValuePair<string, StageResult>("DWG", new DwgExporter(request, this, sessions).Run()));
                        bool stop = results.Any(r => r.Value.Cancelled) || cancelRequested;
                        if (request.Pdf && !stop) results.Add(new KeyValuePair<string, StageResult>("PDF", new PdfExporter(request, this, sessions).Run()));
                    }
                    catch (UserFacingException ex)
                    {
                        fatal = ex.Message;
                    }
                    catch (Exception ex)
                    {
                        Log("FATAL: " + ex);
                        fatal = "Export stopped: " + ex.Message;
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Session cleanup failed: " + ex);
                if (fatal.Length == 0) fatal = "SOLIDWORKS could not be restored correctly: " + ex.Message;
            }
            finally
            {
                MessageFilter.Revoke();
            }
            string notice = providerForNotice?.Notice ?? "";
            UI(() => Finish(request, results, fatal, notice));
        }

        private void Finish(RunRequest request, List<KeyValuePair<string, StageResult>> results, string fatal, string notice)
        {
            running = false;
            SetEditing(true);
            string nl = Environment.NewLine;
            bool cancelled = results.Any(r => r.Value.Cancelled);
            var text = new List<string>();
            var details = new List<string>();
            bool both = request.Dwg && request.Pdf;
            foreach (var result in results)
            {
                text.Add(result.Value.Summary());
                details.Add(result.Value.Message);
                if (result.Value.OutputFolder.Length > 0) lastOutputFolder = result.Value.OutputFolder;
                if (result.Value.ReportPath.Length > 0) lastReport = result.Value.ReportPath;
            }
            if (both && request.Pdf && results.All(r => r.Key != "PDF"))
                text.Add("PDF: not started (the run was cancelled or stopped).");
            if (fatal.Length > 0) text.Add(fatal);
            if (notice.Length > 0) text.Add(notice);
            bool anyFailed = results.Any(r => r.Value.Failed > 0 || r.Value.Warnings.Count > 0);
            if (results.Any(r => r.Value.ReportPath.Length > 0))
                text.Add("Details for every file are in the Excel report (\"Open last Excel report\" / \"Open output folder\" below).");

            btnOpenOutput.Visible = lastOutputFolder.Length > 0;
            btnOpenReport.Visible = lastReport.Length > 0;
            if (fatal.Length > 0)
            {
                lblStage.Text = "Stopped: " + fatal.Split('\n')[0].Trim();
                AddHistory("[" + DateTime.Now.ToString("HH:mm:ss") + "] INTERRUPTED | " + currentPath + " | " + fatal.Split('\n')[0].Trim());
            }
            else
            {
                lblStage.Text = cancelled ? "Cancelled by user; completed items were reported and processing documents closed."
                                          : "Finished. Review the results below.";
                if (!cancelled && stageTotal > 0) progress.Value = progress.Maximum;
            }
            lblCurrent.Text = "";
            Log("Run finished." + nl + string.Join(nl + nl, details) + nl + nl + string.Join(nl + nl, text));

            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            string title = both ? "DWG + PDF - Results" : request.Dwg ? "DWG Export Manager" : "PDF Print Manager";
            MessageBox.Show(this, string.Join(nl + nl, text), title, MessageBoxButtons.OK,
                fatal.Length > 0 || anyFailed ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            if (closeAfterRun)
            {
                closeAfterRun = false;
                Close();
            }
        }

        // ------------------------------------------------------------------ IRunMonitor

        public bool CancelRequested => cancelRequested;

        public void Stage(string title, int total) => UI(() =>
        {
            stageTotal = Math.Max(0, total);
            previousOk = previousFailed = skippedCount = 0;
            lblValTotal.Text = stageTotal.ToString();
            lblValSuccess.Text = "0";
            lblValSkipped.Text = "0";
            lblValFailed.Text = "0";
            lblStage.Text = title;
            progress.Value = 0;
            AddHistory("---- " + title + " (" + stageTotal + ") ----");
        });

        public void BeginItem(string path, int ok, int failed) => UI(() =>
        {
            currentPath = path;
            previousOk = ok;
            previousFailed = failed;
            lblCurrent.Text = "Processing: " + path;
        });

        public void EndItem(int completed, int ok, int failed) => UI(() =>
        {
            string result;
            if (ok > previousOk)
            {
                result = "[OK]  ";
            }
            else if (failed > previousFailed)
            {
                result = "[FAIL]";
            }
            else
            {
                result = "[SKIP]";
                skippedCount++;
                lblValSkipped.Text = skippedCount.ToString();
            }

            previousOk = ok;
            previousFailed = failed;
            lblValSuccess.Text = ok.ToString();
            lblValFailed.Text = failed.ToString();
            AddHistory("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + result + " | " + currentPath);

            if (stageTotal > 0)
            {
                int clampedCompleted = Math.Max(0, Math.Min(completed, stageTotal));
                double fraction = (double)clampedCompleted / stageTotal;
                int val = (int)Math.Floor(fraction * progress.Maximum);
                if (clampedCompleted < stageTotal && val >= progress.Maximum)
                    val = progress.Maximum - 1;
                progress.Value = Math.Max(0, Math.Min(progress.Maximum, val));
            }
            else
            {
                progress.Value = 0;
            }
        });

        public void Status(string text)
        {
            Log(text);
            UI(() => lblCurrent.Text = text);
        }

        public void Log(string text) => Logger.Write(text);

        public bool AskRetry(string message)
        {
            Log("Question to user: " + message.Replace(Environment.NewLine, " "));
            Func<bool> ask = () =>
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                return MessageBox.Show(this, message, Text, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) == DialogResult.Retry;
            };
            try
            {
                bool retry = InvokeRequired ? (bool)Invoke(ask) : ask();
                Log("Answer: " + (retry ? "Retry" : "Cancel"));
                return retry;
            }
            catch (Exception ex) when (ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                return false;
            }
        }

        private void UI(Action action)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(action);
                else action();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        // ------------------------------------------------------------------ cancel / close

        private void RequestCancel()
        {
            if (!running || cancelRequested) return;
            cancelRequested = true;
            btnCancel.Enabled = false;
            lblStage.Text = "Cancel requested. Waiting for the current file to finish safely...";
            Log("Cancel requested by user.");
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!running) return;
            e.Cancel = true;
            if (MessageBox.Show(this, "An export is running. Stop after the current file and close?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                closeAfterRun = true;
                RequestCancel();
            }
        }

        private void SetEditing(bool enabled)
        {
            foreach (Control c in new Control[] { chkDwg, chkPdf, optSample, optProduction, optFolder, optFiles, btnStart })
                c.Enabled = enabled;
            btnCancel.Enabled = !enabled;
            btnStart.Text = enabled ? "START EXPORT" : "EXPORTING...";
            progress.Busy = !enabled;
            UseWaitCursor = false;
        }

        private void LoadOptions()
        {
            chkDwg.Checked = Settings.Get("Dwg", "1") == "1";
            chkPdf.Checked = Settings.Get("Pdf", "0") == "1";
            optProduction.Checked = Settings.Get("Method", "1") == "2";
            optSample.Checked = !optProduction.Checked;
            optFiles.Checked = Settings.Get("Source", "1") == "2";
            optFolder.Checked = !optFiles.Checked;
        }

        private void SaveOptions()
        {
            Settings.Set("Dwg", chkDwg.Checked ? "1" : "0");
            Settings.Set("Pdf", chkPdf.Checked ? "1" : "0");
            Settings.Set("Method", optSample.Checked ? "1" : "2");
            Settings.Set("Source", optFolder.Checked ? "1" : "2");
        }

        private void OpenPath(string path)
        {
            if (string.IsNullOrEmpty(path) || (!File.Exists(path) && !Directory.Exists(path))) return;
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Exclamation); }
        }
    }
}
