using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace NianExport
{
    /// <summary>
    /// Help window (Persian, right-to-left). The picture of the program is taken from the running main window
    /// when Help is opened, so it always matches the real program. The window is not modal: it can stay
    /// open while an export is running.
    /// </summary>
    internal sealed class HelpForm : Form
    {
        private static readonly Color TextColor = Color.FromArgb(15, 23, 42);
        private static readonly Color HeadingColor = Color.FromArgb(15, 98, 254);
        private static readonly Color MutedColor = Color.FromArgb(71, 85, 105);
        private static readonly Color NoteColor = Color.FromArgb(180, 83, 9);

        private readonly FlowLayoutPanel flow = new FlowLayoutPanel();
        private readonly Button btnClose = new Button();
        private readonly Image picture;

        public HelpForm(Image mainWindowPicture)
        {
            picture = mainWindowPicture;

            Text = "Nian Export - Help";
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Font = new Font("Segoe UI", 10F);
            BackColor = Color.White;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(860, 700);
            MinimumSize = new Size(560, 420);
            Icon = AppIcon.Load();
            ShowInTaskbar = false;

            var panBottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Color.FromArgb(244, 246, 249) };
            btnClose.Text = "Close";
            btnClose.SetBounds(0, 10, 110, 32);
            btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnClose.FlatStyle = FlatStyle.Flat;
            btnClose.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnClose.BackColor = Color.White;
            btnClose.Click += (s, e) => Close();
            panBottom.Controls.Add(btnClose);
            panBottom.Resize += (s, e) => btnClose.Left = panBottom.ClientSize.Width - btnClose.Width - 16;
            CancelButton = btnClose;

            flow.Dock = DockStyle.Fill;
            flow.FlowDirection = FlowDirection.TopDown;
            flow.WrapContents = false;
            flow.AutoScroll = true;
            flow.Padding = new Padding(28, 18, 12, 18);
            flow.AutoScrollMargin = new Size(0, 30);
            flow.BackColor = Color.White;

            Controls.Add(flow);
            Controls.Add(panBottom);

            BuildContent();

            Shown += (s, e) => { Relayout(); btnClose.Left = panBottom.ClientSize.Width - btnClose.Width - 16; };
            Resize += (s, e) => Relayout();
        }

        // ------------------------------------------------------------------ content

        private void BuildContent()
        {
            AddText("Nian Export", 22F, FontStyle.Bold, HeadingColor, center: true, rtl: false, top: 0);
            AddText("برنامه مستقل خروجی DWG و PDF از SOLIDWORKS - راهنما", 12F, FontStyle.Bold, TextColor, center: true, rtl: true, top: 0);

            var box = new PictureBox
            {
                Image = picture,
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                Margin = new Padding(0, 10, 0, 10),
                Visible = picture != null
            };
            flow.Controls.Add(box);
            if (picture == null)
                AddText("(تصویر برنامه در این لحظه قابل تهیه نبود.)", 9F, FontStyle.Regular, MutedColor, center: true, rtl: true, top: 0);

            AddHeading("اجرا");
            AddText("1- نوع خروجی (PDF / DWG / هر دو)، روش نام‌گذاری (Sample / Production) و نوع ورودی (پوشه / فایل) را انتخاب و START EXPORT را بزنید. " +
                    "پس از آن پنجره‌ای با عنوان Select folder for DWG and PDF export برای انتخاب فایل یا پوشه مورد نظر باز خواهد شد. " +
                    "با انجام این انتخاب، فرآیند تهیه فایل خروجی آغاز خواهد شد.");
            AddText("2- برنامه همیشه یک SOLIDWORKS مخفی مخصوص خودش را اجرا می‌کند و در پایان آن را می‌بندد (شروع آن ممکن است یک دقیقه طول بکشد). " +
                    "SOLIDWORKS خود شما هیچ‌وقت لمس، مخفی یا بسته نمی‌شود.");

            AddHeading("پیش‌نیازها");
            AddText("• Windows 10 یا 11 (64 بیتی)");
            AddText("• SOLIDWORKS 2018 یا جدیدتر، نصب‌شده و دارای لایسنس");
            AddText("• چاپگر «Microsoft Print To PDF» (برای خروجی PDF)");
            AddText("• نصب Microsoft Excel لازم نیست. فایل‌های xlsx مستقیماً ساخته می‌شوند.");

            AddHeading("قوانین نام‌گذاری Sample");
            AddText("فایل خروجی برای DWG و PDF یکسان و بر اساس روتین زیر نام‌گذاری می‌شود:");
            AddText("• ضخامت", gap: 0);
            AddText("• جنس", gap: 0);
            AddText("• نام فایل", gap: 0);
            AddText("• وزن");
            AddText("در این روش خروجی قطعات Sheet Metal، در پوشه‌های جداگانه بر اساس ضخامت ورق استفاده‌شده و خروجی نقشه‌های مونتاژی در پوشه‌ای به نام Layout ذخیره خواهد شد. " +
                    "فایل‌هایی که دارای مشخصات کامل و مورد نیاز برنامه نباشند به پوشه‌ای به نام Others منتقل خواهند شد.");

            AddHeading("قانون نام‌گذاری Production");
            AddText("Revision و Doc Number: از Drawing");

            AddText("نتیجه هر مرحله در یک پیام خلاصه نمایش داده می‌شود. جزئیات کامل در گزارش Excel و Log است.", top: 12);
            AddText("نکته: استفاده از خروجی‌های این برنامه منوط به تکمیل بودن مشخصه‌های مورد نیاز در تب Custom از پنجره Summary Information می‌باشد. " +
                    "این پنجره از مسیر File > Properties در دسترس خواهد بود.", color: NoteColor, style: FontStyle.Bold);

            // Empty space at the end: the scroll area of a FlowLayoutPanel does not count the last control's
            // bottom margin, which cut off the last sentence. This keeps all of it reachable.
            flow.Controls.Add(new Panel { Width = 10, Height = 70, Margin = new Padding(0) });
        }

        private void AddHeading(string text)
        {
            AddText(text, 13F, FontStyle.Bold, HeadingColor, center: false, rtl: true, top: 14);
        }

        private void AddText(string text, float size = 10.5F, FontStyle style = FontStyle.Regular, Color? color = null,
                             bool center = false, bool rtl = true, int top = 0, int gap = 6)
        {
            flow.Controls.Add(new Label
            {
                Text = text,
                AutoSize = false,
                UseMnemonic = false,
                Font = new Font("Segoe UI", size, style),
                ForeColor = color ?? TextColor,
                RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No,
                TextAlign = center ? ContentAlignment.TopCenter : ContentAlignment.TopLeft,
                Margin = new Padding(0, top, 0, gap)
            });
        }

        // ------------------------------------------------------------------ layout

        private void Relayout()
        {
            int width = flow.ClientSize.Width - flow.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth;
            if (width < 200) width = 200;

            flow.SuspendLayout();
            foreach (Control control in flow.Controls)
            {
                if (control is Label label)
                {
                    Size preferred = label.GetPreferredSize(new Size(width, 0));
                    label.Size = new Size(width, preferred.Height + 2);
                }
                else if (control is PictureBox box && box.Image != null)
                {
                    int w = Math.Min(width, box.Image.Width);
                    int h = (int)Math.Round((double)w * box.Image.Height / box.Image.Width);
                    box.Size = new Size(w, h);
                    box.Margin = new Padding(Math.Max(0, (width - w) / 2), 10, 0, 10);
                }
            }
            flow.ResumeLayout(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) picture?.Dispose();
            base.Dispose(disposing);
        }
    }
}
