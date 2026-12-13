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
        private static readonly Color PrimaryBlue = Color.FromArgb(15, 98, 254);
        private static readonly Color DarkSidebar = Color.FromArgb(24, 28, 36);
        private static readonly Color SidebarText = Color.FromArgb(226, 232, 240);
        private static readonly Color CardBg = Color.FromArgb(244, 246, 249);
        private static readonly Color SuccessGreen = Color.FromArgb(22, 163, 74);
        private static readonly Color DangerRed = Color.FromArgb(220, 38, 38);
        private static readonly Color SkipAmber = Color.FromArgb(217, 119, 6);

        // Sidebar controls
        private readonly Panel panSidebar = new Panel();
        private readonly CheckBox chkDwg = new CheckBox();
        private readonly CheckBox chkPdf = new CheckBox();
        private readonly RadioButton optSample = new RadioButton();
        private readonly RadioButton optProduction = new RadioButton();
        private readonly RadioButton optFolder = new RadioButton();
        private readonly RadioButton optFiles = new RadioButton();
        private readonly Button btnStart = new Button();
        private readonly Button btnCancel = new Button();
        private readonly Button btnHelp = new Button();
        private HelpForm helpForm;

        // Dashboard metric cards
        private readonly Label lblValTotal = new Label();
        private readonly Label lblValSuccess = new Label();
        private readonly Label lblValFailed = new Label();
        private readonly Label lblValSkipped = new Label();

        // Progress & activity log
        private readonly Label lblStage = new Label();
        private readonly Label lblCurrent = new Label();
        private readonly ProgressBar progress = new ProgressBar();
        private readonly ListBox history = new ListBox();

        // Footer quick actions
        private readonly Button btnOpenOutput = new Button();
        private readonly Button btnOpenReport = new Button();
        private readonly Button btnOpenLog = new Button();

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
            BackColor = Color.White;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1020, 660);
            MinimumSize = new Size(920, 600);
            Icon = AppIcon.Load();

            InitializeLayout();
            LoadOptions();
        }

        private void InitializeLayout()
        {
            // ================= 1. LEFT SIDEBAR =================
            panSidebar.Dock = DockStyle.Left;
            panSidebar.Width = 270;
            panSidebar.BackColor = DarkSidebar;
            panSidebar.Padding = new Padding(16);

            var lblTitle = new Label
            {
                Text = "NIAN EXPORT",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = Color.White,
                Dock = DockStyle.Top,
                Height = 30
            };

            var lblHint = new Label
            {
                Text = "Uses its own hidden SOLIDWORKS. Your open SOLIDWORKS is not touched.",
                Font = new Font("Segoe UI", 8F),
                ForeColor = Color.FromArgb(148, 163, 184),
                Dock = DockStyle.Top,
                Height = 34
            };

            // Group 1: Output Format
            var panFormat = CreateGroupPanel(82);
            AddGroupTitle(panFormat, "OUTPUT FORMAT");
            chkDwg.Text = "DWG (SLDPRT / SLDDRW)";
            chkDwg.ForeColor = SidebarText;
            chkDwg.SetBounds(8, 22, 220, 22);
            chkPdf.Text = "PDF (SLDDRW Drawings)";
            chkPdf.ForeColor = SidebarText;
            chkPdf.SetBounds(8, 48, 220, 22);
            panFormat.Controls.AddRange(new Control[] { chkDwg, chkPdf });

            // Group 2: Naming Method (Separate container)
            var panNaming = CreateGroupPanel(82);
            AddGroupTitle(panNaming, "NAMING METHOD");
            optSample.Text = "Sample Naming";
            optSample.ForeColor = SidebarText;
            optSample.SetBounds(8, 22, 220, 22);
            optProduction.Text = "Production Naming";
            optProduction.ForeColor = SidebarText;
            optProduction.SetBounds(8, 48, 220, 22);
            panNaming.Controls.AddRange(new Control[] { optSample, optProduction });

            // Group 3: Input Source (Separate container)
            var panSource = CreateGroupPanel(82);
            AddGroupTitle(panSource, "INPUT SOURCE");
            optFolder.Text = "Select Folder";
            optFolder.ForeColor = SidebarText;
            optFolder.SetBounds(8, 22, 220, 22);
            optFiles.Text = "Select Files";
            optFiles.ForeColor = SidebarText;
            optFiles.SetBounds(8, 48, 220, 22);
            panSource.Controls.AddRange(new Control[] { optFolder, optFiles });

            // Bottom Action Buttons
            var panActions = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 138,
                BackColor = DarkSidebar
            };

            btnStart.Text = "START EXPORT";
            btnStart.SetBounds(0, 0, 238, 42);
            btnStart.BackColor = PrimaryBlue;
            btnStart.ForeColor = Color.White;
            btnStart.FlatStyle = FlatStyle.Flat;
            btnStart.FlatAppearance.BorderSize = 0;
            btnStart.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            btnStart.Cursor = Cursors.Hand;
            AcceptButton = btnStart;

            btnCancel.Text = "CANCEL";
            btnCancel.SetBounds(0, 50, 238, 36);
            btnCancel.BackColor = Color.FromArgb(45, 52, 64);
            btnCancel.ForeColor = SidebarText;
            btnCancel.FlatStyle = FlatStyle.Flat;
            btnCancel.FlatAppearance.BorderSize = 0;
            btnCancel.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            btnCancel.Cursor = Cursors.Hand;
            btnCancel.Enabled = false;

            btnHelp.Text = "HELP  (F1)";
            btnHelp.SetBounds(0, 94, 238, 36);
            btnHelp.BackColor = Color.FromArgb(32, 37, 48);
            btnHelp.ForeColor = SidebarText;
            btnHelp.FlatStyle = FlatStyle.Flat;
            btnHelp.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
            btnHelp.FlatAppearance.BorderSize = 1;
            btnHelp.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            btnHelp.Cursor = Cursors.Hand;

            panActions.Controls.AddRange(new Control[] { btnStart, btnCancel, btnHelp });

            var spacer3 = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = DarkSidebar };
            var spacer2 = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = DarkSidebar };
            var spacer1 = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = DarkSidebar };

            panSidebar.Controls.AddRange(new Control[]
            {
                panActions,
                panSource, spacer3,
                panNaming, spacer2,
                panFormat, spacer1,
                lblHint,
                lblTitle
            });

            // ================= 2. MAIN DASHBOARD =================
            var panMain = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(20),
                BackColor = Color.White
            };

            var panCards = new Panel
            {
                Dock = DockStyle.Top,
                Height = 84,
                BackColor = Color.White
            };

            var cardTotal = CreateMetricCard("Total Items", lblValTotal, PrimaryBlue);
            cardTotal.Location = new Point(0, 0);
            var cardOk = CreateMetricCard("Successful", lblValSuccess, SuccessGreen);
            cardOk.Location = new Point(176, 0);
            var cardSkip = CreateMetricCard("Skipped", lblValSkipped, SkipAmber);
            cardSkip.Location = new Point(352, 0);
            var cardFail = CreateMetricCard("Failed", lblValFailed, DangerRed);
            cardFail.Location = new Point(528, 0);
            panCards.Controls.AddRange(new Control[] { cardTotal, cardOk, cardSkip, cardFail });

            var panProgress = new Panel
            {
                Dock = DockStyle.Top,
                Height = 84,
                Padding = new Padding(0, 10, 0, 6),
                BackColor = Color.White
            };

            lblStage.Text = "Ready. Choose your options and press Start Export.";
            lblStage.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);
            lblStage.ForeColor = Color.FromArgb(15, 23, 42);
            lblStage.SetBounds(0, 8, 700, 22);
            lblStage.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            lblCurrent.Text = "";
            lblCurrent.ForeColor = Color.FromArgb(71, 85, 105);
            lblCurrent.SetBounds(0, 32, 700, 20);
            lblCurrent.AutoEllipsis = true;
            lblCurrent.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            var panProgressFrame = new Panel
            {
                BackColor = Color.FromArgb(203, 213, 225),
                Padding = new Padding(1),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            panProgressFrame.SetBounds(0, 56, 700, 20);

            progress.Dock = DockStyle.Fill;
            progress.Minimum = 0;
            progress.Maximum = 1000;
            progress.Style = ProgressBarStyle.Continuous;
            panProgressFrame.Controls.Add(progress);

            panProgress.Controls.AddRange(new Control[] { lblStage, lblCurrent, panProgressFrame });

            var panBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 44,
                Padding = new Padding(0, 10, 0, 0),
                BackColor = Color.White
            };

            ConfigureBottomButton(btnOpenOutput, "Open Output Folder", 0);
            ConfigureBottomButton(btnOpenReport, "Open Last Excel Report", 184);
            ConfigureBottomButton(btnOpenLog, "Open Log", 378);
            btnOpenOutput.Visible = btnOpenReport.Visible = false;
            panBottom.Controls.AddRange(new Control[] { btnOpenOutput, btnOpenReport, btnOpenLog });

            var panLogWrap = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 8, 0, 0),
                BackColor = Color.White
            };

            history.Dock = DockStyle.Fill;
            history.BackColor = CardBg;
            history.BorderStyle = BorderStyle.FixedSingle;
            history.HorizontalScrollbar = true;
            history.IntegralHeight = false;
            history.Font = new Font("Consolas", 9.5F);
            panLogWrap.Controls.Add(history);

            panMain.Controls.AddRange(new Control[] { panLogWrap, panBottom, panProgress, panCards });

            Controls.Add(panMain);
            Controls.Add(panSidebar);

            void SyncProgressWidth()
            {
                int w = Math.Max(100, panProgress.ClientSize.Width);
                panProgressFrame.Width = w;
                lblStage.Width = w;
                lblCurrent.Width = w;
            }

            Shown += (s, e) => SyncProgressWidth();
            Resize += (s, e) => SyncProgressWidth();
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

        private Panel CreateGroupPanel(int height)
        {
            return new Panel
            {
                Dock = DockStyle.Top,
                Height = height,
                BackColor = Color.FromArgb(32, 37, 48),
                Padding = new Padding(6)
            };
        }

        private void AddGroupTitle(Panel parent, string text)
        {
            var lbl = new Label
            {
                Text = text,
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 7.5F, FontStyle.Bold)
            };
            lbl.SetBounds(8, 5, 220, 15);
            parent.Controls.Add(lbl);
        }

        private Panel CreateMetricCard(string title, Label valLabel, Color accent)
        {
            var card = new Panel
            {
                Size = new Size(168, 78),
                BackColor = CardBg
            };

            var bar = new Panel { Dock = DockStyle.Left, Width = 5, BackColor = accent };
            var lblT = new Label
            {
                Text = title,
                ForeColor = Color.FromArgb(100, 116, 139),
                Location = new Point(14, 10),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F)
            };
            valLabel.Text = "0";
            valLabel.Font = new Font("Segoe UI", 16F, FontStyle.Bold);
            valLabel.ForeColor = Color.FromArgb(15, 23, 42);
            valLabel.Location = new Point(12, 32);
            valLabel.AutoSize = true;

            card.Controls.AddRange(new Control[] { bar, lblT, valLabel });
            return card;
        }

        private void ConfigureBottomButton(Button btn, string text, int left)
        {
            btn.Text = text;
            btn.SetBounds(left, 2, 174, 32);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btn.BackColor = Color.White;
            btn.ForeColor = Color.FromArgb(30, 41, 59);
            btn.Font = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            btn.Cursor = Cursors.Hand;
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
            history.Items.Clear();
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
                history.Items.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] INTERRUPTED | " + currentPath + " | " + fatal.Split('\n')[0].Trim());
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
            history.Items.Add("---- " + title + " (" + stageTotal + ") ----");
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
            history.Items.Add("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + result + " | " + currentPath);
            history.TopIndex = Math.Max(0, history.Items.Count - 1);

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
            btnStart.BackColor = enabled ? PrimaryBlue : Color.FromArgb(100, 116, 139);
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
