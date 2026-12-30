# سطح ۳ — Components (داخل NianExport.exe)

![C3](diagrams/c3-components.png)

## لایه‌ها

### ۱. Presentation (UI)
- **MainForm**: گزینه‌ها، کارت‌های آمار، پیشرفت، Activity؛ `StartRun()` را اجرا و thread کاری را می‌سازد. رابط `IRunMonitor` را پیاده می‌کند.
- **HelpForm**: پنجره راهنما (F1) با عکس خود برنامه.
- **UiKit**: کنترل‌های سفارشی (`ModernButton`، `ModernCheck/Radio`، `CardPanel`، `ModernProgressBar`، `ActivityLog` با اسکرول نرم).
- **AppIcon**: آیکون چندسایزه داخل EXE.

### ۲. Application
- **DwgExporter**: برای هر Drawing، Part مرتبط را پیدا می‌کند و DWG می‌سازد.
- **PdfExporter**: PDF همه شیت‌ها؛ تعداد صفحه PDF را با تعداد شیت‌ها مقایسه می‌کند و در صورت کمبود دوباره تلاش می‌کند.
- **DwgVersionGuard**: قبل از DWG فرمت را روی R2007 می‌گذارد و بعد تنظیم قبلی SOLIDWORKS را برمی‌گرداند.
- **Reports**: گزارش Excel با ClosedXML.
- **RunModel**: `RunRequest`، `StageResult`، `IRunMonitor`، `SessionProvider`.

### ۳. Domain rules
- **Naming**: ضخامت، ساخت نام فایل (`PdfSampleStem`، `CleanFileStem`)، پوشه‌ها.
- **SampleData**: Part داخل Drawing، ورق‌کاری بودن، ضخامت، جنس، وزن؛ یک پیاده‌سازی برای DWG و PDF.
- **ExportHistory / PartsSnapshots**: تعیین «مالک» هر فایل خروجی (جلوگیری از نوشتن دو منبع روی یک خروجی) و نگه‌داری مقادیر Part.
- **SafeReplace**: انتقال فایل تمام‌شده از پوشه موقت به مقصد با تلاش مجدد.

### ۴. SOLIDWORKS integration
- **SwSession**: یک SOLIDWORKS مخفی مخصوص برنامه؛ باز/بستن اسناد؛ تشخیص قطع ارتباط.
- **Com + MessageFilter**: صدا زدن متدها به صورت late-bound و تلاش مجدد وقتی SOLIDWORKS مشغول است.
- **WindowGuard**: پنجره‌های مزاحم **فقط پروسس خود برنامه** را پنهان می‌کند.
- **TypeLibConstants**: مقدار enumها از Type Library (مثل `swDxfFormat_R2007`).

### ۵. Infrastructure
- **Program**: ورود، تک‌نمونه، گزارش خطای غیرمنتظره.
- **Settings**، **Logger**، **DesktopShortcut** (Shell Link API).

## قانون وابستگی
UI به Application وابسته است؛ Application به Domain و Integration. Domain و Integration هیچ‌وقت UI را نمی‌شناسند و فقط از `IRunMonitor` برای خبر دادن استفاده می‌شود. به همین دلیل پروژه‌های تست، بدون UI کامپایل می‌شوند.
