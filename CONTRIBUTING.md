# Contributing to Neoray

<div dir="rtl">

ممنون که می‌خواهید در Neoray مشارکت کنید. گزارش باگ، پیشنهاد و Pull Request همه خوش‌آمدند. Issue و PR را می‌توانید فارسی یا انگلیسی بنویسید.

</div>

Thanks for helping. Bug reports, ideas and pull requests are all welcome, in Persian or English.

## Reporting a bug

Open an issue with:

- the Neoray version (Settings → About) and your Windows version
- what you did, what you expected, and what happened
- the log, if relevant: `%LocalAppData%\Neoray\logs`

**Remove your server links, UUIDs, passwords and subscription URLs from anything you paste.** Logs and configs can contain them.

For a security problem, do not open a public issue. Contact [@hmraysupport](https://t.me/hmraysupport) on Telegram instead.

## Building

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download). The installer also needs [NSIS](https://nsis.sourceforge.io/).

```powershell
dotnet build Neoray.sln -c Release
dotnet test src/Neoray.Engine.Tests
dotnet run --project src/Neoray.App
```

The app asks for administrator rights (TUN and the kill switch need them). To test without touching your real data, set `NEORAY_HOME` to an empty folder before you run it.

## Pull requests

- Branch from `main` and keep each PR to one change.
- Run `dotnet test src/Neoray.Engine.Tests` before you open it, and add tests for parser or config changes.
- Follow the style of the code around your change: C# with nullable enabled, MVVM with CommunityToolkit, UI in Avalonia XAML using the tokens in `src/Neoray.App/Styles`.
- Never commit certificates, `.pfx` files, passwords, API keys or real server configs.
- By opening a pull request you agree that your contribution is licensed under the [Neoray Non-Commercial License](LICENSE), like the rest of the project (section 5).
