<div dir="rtl">

## نئوری ۰.۲.۴

- **انتخاب سرور بدون رفتن به صفحه‌ی اصلی**: در صفحه‌ی سرورها، کلیک روی یک سرور فقط آن را انتخاب می‌کند و جزئیاتش را کنار صفحه نشان می‌دهد تا پینگ، تست سرعت، ویرایش یا اشتراکش کنید. اگر وصل باشید، اتصال عوض نمی‌شود
- **دکمه‌ی اتصال کنار هر سرور**: آیکون پاور جلوی هر سرور: اتصال، رفتن به این سرور یا قطع اتصال، بدون ترک صفحه‌ی سرورها
- **L2TP با IPsec کامل**: کلید مشترک (PSK) یا گواهی، روش ورود (MS-CHAP v2، CHAP، PAP) و سطح رمزنگاری
- **NAT-T با یک کلیک**: برای سرورهای L2TP پشت NAT (خطای 809)، در ویرایش سرور روی **Allow NAT-T** بزنید
- **وارد کردن دستی سرور**: در Add روی **Enter details by hand** بزنید و سرور L2TP، IKEv2، SSTP یا PPTP را با آدرس، نام کاربری، رمز و کلید اضافه کنید
- سرویس‌های IPsec ویندوز قبل از اتصال روشن می‌شوند و پیام خطاهای L2TP و IPsec روشن‌تر شده است
- **OpenVPN**: اگر فایل ‎.ovpn نام کاربری بخواهد و وارد نشده باشد، به‌جای «رمز اشتباه است» همین را می‌گوید

</div>

---

**Neoray 0.2.4**

- **Pick a server without leaving the list**: on Servers, clicking a server only opens it in the details panel (ping, speed test, edit, share). It no longer jumps to Home or switches a live connection.
- **Connect button on every server**: a power icon on each row connects, switches the connection to that server, or disconnects, without leaving the page.
- **L2TP with full IPsec options**: pre-shared key or certificate, PPP sign-in method (MS-CHAP v2, CHAP, PAP) and encryption level.
- **One-click NAT-T**: for L2TP servers behind NAT (error 809), click **Allow NAT-T** in the server editor.
- **Type a server in by hand**: Add → **Enter details by hand** for L2TP, IKEv2, SSTP or PPTP (address, username, password, key).
- Windows' IPsec services are started before dialing, and L2TP/IPsec errors say what to fix.
- **OpenVPN**: a `.ovpn` that needs a username now says so, instead of reporting a wrong password.

Windows 10 (1607+) or 11, x64. The installer is not code-signed yet; SmartScreen may ask you to confirm (More info → Run anyway).

SHA-256 `Neoray-Setup-0.2.4.exe` (same file as `Neoray-Setup.exe`):
```
__SHA256__
```
