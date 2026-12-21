# Neoray roadmap

What comes after the 2.0 redesign. Each section says what it needs and where it plugs in.

## 1. More protocols: done

| Protocol | How it runs | Import |
|---|---|---|
| WireGuard | sing-box endpoint (no extra install) | `wireguard://` links, or a whole `.conf` pasted or dropped |
| OpenVPN | `openvpn.exe` from OpenVPN 2.6 (Settings → Logs and components → Get OpenVPN) | `.ovpn` pasted or dropped, or `openvpn://` links |
| L2TP/IPsec, IKEv2, SSTP, PPTP | Windows' own VPN client (a "Neoray VPN" entry, dialled with rasdial) | `l2tp://`, `ikev2://`, `sstp://`, `pptp://` links |

How OpenVPN and the Windows VPNs fit in (`src/Neoray.Engine/Carriers`): the tunnel comes up
**without** taking the PC's routes (`--route-nopull`, split tunneling), gets a default route on its
own adapter with metric 9000 so nothing uses it unasked, and sing-box sends its "proxy" traffic out
through that adapter (`bind_interface`). So Proxy and TUN mode, routing rules, the kill switch,
traffic stats and Safeguard work the same for every server. The tunnel's own server address is kept
out of the TUN and allowed by the kill switch.

Links Neoray writes for these (so they share, lock and come in subscriptions like the rest):

```
openvpn://[user:pass@]host:port?cfg=<.ovpn, deflate + base64url>#name
l2tp://user:pass@host?psk=<pre-shared key>[&auth=chap|pap][&enc=required|maximum]#name
ikev2://user:pass@host#name     sstp://user:pass@host[:port]#name     pptp://user:pass@host#name
```

Since 0.2.4 these servers can also be typed in by hand (Add servers → Enter details), and L2TP
takes IPsec by pre-shared key or certificate, the PPP sign-in method (MS-CHAP v2, CHAP, PAP) and
encryption level, and a one-click NAT-T switch for servers behind NAT (Windows error 809).

Not tested yet against real servers (no test servers here). Limits: OpenVPN private keys with a
passphrase, IKEv2 with certificate sign-in, and the speed test of one server while disconnected.

## 1b. Locked configs as files: done (0.2.3)

Locks are saved as `.neoray` files (the same sealed bytes as a `neoray://lock/1/` link), one server
or a whole group per file, with an optional password and expiry. Double-click opens them (the
installer registers `.neoray`, `neoray://` and `hmray://`), a running Neoray takes them over through
`%LocalAppData%\Neoray\inbox`. The exact format, for the Android app to implement, is in
[LOCKED-FILE.md](LOCKED-FILE.md).

## 2. Android

The full three-phase plan (features, screens, acceptance criteria, risks) is in
[ANDROID-ROADMAP.md](ANDROID-ROADMAP.md).

Recommended: **Avalonia for Android + sing-box's `libbox`**.

- The screens and view-models are already Avalonia/MVVM, so most of `Neoray.App` is shared.
  Phone layouts are new: one column, bottom tab bar instead of the top pill.
- The tunnel is `libbox` (sing-box built with gomobile as an `.aar`) inside an Android `VpnService`.
  That is how sing-box's own Android client works, and it covers every protocol sing-box supports,
  WireGuard included.
- `Neoray.Engine` splits into a shared part (database, subscriptions, locks, service codes, safeguard
  logic) and per-platform parts (TUN/system proxy on Windows, `VpnService` on Android).
- DPAPI (used for locked configs and the encrypted database) becomes Android Keystore on the phone.

Alternative: a native Kotlin/Compose app reusing only the engine rules. Better feel on Android, but
the screens are written twice.

## 3. HMRay as a white-label app

Done in this version:

- **One code**: a customer enters `HM-<token>` (or opens `hmray://<token>`, or pastes their HMPanel
  link) and their whole subscription is added and kept up to date. The token is the HMPanel
  subscription token from `/s/{token}`.
- Servers from a service code are **protected**: addresses hidden, no share/copy/edit/QR.
- The panel addresses live in `services.json` (see `src/Neoray.App/services.example.json`),
  tried in order, so a blocked domain falls back to the next.

Next:

1. **Link scheme**: done in 0.2.3 (`hmray://` and `neoray://` are registered and handed to the
   window that is already open). Left: the Telegram bot's button.
2. **Server-backed protection** (the strong version of locks): when HMPanel sees Neoray's
   User-Agent on `/s/{token}`, it returns the subscription encrypted for that device
   (`neoray://lock/...` per server, key tied to a device key Neoray registers once). Then the configs
   never travel in plain text, expiry is enforced by the server's clock, and a token can be revoked.
3. **Branded build**: app name, icon, colours and `services.json` set at build time (one
   `branding/` folder per brand), with HMRay's own update channel.
4. **In-app account page** for service customers: data left, days left, renew button (HMPanel's
   `subscription-userinfo` headers already feed the Usage page).

## 4. Hardening still open

- Start the core with its config on stdin instead of a file in the data folder.
- Hide server addresses in logs for protected servers.
- Argon2id instead of PBKDF2 for lock passwords (needs a NuGet package).
