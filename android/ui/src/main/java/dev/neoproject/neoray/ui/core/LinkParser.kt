package dev.neoproject.neoray.ui.core

import android.util.Base64
import org.json.JSONObject
import java.net.URLDecoder

/**
 * Reads a server link (or a WireGuard config) back into the manual form, for editing.
 * Returns null when the link uses something the form can't show (another protocol, an
 * unusual transport, extra options): the editor then edits the link itself, so nothing is lost.
 */
object LinkParser {
    fun parse(text: String, name: String): ManualServer? = runCatching { parseOrNull(text.trim(), name) }.getOrNull()

    private fun parseOrNull(t: String, name: String): ManualServer? {
        if (t.contains("[Interface]", ignoreCase = true)) return wireGuardConf(t, name)
        val scheme = t.substringBefore("://", "").lowercase()
        if (scheme.isEmpty()) return null
        if (scheme == "vmess") return vmess(t.substringAfter("://"), name)
        val u = split(t) ?: return null
        return when (scheme) {
            "vless" -> stream(Proto.VLESS, u, name, uuid = u.user)
            "trojan" -> stream(Proto.Trojan, u, name, password = u.user)
            "ss" -> shadowsocks(u, name)
            "hy2", "hysteria2" -> hysteria2(u, name)
            "tuic" -> tuic(u, name)
            "socks", "socks5" -> socks(u, name)
            "wireguard", "wg" -> wireGuardLink(u, name)
            else -> null
        }
    }

    /** Standard or URL-safe base64, padded or not. */
    private fun b64(s: String): ByteArray = Base64.decode(s.replace('-', '+').replace('_', '/'), Base64.DEFAULT)

    private data class Url(val user: String, val host: String, val port: String, val q: Map<String, String>)

    private fun dec(s: String): String = runCatching { URLDecoder.decode(s.replace("+", "%2B"), "UTF-8") }.getOrDefault(s)

    private fun split(link: String): Url? {
        var rest = link.substringAfter("://")
        rest = rest.substringBefore('#')
        val query = if (rest.contains('?')) rest.substringAfter('?') else ""
        val authority = rest.substringBefore('?').trimEnd('/')
        val at = authority.lastIndexOf('@')
        val user = if (at >= 0) authority.substring(0, at) else ""
        val hostPort = if (at >= 0) authority.substring(at + 1) else authority
        val (host, port) = if (hostPort.startsWith("[")) {
            hostPort.substringBefore(']').trimStart('[') to hostPort.substringAfter("]:", "")
        } else {
            hostPort.substringBeforeLast(':') to hostPort.substringAfterLast(':', "")
        }
        if (host.isBlank() || port.toIntOrNull() == null) return null
        val q = query.split('&').filter { it.isNotEmpty() }.associate { kv ->
            dec(kv.substringBefore('=')).lowercase() to dec(kv.substringAfter('=', ""))
        }
        return Url(dec(user), host, port, q)
    }

    /** Keys the form keeps; anything else would be lost on save, so such links are edited as text. */
    private val StreamKeys = setOf(
        "encryption", "flow", "security", "sni", "peer", "fp", "alpn", "pbk", "sid", "spx", "type", "path", "host",
        "servicename", "allowinsecure", "insecure", "headertype",
    )

    private fun stream(proto: Proto, u: Url, name: String, uuid: String = "", password: String = ""): ManualServer? {
        val q = u.q
        if (q.keys.any { it !in StreamKeys }) return null
        if (q["headertype"].let { it != null && it != "none" }) return null
        if (q["encryption"].let { it != null && it != "none" }) return null
        val transport = q["type"]?.lowercase() ?: "tcp"
        if (transport !in Transports) return null
        val security = q["security"]?.lowercase() ?: if (proto == Proto.Trojan) "tls" else "none"
        if (security !in listOf("none", "tls", "reality")) return null
        return ManualServer(
            proto = proto, name = name, address = u.host, port = u.port, uuid = uuid, password = password,
            flow = q["flow"].orEmpty(), security = security,
            sni = q["sni"] ?: q["peer"].orEmpty(), fingerprint = q["fp"]?.takeIf { it in Fingerprints } ?: "chrome",
            alpn = q["alpn"].orEmpty(), publicKey = q["pbk"].orEmpty(), shortId = q["sid"].orEmpty(), spiderX = q["spx"].orEmpty(),
            allowInsecure = (q["allowinsecure"] ?: q["insecure"]) in listOf("1", "true"),
            transport = transport, path = q["path"].orEmpty(), host = q["host"].orEmpty(), serviceName = q["servicename"].orEmpty(),
        )
    }

    private fun vmess(body: String, name: String): ManualServer? {
        val json = String(b64(body.substringBefore('#').trim())).trim()
        val o = JSONObject(json)
        val net = o.optString("net", "tcp").ifEmpty { "tcp" }
        if (net !in Transports) return null
        if (o.optString("type", "none").let { it.isNotEmpty() && it != "none" }) return null
        if (o.optString("aid", "0").let { it.isNotEmpty() && it != "0" }) return null
        val tls = o.optString("tls") == "tls"
        val path = o.optString("path")
        return ManualServer(
            proto = Proto.VMess, name = name, address = o.optString("add"), port = o.optString("port"),
            uuid = o.optString("id"), security = if (tls) "tls" else "none", sni = o.optString("sni"),
            fingerprint = o.optString("fp").takeIf { it in Fingerprints } ?: "chrome", alpn = o.optString("alpn"),
            transport = net, host = o.optString("host"),
            path = if (net == "grpc") "" else path, serviceName = if (net == "grpc") path else "",
        )
    }

    private fun shadowsocks(u: Url, name: String): ManualServer? {
        if (u.q.keys.any { it != "type" }) return null // plugins and friends: edit as text
        val raw = u.user
        val plain = if (raw.contains(':')) raw else String(b64(raw))
        val method = plain.substringBefore(':')
        if (method !in SsMethods) return null
        return ManualServer(proto = Proto.Shadowsocks, name = name, address = u.host, port = u.port, method = method, password = plain.substringAfter(':'))
    }

    private fun hysteria2(u: Url, name: String): ManualServer? {
        val known = setOf("sni", "insecure", "obfs", "obfs-password")
        if (u.q.keys.any { it !in known }) return null
        return ManualServer(
            proto = Proto.Hysteria2, name = name, address = u.host, port = u.port, password = u.user,
            sni = u.q["sni"].orEmpty(), allowInsecure = u.q["insecure"] in listOf("1", "true"), obfsPassword = u.q["obfs-password"].orEmpty(),
        )
    }

    private fun tuic(u: Url, name: String): ManualServer? {
        val known = setOf("congestion_control", "alpn", "sni", "allow_insecure", "insecure")
        if (u.q.keys.any { it !in known }) return null
        return ManualServer(
            proto = Proto.TUIC, name = name, address = u.host, port = u.port,
            uuid = u.user.substringBefore(':'), password = u.user.substringAfter(':', ""),
            congestion = u.q["congestion_control"] ?: "bbr", alpn = u.q["alpn"].orEmpty(), sni = u.q["sni"].orEmpty(),
            allowInsecure = (u.q["allow_insecure"] ?: u.q["insecure"]) in listOf("1", "true"),
        )
    }

    private fun socks(u: Url, name: String): ManualServer? {
        if (u.q.isNotEmpty()) return null
        return ManualServer(
            proto = Proto.Socks, name = name, address = u.host, port = u.port,
            username = u.user.substringBefore(':', ""), password = if (u.user.contains(':')) u.user.substringAfter(':') else "",
        )
    }

    private fun wireGuardLink(u: Url, name: String): ManualServer? {
        val known = setOf("publickey", "public-key", "peer", "address", "ip", "mtu", "reserved", "presharedkey", "preshared-key", "psk")
        if (u.q.keys.any { it !in known }) return null
        val q = u.q
        return ManualServer(
            proto = Proto.WireGuard, name = name, address = u.host, port = u.port, privateKey = u.user,
            peerPublicKey = q["publickey"] ?: q["public-key"] ?: q["peer"].orEmpty(),
            presharedKey = q["presharedkey"] ?: q["preshared-key"] ?: q["psk"].orEmpty(),
            localAddress = q["address"] ?: q["ip"] ?: "172.16.0.2/32", mtu = q["mtu"] ?: "1280", reserved = q["reserved"].orEmpty(),
        )
    }

    private fun wireGuardConf(text: String, name: String): ManualServer? {
        var section = ""
        val iface = HashMap<String, String>()
        val peer = HashMap<String, String>()
        text.lines().map { it.trim() }.forEach { line ->
            when {
                line.isEmpty() || line.startsWith("#") || line.startsWith(";") -> Unit
                line.startsWith("[") -> section = line.trim('[', ']').trim().lowercase()
                line.contains('=') -> {
                    val k = line.substringBefore('=').trim().lowercase()
                    val v = line.substringAfter('=').trim()
                    val target = if (section == "peer") peer else if (section == "interface") iface else null
                    if (target != null && k !in target) target[k] = v
                }
            }
        }
        val endpoint = peer["endpoint"] ?: return null
        val host = if (endpoint.startsWith("[")) endpoint.substringBefore(']').trimStart('[') else endpoint.substringBeforeLast(':')
        return ManualServer(
            proto = Proto.WireGuard, name = name, address = host, port = endpoint.substringAfterLast(':'),
            privateKey = iface["privatekey"].orEmpty(), localAddress = iface["address"]?.replace(" ", "") ?: "172.16.0.2/32",
            mtu = iface["mtu"] ?: "1280", peerPublicKey = peer["publickey"].orEmpty(),
            presharedKey = peer["presharedkey"].orEmpty(), reserved = peer["reserved"]?.replace(" ", "").orEmpty(),
        )
    }
}
