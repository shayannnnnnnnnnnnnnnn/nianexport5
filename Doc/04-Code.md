# سطح ۴ — Code (کلاس‌های اصلی)

![C4](diagrams/c4-code.png)

## کلاس‌های کلیدی

| کلاس | مسئولیت |
|---|---|
| `RunRequest` | ورودی یک اجرا: `Dwg`، `Pdf`، `Method` (Sample/Production)، `Source` (Folder/Files)، `Folder`، `Files` |
| `StageResult` | نتیجه یک مرحله (DWG یا PDF): تعداد موفق/خطا، پیام‌ها، مسیر گزارش، خلاصه برای کاربر |
| `SwSession` | مالک SOLIDWORKS مخفی؛ `OpenDocument`، `GetOrOpen`، بستن اسناد خودش، `Abandon` |
| `DwgExporter.Run()` | ورودی `.slddrw` → Part → ذخیره DWG (R2007) → `Layout/Others/Th=...` |
| `PdfExporter.Run()` | `PrintOut4` با Microsoft Print To PDF → بررسی تعداد صفحه |
| `Naming` | قوانین نام فایل و ضخامت |
| `SampleData` | خواندن ضخامت/جنس/وزن/ورق‌کاری از Part |
| `ExportHistory` | فایل `_Nian_*_ExportHistory.tsv` (خروجی ← منبع) |

## تست‌ها
- `source/tests/Tests.cs`: تست واحد قوانین نام‌گذاری (مثلاً `a`، `a-`، `a--b`).
- `source/tests/Integration/`: تست یکپارچه با `FakeSolidWorks` (بدون نیاز به SOLIDWORKS واقعی).

این تست‌ها در GitHub Actions اجرا نمی‌شوند؛ workflow فقط `publish` می‌کند. اجرای تست‌ها جدا (`dotnet test`) لازم است.
