<div dir="rtl">

## نئوری ۰.۲.۳

- **کانفیگ قفل‌شده به‌صورت فایل (‎.neoray)**: در صفحه‌ی سرورها روی **Lock & share** بزنید و **Save .neoray file** را انتخاب کنید. فایلی ساخته می‌شود که فقط نئوری بازش می‌کند؛ آدرس، UUID، پورت و هیچ تنظیمی دیده یا ویرایش نمی‌شود و دوباره هم قابل اشتراک نیست
- **همه‌ی نوع کانفیگ‌ها**: V2Ray (VLESS، VMess، Trojan، Shadowsocks، Hysteria2، TUIC…)، WireGuard و OpenVPN (کل فایل ‎.ovpn با گواهی‌ها داخل قفل می‌رود)
- **یک گروه کامل در یک فایل**: با گزینه‌ی **Whole group** همه‌ی سرورهای یک گروه در یک فایل قفل می‌شوند
- **رمز و تاریخ انقضا** اختیاری است (۱ روز تا ۱ سال یا بدون انقضا)؛ برای محافظت واقعی رمز بگذارید و جدا بفرستید
- **باز کردن با دابل‌کلیک**: فایل ‎.neoray را دابل‌کلیک کنید، روی پنجره بکشید یا از Add → Choose a file انتخاب کنید؛ اگر نئوری باز باشد، فایل به همان پنجره می‌رود
- لینک‌های `neoray://` و `hmray://` هم حالا مستقیم در نئوری باز می‌شوند
- لینک قفل‌شده (Copy as link) هنوز هست، برای جاهایی که فایل نمی‌گیرند

</div>

---

**Neoray 0.2.3**

- **Locked configs as files (`.neoray`)**: Servers → **Lock & share** → **Save .neoray file**. Only Neoray opens it; the address, UUID, port and settings stay hidden, can't be edited and can't be shared again.
- **Every kind of config**: V2Ray/Xray (VLESS, VMess, Trojan, Shadowsocks, Hysteria2, TUIC…), WireGuard and OpenVPN (the whole `.ovpn`, certificates included, goes inside the lock).
- **A whole group in one file**: turn on **Whole group** to lock every server of a group together.
- **Optional password and expiry** (1 day to 1 year, or never). Use a password for real protection and send it separately.
- **Double-click to open**: double-click a `.neoray` file, drop it on the window, or pick it in Add → Choose a file. If Neoray is already open, the file goes to that window.
- `neoray://` and `hmray://` links now open straight in Neoray.
- **Copy as link** is still there for chats that don't take files. File format: [docs/LOCKED-FILE.md](https://github.com/neoauroraproject/neoray/blob/main/docs/LOCKED-FILE.md).

Windows 10 (1607+) or 11, x64. The installer is not code-signed yet; SmartScreen may ask you to confirm (More info → Run anyway).

SHA-256 `Neoray-Setup-0.2.3.exe` (same file as `Neoray-Setup.exe`):
```
__SHA256__
```
