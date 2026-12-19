# Neoray locked configs: the `.neoray` file

A locked config is a server (or a whole group of servers) that only Neoray can open. The person who
receives it can connect, but cannot see or edit the address, UUID, port, keys or any other setting,
and cannot share, copy or export it again. It can carry a password and an expiry date.

It comes in two interchangeable forms with **the same bytes inside**:

| Form | Looks like | Use it for |
|---|---|---|
| File | `Frankfurt.neoray` (binary, starts with `NRL`) | Telegram, email, a website download. The main way. |
| Link | `neoray://lock/1/<base64url>` | Chats that don't take files, QR codes |

Windows: **Servers → select a server → Lock & share → Save .neoray file**. Turn on **Whole group**
to put every server of that group in one file. To open one: double-click it, drop it on the
window, use **Add → Choose file**, or paste the link.

Android must read and write exactly this format, so a file made on one opens on the other.

## What can be locked

Anything Neoray can write a share link for. The lock carries the link, so the protocol list grows
with Neoray's:

- V2Ray / Xray / sing-box: VLESS (incl. REALITY), VMess, Trojan, Shadowsocks, Hysteria2, TUIC, AnyTLS, …
- WireGuard (`wireguard://`, from a `.conf`)
- OpenVPN (`openvpn://…?cfg=<the whole .ovpn, deflate + base64url>`): certificates and keys travel inside the lock
- L2TP/IPsec, IKEv2, SSTP, PPTP (`l2tp://`, `ikev2://`, `sstp://`, `pptp://`, Windows only)

## Byte layout (version 1)

All integers big-endian. The file is exactly these bytes; the link is `neoray://lock/1/` +
base64url (no padding) of the same bytes.

| Offset | Size | Field |
|---:|---:|---|
| 0 | 3 | Magic `4E 52 4C` ("NRL") |
| 3 | 1 | Version, `0x01` |
| 4 | 1 | Flags: bit 0 = has a password |
| 5 | 4 | PBKDF2 rounds (`uint32`), 0 without a password. Valid: 100 000 – 5 000 000 (default 600 000) |
| 9 | 16 | Salt (random) |
| 25 | 8 | Expiry, Unix seconds (`int64`), 0 = never |
| 33 | 12 | AES-GCM nonce (random) |
| 45 | n | Ciphertext |
| 45+n | 16 | AES-GCM tag |

The 45-byte header (offsets 0–44) is the GCM **associated data**: changing the expiry, the flags or
anything else in it makes the tag fail, so a lock can't be extended by editing it.

## Key

```
ikm  = password ? PBKDF2-HMAC-SHA512(UTF-8(NFC(password)), salt, rounds, 32 bytes)
                : 32 zero bytes
info = APP_KEY || 0x01            (APP_KEY below, then the version byte)
key  = HKDF-SHA256(ikm, salt = salt, info = info, length = 32)
```

`APP_KEY` (31 bytes, hex):

```
6E656F7261792D6C6F636B2D7631A3F14C2E9B7D05E8C61A4F3B92D7E0581C
```

## Payload

The plaintext is UTF-8 JSON (null fields omitted):

```json
{
  "ShareLink": "vless://…\nwireguard://…",
  "Name": "My servers",
  "Names": ["Frankfurt", "Helsinki"],
  "LockId": "9f2c4e1a07b3d6e8",
  "IssuedUtc": "2026-12-19T12:00:00+00:00",
  "ExpiresUtc": "2027-01-18T12:00:00+00:00"
}
```

- `ShareLink`: one server link per line. Never shown, logged, exported or put on the clipboard.
- `Name`: what the user sees (the group's name for a group lock).
- `Names` (0.2.3+): one name per line of `ShareLink`. When missing or the count doesn't match,
  name the servers `Name`, or `Name 1`, `Name 2`, … Never use the `#remark` inside a link: it can
  carry an address.
- `LockId`: random, to recognise (and later revoke) a lock without opening it.
- The header's expiry is the one that counts; the JSON copy is informational.

## Opening rules (both apps)

1. Read the header without the password to say whether one is needed and until when it works.
2. Refuse if the device clock was turned back (Windows keeps a DPAPI-protected high-water mark,
   30 minutes tolerance; Android: Keystore-protected, same rule), then refuse if expired.
3. Decrypt. A failed tag means "wrong password or edited file"; the two are deliberately the same error.
4. Store the servers in their own group marked `lock:<expiry>` and encrypted at rest (DPAPI on
   Windows, Android Keystore on the phone). Check the expiry and the clock again on every connect.
5. The servers are protected: no share, copy, QR, edit, export, and addresses hidden in the UI.

## What a lock can and can't do

It stops people: the file shows nothing readable, can't be edited, and only Neoray opens it. Without
a password, though, the key is only as secret as Neoray's code (which is open source), so someone who
takes Neoray apart can open it; the server address is also visible on the network while connected,
and anyone who runs Neoray has the config in memory. **A password is what makes a lock hard to open.**
The strong version, configs encrypted per device by HMPanel with server-side expiry and revocation,
is on the roadmap.
