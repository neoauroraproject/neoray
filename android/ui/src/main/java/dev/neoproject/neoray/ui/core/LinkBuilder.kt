package dev.neoproject.neoray.ui.core

import android.util.Base64
import org.json.JSONObject
import java.net.URLEncoder

/** The protocols the manual form offers, with the fields each one shows. */
enum class Proto(val title: String) {
    VLESS("VLESS"), VMess("VMess"), Trojan("Trojan"), Shadowsocks("Shadowsocks"),
    Hysteria2("Hysteria2"), TUIC("TUIC"), WireGuard("WireGuard"), Socks("SOCKS5");

    val hasTransport: Boolean get() = this == VLESS || this == VMess || this == Trojan
    val hasTls: Boolean get() = this == VLESS || this == VMess || this == Trojan
}

val SsMethods = listOf(
    "2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305",
    "aes-128-gcm", "aes-256-gcm", "chacha20-ietf-poly1305", "xchacha20-ietf-poly1305",
)
val Transports = listOf("tcp", "ws", "grpc", "httpupgrade", "xhttp")
val Fingerprints = listOf("chrome", "firefox", "safari", "ios", "android", "edge", "random")

/** Everything the manual form can hold; each protocol reads the fields it needs. */
data class ManualServer(
    val proto: Proto = Proto.VLESS,
    val name: String = "",
    val address: String = "",
    val port: String = "443",
    val uuid: String = "",
    val password: String = "",
    val username: String = "",
    val method: String = "2022-blake3-aes-128-gcm",
    val flow: String = "",
    val security: String = "tls", // none | tls | reality
    val sni: String = "",
    val fingerprint: String = "chrome",
    val alpn: String = "",
    val publicKey: String = "",
    val shortId: String = "",
    val spiderX: String = "",
    val allowInsecure: Boolean = false,
    val transport: String = "tcp",
    val path: String = "",
    val host: String = "",
    val serviceName: String = "",
    val obfsPassword: String = "",
    val congestion: String = "bbr",
    // WireGuard
    val privateKey: String = "",
    val peerPublicKey: String = "",
    val presharedKey: String = "",
    val localAddress: String = "172.16.0.2/32",
    val mtu: String = "1280",
    val reserved: String = "",
) {
    /** The first thing missing, as a message; null when the server can be saved. */
    fun problem(): String? {
        if (address.isBlank()) return "Enter the server address"
        val p = port.toIntOrNull()
        if (p == null || p !in 1..65535) return "Enter a port between 1 and 65535"
        return when (proto) {
            Proto.VLESS, Proto.VMess -> if (!UUID.matches(uuid.trim())) "Enter a valid UUID" else
                if (proto == Proto.VLESS && security == "reality" && publicKey.isBlank()) "REALITY needs the public key" else null
            Proto.Trojan, Proto.Hysteria2 -> if (password.isBlank()) "Enter the password" else null
            Proto.Shadowsocks -> if (password.isBlank()) "Enter the password" else null
            Proto.TUIC -> if (!UUID.matches(uuid.trim())) "Enter a valid UUID" else if (password.isBlank()) "Enter the password" else null
            Proto.WireGuard -> when {
                privateKey.isBlank() -> "Enter your private key"
                peerPublicKey.isBlank() -> "Enter the server's public key"
                localAddress.isBlank() -> "Enter the interface address"
                else -> null
            }
            Proto.Socks -> null
        }
    }

    /** A share link (or a WireGuard .conf) the core imports like a paste. */
    fun build(): String {
        val label = name.trim().ifEmpty { address.trim() }
        val h = address.trim().let { if (it.contains(':') && !it.startsWith("[")) "[$it]" else it }
        val p = port.trim()
        return when (proto) {
            Proto.VLESS -> "vless://${enc(uuid.trim())}@$h:$p?" + query(
                "encryption" to "none",
                "flow" to flow.takeIf { it.isNotBlank() },
                "security" to security,
                *tlsParams(),
                *transportParams(),
            ) + "#" + enc(label)
            Proto.Trojan -> "trojan://${enc(password)}@$h:$p?" + query(
                "security" to security,
                *tlsParams(),
                *transportParams(),
            ) + "#" + enc(label)
            Proto.VMess -> {
                val o = JSONObject()
                    .put("v", "2").put("ps", label).put("add", address.trim()).put("port", p)
                    .put("id", uuid.trim()).put("aid", "0").put("scy", "auto")
                    .put("net", transport).put("type", "none")
                    .put("host", host.trim()).put("path", if (transport == "grpc") serviceName.trim() else path.trim())
                    .put("tls", if (security == "tls") "tls" else "")
                    .put("sni", sni.trim()).put("fp", if (security == "tls") fingerprint else "")
                    .put("alpn", alpn.trim())
                "vmess://" + Base64.encodeToString(o.toString().toByteArray(), Base64.NO_WRAP)
            }
            Proto.Shadowsocks -> {
                val user = Base64.encodeToString("$method:$password".toByteArray(), Base64.NO_WRAP or Base64.URL_SAFE or Base64.NO_PADDING)
                "ss://$user@$h:$p#" + enc(label)
            }
            Proto.Hysteria2 -> "hysteria2://${enc(password)}@$h:$p?" + query(
                "sni" to sni.takeIf { it.isNotBlank() },
                "insecure" to if (allowInsecure) "1" else "0",
                "obfs" to if (obfsPassword.isNotBlank()) "salamander" else null,
                "obfs-password" to obfsPassword.takeIf { it.isNotBlank() },
            ) + "#" + enc(label)
            Proto.TUIC -> "tuic://${enc(uuid.trim())}:${enc(password)}@$h:$p?" + query(
                "congestion_control" to congestion,
                "alpn" to alpn.ifBlank { "h3" },
                "sni" to sni.takeIf { it.isNotBlank() },
                "allow_insecure" to if (allowInsecure) "1" else "0",
            ) + "#" + enc(label)
            Proto.Socks -> {
                val auth = if (username.isNotBlank()) "${enc(username)}:${enc(password)}@" else ""
                "socks5://$auth$h:$p#" + enc(label)
            }
            Proto.WireGuard -> buildString {
                appendLine("# Name = $label")
                appendLine("[Interface]")
                appendLine("PrivateKey = ${privateKey.trim()}")
                appendLine("Address = ${localAddress.trim()}")
                if (mtu.isNotBlank()) appendLine("MTU = ${mtu.trim()}")
                appendLine()
                appendLine("[Peer]")
                appendLine("PublicKey = ${peerPublicKey.trim()}")
                if (presharedKey.isNotBlank()) appendLine("PresharedKey = ${presharedKey.trim()}")
                appendLine("AllowedIPs = 0.0.0.0/0, ::/0")
                appendLine("Endpoint = $h:$p")
                if (reserved.isNotBlank()) appendLine("Reserved = ${reserved.trim()}")
            }
        }
    }

    private fun tlsParams(): Array<Pair<String, String?>> = when (security) {
        "tls" -> arrayOf(
            "sni" to sni.takeIf { it.isNotBlank() },
            "fp" to fingerprint,
            "alpn" to alpn.takeIf { it.isNotBlank() },
            "allowInsecure" to if (allowInsecure) "1" else null,
        )
        "reality" -> arrayOf(
            "sni" to sni.takeIf { it.isNotBlank() },
            "fp" to fingerprint,
            "pbk" to publicKey.trim(),
            "sid" to shortId.takeIf { it.isNotBlank() },
            "spx" to spiderX.takeIf { it.isNotBlank() },
        )
        else -> emptyArray()
    }

    private fun transportParams(): Array<Pair<String, String?>> = arrayOf(
        "type" to transport,
        "path" to path.takeIf { it.isNotBlank() && transport != "grpc" && transport != "tcp" },
        "host" to host.takeIf { it.isNotBlank() && transport != "grpc" },
        "serviceName" to serviceName.takeIf { it.isNotBlank() && transport == "grpc" },
    )

    private companion object {
        val UUID = Regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")
        fun enc(s: String): String = URLEncoder.encode(s, "UTF-8").replace("+", "%20")
        fun query(vararg pairs: Pair<String, String?>): String =
            pairs.filter { it.second != null }.joinToString("&") { "${it.first}=${enc(it.second!!)}" }
    }
}
