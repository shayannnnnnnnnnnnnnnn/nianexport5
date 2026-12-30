# سطح ۲ — Containers

![C2](diagrams/c2-containers.png)

## بخش‌های اجرایی

| Container | فناوری | توضیح |
|---|---|---|
| **WinForms UI** | .NET 8، thread اصلی | `MainForm`، `HelpForm`، `UiKit`. گزینه‌ها، پیشرفت، Activity، دکمه‌ها |
| **Export Engine** | .NET 8، thread جدا (STA) | `DwgExporter`، `PdfExporter`، قوانین نام‌گذاری، گزارش. UI را قفل نمی‌کند |
| **SOLIDWORKS مخفی** | پروسس جدا | توسط برنامه راه‌اندازی و بسته می‌شود؛ COM (IDispatch) |

هر دو بخش اول در **یک فایل EXE** (self-contained، تک‌فایل، win-x64) هستند.

## محل‌های ذخیره داده

| محل | محتوا |
|---|---|
| Registry (`HKCU\Software\Nian\NianExport`) | گزینه‌های آخر |
| Registry (`...\NianSolidWorksExport\Paths`) | پوشه‌های آخر؛ همان محل ماکروهای VBA، پس هر دو یک پوشه را به یاد دارند |
| `%LocalAppData%\NianExport\Logs` | فایل لاگ هر اجرا (۳۰ فایل آخر نگه داشته می‌شود) |
| `%TEMP%\NianExport\Dwg` و `\Print` | پوشه موقت؛ DWG و PDF اول اینجا ساخته و بعد به مقصد منتقل می‌شوند |
| پوشه خروجی کنار فایل‌های ورودی | `DWG/`، `PDFs/`، گزارش‌های Excel، فایل‌های history (`.tsv`) |
| Desktop | میان‌بر `Nian Export.lnk` (هنگام شروع ساخته یا به‌روز می‌شود) |

## ارتباط بین UI و Engine
UI یک `RunRequest` (DWG؟ PDF؟ روش نام‌گذاری؟ پوشه یا فایل‌ها؟) می‌سازد و thread کاری را شروع می‌کند. Engine از طریق رابط `IRunMonitor` پیشرفت، لاگ و سؤال (مثلاً «دوباره تلاش شود؟») را به UI برمی‌گرداند.

## یک‌بار اجرا در لحظه
`Program` با Mutex (`Local\NianExport_SingleInstance`) فقط یک نمونه را اجازه می‌دهد.
