# مستندات معماری Nian Export (مدل C4)

برنامه **Nian Export** (نسخه 2.2، شرکت Nian Electronics) یک برنامه ویندوزی مستقل است که از فایل‌های SOLIDWORKS خروجی **DWG** (فرمت AutoCAD 2007)، **PDF** و **گزارش Excel** می‌گیرد.

این پوشه معماری برنامه را با روش **C4** (Context، Container، Component، Code) توضیح می‌دهد.

> **نکته صادقانه:** این مستندات از روی خواندن کد منبع نوشته شده‌اند. برنامه هنوز در محیط تولید این مستندات کامپایل یا با SOLIDWORKS واقعی تست نشده است. اگر بخشی با رفتار واقعی برنامه فرق داشت، کد مرجع است.

## فهرست

| فایل | سطح C4 | موضوع |
|---|---|---|
| [01-Context.md](01-Context.md) | سطح ۱ | برنامه، کاربر و سیستم‌های بیرونی |
| [02-Containers.md](02-Containers.md) | سطح ۲ | بخش‌های اجرایی و محل ذخیره داده |
| [03-Components.md](03-Components.md) | سطح ۳ | اجزای داخل EXE و ارتباط‌شان |
| [04-Code.md](04-Code.md) | سطح ۴ | کلاس‌های اصلی |
| [05-Flows.md](05-Flows.md) | پویا | مراحل یک اجرای کامل (Sequence) |
| [06-Deployment.md](06-Deployment.md) | استقرار | ساخت EXE با GitHub Actions و اجرا روی ویندوز |
| [07-Output-and-Naming.md](07-Output-and-Naming.md) | داده | ساختار پوشه خروجی و قوانین نام‌گذاری |
| [08-Decisions.md](08-Decisions.md) | تصمیم‌ها | چرا این‌طور طراحی شده |

عکس‌ها در [diagrams/](diagrams) هستند: هر دیاگرام به صورت `.png` (برای Word و گزارش)، `.svg` (برای بزرگ‌نمایی) و `.mmd` (سورس Mermaid برای ویرایش) موجود است.

## یک نگاه سریع

![Containers](diagrams/c2-containers.png)

## ویرایش دیاگرام‌ها

سورس هر دیاگرام فایل `.mmd` است (Mermaid). برای ساخت دوباره عکس:

```
mmdc -i diagrams/c3-components.mmd -o diagrams/c3-components.png -s 2 -b white
```

یا متن فایل را در https://mermaid.live بچسبانید و عکس را دانلود کنید.
