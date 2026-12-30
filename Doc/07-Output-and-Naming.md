# ساختار خروجی و قوانین نام‌گذاری

![Output](diagrams/output-layout.png)

## Sample
- پوشه بر اساس **ضخامت**: `Th=<ضخامت>`
- `Layout`: ضخامت معتبر نیست یا Drawing بدون Part است
- `Others`: Part ورق‌کاری (Sheet Metal) ندارد
- نام فایل از ضخامت، جنس، نام فایل و وزن ساخته می‌شود.
- **همه Drawingها خروجی می‌گیرند.** نام فایل‌هایی که فقط در خط تیره فرق دارند (`a`، `a-`، `a -`) با هم یکی حساب نمی‌شوند (`PdfSampleStem` نام را دست‌نخورده نگه می‌دارد).

## Production
- نام: `<Doc Number> - <Revision>` (از Drawing)
- DWG: Part بدون ورق‌کاری در `Others`
- **PDF: شرط Sheet Metal و پوشه Others ندارد**؛ همه مستقیم در `PDFs/Production`

## فایل‌های کمکی کنار خروجی
- `Excel Reports/Detailed Reports/*.xlsx` — گزارش هر اجرا
- `_Nian_DWG_ExportHistory.tsv` (و `.parts-v2.tsv`) — خروجی ← منبع، تا دو فایل روی یک خروجی نوشته نشوند
