# جریان اجرا (Dynamic view)

![Sequence](diagrams/sequence-export.png)

## خلاصه
1. کاربر گزینه‌ها را انتخاب و **START EXPORT** را می‌زند؛ `MainForm` ورودی‌ها را بررسی و گزینه‌ها را در Registry ذخیره می‌کند.
2. یک thread کاری (STA) شروع می‌شود و `SessionProvider` یک SOLIDWORKS مخفی راه می‌اندازد.
3. اگر DWG انتخاب شده: فرمت R2007 اعمال → برای هر Drawing: باز کردن، پیدا کردن Part، خواندن خواص، `SaveAs` در پوشه موقت → انتقال به مقصد → فرمت قبلی برگردانده می‌شود → گزارش Excel.
4. اگر PDF انتخاب شده و لغو نشده: برای هر Drawing: شمارش شیت‌ها → `PrintOut4` → شمارش صفحه‌های PDF (اگر کمتر بود دوباره تلاش) → انتقال به مقصد → گزارش Excel.
5. اسناد بسته می‌شوند، SOLIDWORKS مخفی بسته می‌شود (`ExitApp`) و خلاصه به UI برمی‌گردد.

## حالت‌های خاص
- **لغو (Cancel)**: بعد از مرحله DWG اگر لغو شده باشد PDF اجرا نمی‌شود.
- **قطع ارتباط SOLIDWORKS**: `SwSession.IsConnectionLost` تشخیص می‌دهد؛ `SessionProvider.Restart()` نشست جدید می‌سازد یا از کاربر می‌پرسد.
- **فایل‌های قفل/موقت** SOLIDWORKS (`~$...`) نادیده گرفته می‌شوند.
- **تغییر نکرده**: اگر خروجی قبلاً وجود دارد و منبع عوض نشده، رد می‌شود (`Skipped - unchanged output already exists`).
