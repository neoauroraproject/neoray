using Avalonia.Markup.Xaml;

namespace Neoray.App.Services;

/// <summary>
/// UI language. English text is the key; a language is a table of translations, and anything not
/// in the table stays English. The choice is read once at startup (Settings → App → Language takes
/// effect after a restart), so XAML can translate at load time with {l:T 'Text'}.
/// </summary>
public static partial class Loc
{
    /// <summary>The languages the picker offers: code and the name written in that language.</summary>
    public static readonly (string Code, string Name)[] Languages =
    {
        ("en", "English"),
        ("fa", "فارسی"),
        ("ru", "Русский"),
        ("zh", "中文"),
    };

    private static Dictionary<string, string>? _table;

    public static string Code { get; private set; } = "en";

    public static bool IsRtl => Code == "fa";

    /// <summary>Picks the language saved by the last session (a one-line file next to the data).</summary>
    public static void Init(string dataRoot)
    {
        try
        {
            var file = Path.Combine(dataRoot, "language");
            Code = File.Exists(file) ? File.ReadAllText(file).Trim() : "en";
        }
        catch
        {
            Code = "en";
        }
        _table = Code switch
        {
            "fa" => Fa,
            "ru" => Ru,
            "zh" => Zh,
            _ => null,
        };
        if (_table is null)
            Code = "en";
    }

    /// <summary>
    /// The UI font for the language: Vazir for Persian, Microsoft YaHei for Chinese (it ships with
    /// Windows), Inter for English and Russian (Inter has Cyrillic). Latin text and digits fall back
    /// to Inter, then to the system font.
    /// </summary>
    public static string FontFamily => Code switch
    {
        "fa" => "avares://Neoray/Assets/Fonts#Vazir, fonts:Inter#Inter, $Default",
        "zh" => "Microsoft YaHei UI, Microsoft YaHei, fonts:Inter#Inter, $Default",
        _ => "fonts:Inter#Inter, $Default",
    };

    /// <summary>Remembers the language for the next launch.</summary>
    public static void Save(string dataRoot, string code)
    {
        try { File.WriteAllText(Path.Combine(dataRoot, "language"), code); }
        catch { /* the setting itself is in the database; this only speeds up startup */ }
    }

    public static string T(string english) =>
        _table is not null && _table.TryGetValue(english, out var t) ? t : english;

    private static readonly Dictionary<string, string> Fa = new(StringComparer.Ordinal)
    {
        // Top bar and pages
        ["Home"] = "خانه",
        ["Servers"] = "سرورها",
        ["Usage"] = "مصرف",
        ["Subscriptions"] = "اشتراک‌ها",
        ["Safeguard"] = "محافظ",
        ["Settings"] = "تنظیمات",
        ["Paste"] = "چسباندن",
        ["Add"] = "افزودن",
        ["Add servers"] = "افزودن سرور",
        ["Add your first server"] = "اولین سرورت را اضافه کن",
        ["Paste from clipboard"] = "چسباندن از کلیپ‌بورد",
        ["A link from Telegram or your browser."] = "یک لینک از تلگرام یا مرورگر.",
        ["Enter details by hand"] = "وارد کردن دستی مشخصات",
        ["Choose a file"] = "انتخاب فایل",
        ["Or type or paste here"] = "یا اینجا بنویس یا بچسبان",
        ["or press"] = "یا بزن",
        ["Drop to add servers"] = "رها کن تا سرورها اضافه شوند",
        ["Connected"] = "متصل",
        ["Protected"] = "محافظت‌شده",
        ["Protection"] = "محافظت",
        ["No server chosen"] = "سروری انتخاب نشده",
        ["Pick one from the list to see it here."] = "یکی را از لیست انتخاب کن.",
        ["Restart as Administrator"] = "اجرای مجدد با دسترسی ادمین",
        ["Try again"] = "تلاش دوباره",
        ["Later"] = "بعداً",
        ["Install now"] = "نصب",
        ["Download components"] = "دانلود اجزا",
        ["Download from website"] = "دانلود از سایت",
        ["Traffic"] = "ترافیک",
        ["Overall speed"] = "سرعت کلی",
        ["The speed line starts when you connect"] = "نمودار سرعت با اتصال شروع می‌شود",
        ["Last 30 min · peak"] = "۳۰ دقیقه اخیر · بیشینه",
        ["Sent"] = "ارسال‌شده",
        ["Received"] = "دریافت‌شده",
        ["Average"] = "میانگین",
        ["Speed"] = "سرعت",
        ["Upload"] = "آپلود",
        ["Download"] = "دانلود",
        ["Run a speed test"] = "اجرای تست سرعت",
        ["Kill switch"] = "کیل سوییچ",
        ["TUN · all apps"] = "TUN · همه برنامه‌ها",
        ["Proxy"] = "پروکسی",

        // Servers page
        ["Search servers"] = "جستجوی سرورها",
        ["Test all"] = "تست همه",
        ["Update"] = "به‌روزرسانی",
        ["Update now"] = "به‌روزرسانی",
        ["More"] = "بیشتر",
        ["Ping"] = "پینگ",
        ["Speed test"] = "تست سرعت",
        ["Ping all · real delay"] = "پینگ همه · تأخیر واقعی",
        ["Ping all · TCP"] = "پینگ همه · TCP",
        ["Update through the VPN"] = "به‌روزرسانی از طریق VPN",
        ["Share this list"] = "اشتراک‌گذاری این لیست",
        ["Copy every link"] = "کپی همه لینک‌ها",
        ["Rename or remove this list"] = "تغییر نام یا حذف لیست",
        ["Plan"] = "پلن",
        ["Hide servers"] = "پنهان کردن سرورها",
        ["Show servers"] = "نمایش سرورها",
        ["Share"] = "اشتراک‌گذاری",
        ["Edit"] = "ویرایش",
        ["Lock &amp; share"] = "قفل و اشتراک",
        ["Lock & share"] = "قفل و اشتراک",
        ["Copy link"] = "کپی لینک",
        ["Duplicate"] = "تکثیر",
        ["Remove"] = "حذف",
        ["Details"] = "جزئیات",
        ["Protocol"] = "پروتکل",
        ["Connect"] = "اتصال",
        ["Disconnect"] = "قطع اتصال",

        // Right-click menus
        ["Connect to this server"] = "اتصال به این سرور",
        ["Switch to this server"] = "تغییر به این سرور",
        ["Edit server"] = "ویرایش سرور",
        ["Share (QR code)"] = "اشتراک (کد QR)",
        ["Copy share link"] = "کپی لینک اشتراک",
        ["Ping · real delay"] = "پینگ · تأخیر واقعی",
        ["Ping · TCP"] = "پینگ · TCP",
        ["Ping all servers · real delay"] = "پینگ همه سرورها · تأخیر واقعی",
        ["Ping all servers · TCP"] = "پینگ همه سرورها · TCP",
        ["Ping this subscription · real delay"] = "پینگ این اشتراک · تأخیر واقعی",
        ["Ping this subscription · TCP"] = "پینگ این اشتراک · TCP",
        ["Ping this group · real delay"] = "پینگ این گروه · تأخیر واقعی",
        ["Ping this group · TCP"] = "پینگ این گروه · TCP",
        ["Usage details"] = "جزئیات مصرف",
        ["Check data and days left"] = "بررسی حجم و روزهای باقی‌مانده",
        ["Edit subscription / group"] = "ویرایش اشتراک / گروه",
        ["Copy all share links"] = "کپی همه لینک‌ها",
        ["Update servers"] = "به‌روزرسانی سرورها",
        ["Update servers via VPN"] = "به‌روزرسانی از طریق VPN",
        ["Remove subscription"] = "حذف اشتراک",
        ["Remove group"] = "حذف گروه",

        // Dialog basics
        ["Cancel"] = "انصراف",
        ["Close"] = "بستن",
        ["Save"] = "ذخیره",
        ["Copy"] = "کپی",
        ["Name"] = "نام",
        ["Subscription URL"] = "آدرس اشتراک",
        ["Update every (min, 0 = off)"] = "به‌روزرسانی هر (دقیقه، ۰ = خاموش)",
        ["Server address"] = "آدرس سرور",
        ["Port"] = "پورت",
        ["Password"] = "رمز عبور",
        ["Username"] = "نام کاربری",

        // Settings
        ["Apply"] = "اعمال",
        ["Discard"] = "لغو تغییرات",
        ["Unsaved changes"] = "تغییرات ذخیره‌نشده",
        ["All changes saved"] = "همه تغییرات ذخیره شد",
        ["Routing"] = "مسیریابی",
        ["Logs and components"] = "لاگ‌ها و اجزا",
        ["Mode"] = "حالت",
        ["Connection mode"] = "حالت اتصال",
        ["System proxy"] = "پروکسی سیستم",
        ["Windows proxy"] = "پروکسی ویندوز",
        ["Local ports"] = "پورت‌های محلی",
        ["Geo data"] = "داده‌های جغرافیایی",
        ["Core"] = "هسته",
        ["Preferred core"] = "هسته ترجیحی",
        ["Components"] = "اجزا",
        ["App updates"] = "به‌روزرسانی برنامه",
        ["Check automatically"] = "بررسی خودکار",
        ["Check now"] = "بررسی",
        ["Startup"] = "شروع",
        ["Start with Windows"] = "اجرا با ویندوز",
        ["Start minimized"] = "شروع کوچک‌شده",
        ["Start hidden in the tray"] = "شروع پنهان در سینی",
        ["Connect when Neoray starts"] = "اتصال هنگام اجرای Neoray",
        ["Uses the last server you picked."] = "از آخرین سرور انتخابی استفاده می‌کند.",
        ["Appearance"] = "ظاهر",
        ["Theme"] = "پوسته",
        ["Animations"] = "انیمیشن‌ها",
        ["Language · زبان"] = "زبان · Language",
        ["Applies after Neoray restarts."] = "پس از اجرای دوباره Neoray اعمال می‌شود.",
        ["Shortcuts"] = "میان‌برها",
        ["Show window"] = "نمایش پنجره",
        ["Backup"] = "پشتیبان",
        ["Restore"] = "بازیابی",
        ["Export settings to a file"] = "خروجی تنظیمات در فایل",
        ["Reset"] = "بازنشانی",
        ["Reset settings"] = "بازنشانی تنظیمات",
        ["Reset…"] = "بازنشانی…",
        ["Reset every setting now?"] = "همه تنظیمات بازنشانی شود؟",
        ["Every option back to its default. Servers, subscriptions and usage history stay."] =
            "همه گزینه‌ها به حالت پیش‌فرض برمی‌گردند. سرورها، اشتراک‌ها و سابقه مصرف حفظ می‌شوند.",
        ["Default ping"] = "پینگ پیش‌فرض",
        ["Real delay test address"] = "آدرس تست تأخیر واقعی",
        ["Servers tested at once"] = "تعداد سرور تست‌شده همزمان",
        ["Download file"] = "فایل دانلود",
        ["Test length (seconds)"] = "مدت تست (ثانیه)",
        ["Update when Neoray starts"] = "به‌روزرسانی هنگام اجرای Neoray",
        ["Ping test"] = "تست پینگ",
        ["Check all"] = "بررسی همه",
        ["No subscriptions yet"] = "هنوز اشتراکی نداری",
        ["Data left"] = "حجم باقی‌مانده",
        ["Time left"] = "زمان باقی‌مانده",
        ["Support"] = "پشتیبانی",
        ["Panel"] = "پنل",
        ["Enable Safeguard"] = "فعال‌سازی محافظ",
        ["Match time zone"] = "تطبیق منطقه زمانی",
        ["Match region"] = "تطبیق منطقه",
        ["Hide physical location"] = "پنهان کردن موقعیت مکانی",
        ["DNS leak test"] = "تست نشت DNS",
        ["Leak protection"] = "محافظت از نشت",
        ["Switch to TUN"] = "تغییر به TUN",
        ["Switch to Proxy"] = "تغییر به پروکسی",
        ["Advanced"] = "پیشرفته",
        ["Connection"] = "اتصال",
        ["Network"] = "شبکه",
        ["Engine"] = "هسته",
        ["App"] = "برنامه",
        ["Application"] = "برنامه",
        ["Servers & tests"] = "سرورها و تست‌ها",
        ["Mode, system proxy and the TUN tunnel"] = "حالت اتصال، پروکسی سیستم و تونل TUN",
        ["Ping, speed tests and subscription updates"] = "پینگ، تست سرعت و به‌روزرسانی اشتراک‌ها",
        ["Local ports, DNS resolution, routing and geo data"] = "پورت‌های محلی، DNS، مسیریابی و داده‌های جغرافیایی",
        ["Core selection, transport tweaks and components"] = "انتخاب هسته، تنظیمات انتقال و اجزا",
        ["Startup, appearance, shortcuts, backup and version"] = "اجرا، ظاهر، میانبرها، پشتیبان‌گیری و نسخه",
    };
}

/// <summary>{l:T 'English text'}: the text in the UI language.</summary>
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }

    public TExtension(string text) => Text = text;

    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Text);
}
