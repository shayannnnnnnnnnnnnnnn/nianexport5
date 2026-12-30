# استقرار (Deployment)

![Deployment](diagrams/deployment.png)

## ساخت
فایل `.github/workflows/build.yml`:
- اجرا روی `windows-latest` با .NET 8 SDK
- دستور: `dotnet publish source/src/NianExport.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`
- خروجی: Artifact با نام `NianExport_v2.2` شامل `NianExport.exe` و `README_FA.txt`
- راه‌انداز: Push به شاخه `main` یا اجرای دستی (**Run workflow**)

نیازی به نصب .NET روی کامپیوتر مقصد نیست (self-contained).

## پیش‌نیازهای کامپیوتر مقصد
- ویندوز ۶۴ بیتی
- SOLIDWORKS نصب‌شده (COM: `SldWorks.Application`)
- چاپگر **Microsoft Print To PDF** فعال (فقط برای خروجی PDF)

## چیزهای ساخته‌شده هنگام اجرا
میان‌بر دسکتاپ، پوشه لاگ در `%LocalAppData%\NianExport`، پوشه‌های موقت در `%TEMP%\NianExport` (هنگام شروع پاک‌سازی می‌شوند).
