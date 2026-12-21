<div dir="rtl">

## نئوری ۰.۳.۰

- **رفع مشکل جابه‌جایی بین کانفیگ‌ها**: در حالت TUN بعد از عوض‌کردن سرور اتصال برقرار نمی‌شد. حالا هسته قبلی درست بسته می‌شود و سرور جدید وصل می‌شود
- **رفع خطای «Profile not found»**: با آپدیت اشتراک، سرور انتخاب‌شده دیگر گم نمی‌شود و پینگ و پرچم سرورها هم حفظ می‌شود
- **پینگ سریع و دقیق**: پینگ پیش‌فرض «تأخیر واقعی» است. با کلیک راست TCP هم هست. همه سرورها هم‌زمان تست می‌شوند و آدرس تست قابل تغییر است
- **تست سرعت**: دانلود حدود ۲۰ ثانیه‌ای از طریق همان کانفیگ. چیزی روی دیسک ذخیره نمی‌شود
- **اشتراک‌ها**: کارت مرتب برای هر اشتراک، با حجم و روزهای باقی‌مانده. آپدیت خودکار با هر بار اجرا، و بازه آپدیت برای هر اشتراک
- **صفحه اصلی**: کارت سرعت جمع‌وجورتر با نمودار ۳۰ دقیقه اخیر. کارت‌ها مرتب و هم‌اندازه
- **زبان**: فارسی (با فونت وزیر و راست‌به‌چپ)، انگلیسی، روسی و چینی
- **تنظیمات**: دسته جدید «سرورها و تست‌ها» و دکمه بازنشانی تنظیمات. حالت پیش‌فرض برای نصب‌های جدید TUN است
- **پرچم‌ها**: پرچم‌های دایره‌ای جدید. برای سرورهایی که پرچم ندارند، کشور بعد از اتصال تشخیص داده و ذخیره می‌شود
- **حذف نصب**: گزینه اختیاری برای پاک‌کردن همه اطلاعات نئوری
- **مجوز جدید**: کد همچنان در دسترس است. استفاده شخصی آزاد است و فورک غیرتجاری با ذکر منبع مجاز است. استفاده تجاری مجاز نیست. جزئیات در فایل LICENSE

</div>

---

**Neoray 0.3.0**

- **Switching servers works again**: under TUN, picking another server no longer leaves you disconnected. The old core is stopped cleanly before the new one starts.
- **No more "Profile not found"**: refreshing a subscription keeps the selected server, its ping and its flag.
- **Ping**: real delay by default, TCP from the right-click menu. All servers are tested at once, and the test address is configurable.
- **Speed test**: about 20 seconds of download through the server. Nothing is saved to disk.
- **Subscriptions**: a tidy card per subscription with data and days left. Every subscription updates on launch, and each one has its own update interval.
- **Home**: a compact speed card with a 30-minute chart. The tiles keep a fixed, even shape.
- **Languages**: English, Persian (Vazir font, right to left), Russian and Chinese.
- **Settings**: a new "Servers & tests" section and a Reset settings button. New installs default to TUN.
- **Flags**: new round flags. Servers without a flag get one from the country detected after connecting.
- **Uninstall**: an optional box to delete all Neoray data.
- **License**: Neoray is now source-available under a non-commercial license. Personal use is free, and non-commercial forks with credit are allowed. See LICENSE.

Windows 10 (1607+) or 11, x64. The installer is not code-signed yet; SmartScreen may ask you to confirm (More info → Run anyway).

SHA-256 `Neoray-Setup-0.3.0.exe` (same file as `Neoray-Setup.exe`):
```
__SHA256__
```
