<div dir="rtl">

## نیوری ۰.۳.۶

- **برنامه‌ها در مسیریابی**: تب تازه‌ای که در آن مشخص می‌کنی کدام برنامه‌ها از VPN رد نشوند، یا فقط کدام‌ها از آن استفاده کنند (در حالت TUN)
- **کانفیگ JSON**: کانفیگ‌ها و ساب‌های Xray و sing-box را می‌خواند، و هر سرور یا گروه را می‌شود به شکل JSON کپی یا ذخیره کرد
- **شناسه دستگاه (HWID)** برای پنل‌هایی که تعداد دستگاه‌ها را محدود می‌کنند. اگر سقف پر شده باشد برنامه همین را می‌گوید و سرورهایت می‌مانند. از تنظیمات خاموش می‌شود
- **Allow insecure** در ویرایش سرور، برای سرورهایی که گواهی self-signed دارند
- **پینگ گروهی درست شد**: وقتی همه با هم تست می‌شدند عددها بی‌خودی بالای ۱۰۰۰ می‌رفت
- منوها دیگر موقع باز شدن چشمک نمی‌زنند و متنشان بیرون نمی‌زند

</div>

---

**Neoray 0.3.6**

- **Programs in Routing**: a new tab where you choose which programs skip the VPN, or which are the only ones to use it (TUN mode).
- **JSON configs**: reads Xray and sing-box configs and subscriptions, and copies or saves any server or group as JSON.
- **Device ID (HWID)** for panels that limit how many devices use a subscription. If the limit is reached the app says so and your servers stay. You can turn it off in Settings.
- **Allow insecure** in Edit server, for servers with a self-signed certificate.
- **Group ping fixed**: testing everything at once no longer pushes the numbers above 1000.
- Menus no longer flicker when they open, and their text no longer gets cut.

For panel owners: the app now sends its real version as User-Agent (`Neoray/0.3.6`); the rule `^[Nn]eoray/` matches old and new versions.

Windows 10 (1607+) or 11, x64. The installer is not code-signed yet; SmartScreen may ask you to confirm (More info → Run anyway).

SHA-256 `Neoray-Setup-0.3.6.exe` (same file as `Neoray-Setup.exe`):
```
__SHA256__
```
