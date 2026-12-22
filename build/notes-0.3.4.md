<div dir="rtl">

## نیوری ۰.۳.۴

- **دیگر خودبه‌خود قطع نمی‌ماند**: اگر هسته بسته شود، سرور جواب ندهد یا شبکه عوض شود (وای‌فای، کابل، بیدار شدن از خواب)، نیوری خودش دوباره وصل می‌شود. تا وقتی خودت «قطع» نزنی، با فاصله‌های کوتاه دوباره تلاش می‌کند و اگر اینترنت نباشد منتظر برگشتنش می‌ماند
- **در همه حالت‌ها**: این بررسی حالا در حالت دستی هم هست، نه فقط هوشمند و گیمینگ. در هوشمند و گیمینگ اگر سرور جواب ندهد، سرور بعدی امتحان می‌شود
- **صفحه اصلی** در این مدت «در حال اتصال دوباره…»، علت و زمان تلاش بعدی را نشان می‌دهد. با زدن دکمه، تلاش‌ها لغو می‌شود
- **کیل‌سوییچ پیش‌فرض خاموش است** (برای نصب‌های قبلی هم یک بار خاموش می‌شود). کاشی آن در صفحه اصلی است و با یک کلیک روشن می‌شود
- **قطع کردن دستی** دیگر به اشتباه «خطای اتصال» ثبت نمی‌شود و علت هر قطعی واقعی در لاگ نوشته می‌شود

</div>

---

**Neoray 0.3.4**

- **Stays connected**: when the core stops, the server stops answering, or the network changes (Wi-Fi, cable, waking from sleep), Neoray reconnects on its own. It keeps trying, a little less often each time, until you press Disconnect, and waits for the network when there is none.
- **Every profile**: the check now runs in Manual too, not only Smart and Gaming. Smart and Gaming move to the next server when the current one stops answering.
- **Home** shows "Reconnecting…", the reason and when the next try is. Press the button to stop trying.
- **Kill switch is off by default** (and turned off once on existing installs). Its tile on Home turns it on with one click.
- **Disconnecting yourself** is no longer logged as a connection error, and the log now says why a real drop happened.

Windows 10 (1607+) or 11, x64. The installer is not code-signed yet; SmartScreen may ask you to confirm (More info → Run anyway).

SHA-256 `Neoray-Setup-0.3.4.exe` (same file as `Neoray-Setup.exe`):
```
__SHA256__
```
