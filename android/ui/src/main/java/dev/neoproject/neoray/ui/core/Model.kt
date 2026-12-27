package dev.neoproject.neoray.ui.core

import androidx.compose.runtime.Immutable
import org.json.JSONArray
import org.json.JSONObject

// The app state as the C# core sends it (Bridge.pushState). Field names match
// src/Neoray.Android/Host/StateWriter.cs; change both together.

enum class ConnState { Off, Connecting, On, Error }

@Immutable
data class Connection(
    val state: ConnState,
    val message: String,
    val sinceMs: Long,
    val liveId: String?,
    /** prepare | tunnel | verify | reconnect while connecting; ready | noNet once on; "" otherwise. */
    val stage: String = "",
    val verifyMs: Int = 0,
    /** Reconnecting: seconds until the next try (0 = trying now) and which try this is. */
    val retryIn: Int = 0,
    val attempt: Int = 0,
)

@Immutable
data class Traffic(val down: Long, val up: Long, val downTotal: Long, val upTotal: Long)

@Immutable
data class Server(
    val id: String,
    val name: String,
    val type: String,
    val meta: String,
    /** "host:port"; empty for a locked server. */
    val endpoint: String,
    val flag: String?,
    val groupId: String,
    val ping: Int?,
    val testing: Boolean,
    val protected: Boolean,
) {
    /** The name without its flag emoji (the flag is drawn), nor the separator that stood beside it. */
    val displayName: String get() = if (!FLAG_EMOJI.containsMatchIn(name)) name.trim() else name.replace(FLAG_EMOJI, "").trim().trim('|', '-', '·', ' ').ifEmpty { name }
    val initials: String get() = displayName.filter { it.isLetterOrDigit() }.take(2).uppercase().ifEmpty { "?" }

    private companion object {
        val FLAG_EMOJI = Regex("[\\x{1F1E6}-\\x{1F1FF}]{2}")
    }
}

@Immutable
data class Group(
    val id: String,
    val name: String,
    val kind: String, // subscription | local | locked | service
    val count: Int,
    val source: String,
    val updated: String?,
    val quotaText: String?,
    val quotaPercent: Float,
    val quotaWarn: Boolean,
    val quotaBad: Boolean,
    val autoMinutes: Int = 0,
    val url: String? = null,
) {
    val isSubscription: Boolean get() = kind == "subscription"
}

@Immutable
data class Place(val country: String, val ip: String, val isp: String, val flag: String?, val timeZone: String = "", val city: String = "") {
    /** "Istanbul, Turkey", or the country alone. */
    val where: String get() = if (city.isBlank() || city == country) country else "$city, $country"
}

/** The phone's time zone against the exit's; [guard] is "warn" or "block". */
@Immutable
data class TimeZoneState(val phone: String = "", val exit: String = "", val match: Boolean = true, val guard: String = "warn", val blocked: Boolean = false) {
    val mismatch: Boolean get() = exit.isNotEmpty() && !match
}

@Immutable
data class Check(val title: String, val detail: String, val status: String) // pass | info | warn | leak

@Immutable
data class Safeguard(
    val has: Boolean,
    val testing: Boolean,
    val score: Int,
    val grade: String,
    val status: String,
    val checks: List<Check>,
)

@Immutable
data class AiService(val name: String, val state: String, val status: String, val hint: String)

@Immutable
data class AiState(val checking: Boolean, val summary: String, val services: List<AiService>)

@Immutable
data class Usage(
    val groupId: String,
    val name: String,
    val hasQuota: Boolean,
    val remaining: String,
    val remainingUnit: String,
    val used: String,
    val total: String,
    val usedPercent: Float,
    val download: String,
    val upload: String,
    val hasExpiry: Boolean,
    val daysLeft: Int?,
    val expiry: String,
    val warn: Boolean,
    val bad: Boolean,
    val updated: String,
    val servers: String,
)

@Immutable
data class Settings(
    val dnsLeak: Boolean,
    val mux: Boolean,
    val fragment: Boolean,
    val sniff: Boolean,
    val ipv6: Boolean,
    val remoteDns: String,
    val directDns: String,
)

@Immutable
data class Location(val code: String, val label: String)

@Immutable
data class Rule(val id: String, val match: String, val value: String, val action: String, val enabled: Boolean)

@Immutable
data class Region(val code: String, val name: String)

@Immutable
data class Routing(
    val mode: String = "smart", // global | smart
    val countries: List<String> = emptyList(),
    val regions: List<Region> = emptyList(),
    val apps: String = "off", // off | skip | only
    val packages: List<String> = emptyList(),
    val rulesReady: Boolean = false,
    val rulesAge: String? = null,
    val downloading: Boolean = false,
    val rules: List<Rule> = emptyList(),
    val core: String = "sing-box",
)

@Immutable
data class Advanced(
    val dnsStrategy: String = "prefer_ipv4",
    val tunStack: String = "mixed",
    val mtu: Int = 9000,
    val fakeDns: Boolean = false,
    val theme: String = "system",
)

@Immutable
data class UiState(
    val ready: Boolean = false,
    val conn: Connection = Connection(ConnState.Off, "", 0, null),
    val traffic: Traffic = Traffic(0, 0, 0, 0),
    val selectedId: String? = null,
    val mode: String = "Manual",
    val location: String = "",
    val locations: List<Location> = emptyList(),
    val servers: List<Server> = emptyList(),
    val groups: List<Group> = emptyList(),
    val home: Place? = null,
    val exit: Place? = null,
    val safeguard: Safeguard = Safeguard(false, false, 0, "", "", emptyList()),
    val tz: TimeZoneState = TimeZoneState(),
    val ai: AiState = AiState(false, "", emptyList()),
    val usage: List<Usage> = emptyList(),
    val settings: Settings = Settings(true, false, false, true, false, "", ""),
    val routing: Routing = Routing(),
    val advanced: Advanced = Advanced(),
    val version: String = "",
) {
    val selected: Server? get() = servers.firstOrNull { it.id == selectedId } ?: servers.firstOrNull()
    val autoServer: Boolean get() = mode == "Smart" || mode == "Gaming"

    companion object {
        fun parse(json: String): UiState {
            val o = JSONObject(json)
            val c = o.getJSONObject("conn")
            val t = o.getJSONObject("traffic")
            val s = o.getJSONObject("safeguard")
            val a = o.getJSONObject("ai")
            val st = o.getJSONObject("settings")
            return UiState(
                ready = true,
                conn = Connection(
                    state = when (c.optString("state")) {
                        "on" -> ConnState.On
                        "connecting" -> ConnState.Connecting
                        "error" -> ConnState.Error
                        else -> ConnState.Off
                    },
                    message = c.optString("message"),
                    sinceMs = c.optLong("since"),
                    liveId = c.optStr("liveId"),
                    stage = c.optString("stage"),
                    verifyMs = c.optInt("verifyMs"),
                    retryIn = c.optInt("retryIn"),
                    attempt = c.optInt("attempt"),
                ),
                traffic = Traffic(t.optLong("down"), t.optLong("up"), t.optLong("downTotal"), t.optLong("upTotal")),
                selectedId = o.optStr("selectedId"),
                mode = o.optString("mode", "Manual"),
                location = o.optString("location"),
                locations = o.optJSONArray("locations").map { Location(it.optString("code"), it.optString("label")) },
                servers = o.optJSONArray("servers").map {
                    Server(
                        id = it.getString("id"), name = it.optString("name"), type = it.optString("type"),
                        meta = it.optString("meta"), endpoint = it.optString("endpoint"), flag = it.optStr("flag"), groupId = it.optString("groupId"),
                        ping = if (it.isNull("ping") || !it.has("ping")) null else it.optInt("ping"),
                        testing = it.optBoolean("testing"), protected = it.optBoolean("protected"),
                    )
                },
                groups = o.optJSONArray("groups").map {
                    Group(
                        id = it.getString("id"), name = it.optString("name"), kind = it.optString("kind"),
                        count = it.optInt("count"), source = it.optString("source"), updated = it.optStr("updated"),
                        quotaText = it.optStr("quotaText"), quotaPercent = it.optDouble("quotaPercent", 100.0).toFloat(),
                        quotaWarn = it.optBoolean("quotaWarn"), quotaBad = it.optBoolean("quotaBad"),
                        autoMinutes = it.optInt("autoMinutes"), url = it.optStr("url"),
                    )
                },
                home = o.optJSONObject("home")?.toPlace(),
                exit = o.optJSONObject("exit")?.toPlace(),
                tz = o.optJSONObject("tz")?.let {
                    TimeZoneState(it.optString("phone"), it.optString("exit"), it.optBoolean("match", true), it.optString("guard", "warn"), it.optBoolean("blocked"))
                } ?: TimeZoneState(),
                safeguard = Safeguard(
                    has = s.optBoolean("has"), testing = s.optBoolean("testing"), score = s.optInt("score"),
                    grade = s.optString("grade"), status = s.optString("status"),
                    checks = s.optJSONArray("checks").map { Check(it.optString("title"), it.optString("detail"), it.optString("status")) },
                ),
                ai = AiState(
                    checking = a.optBoolean("checking"), summary = a.optString("summary"),
                    services = a.optJSONArray("services").map {
                        AiService(it.optString("name"), it.optString("state"), it.optString("status"), it.optString("hint"))
                    },
                ),
                usage = o.optJSONArray("usage").map {
                    Usage(
                        groupId = it.optString("groupId"), name = it.optString("name"), hasQuota = it.optBoolean("hasQuota"),
                        remaining = it.optString("remaining"), remainingUnit = it.optString("remainingUnit"),
                        used = it.optString("used"), total = it.optString("total"),
                        usedPercent = it.optDouble("usedPercent").toFloat(),
                        download = it.optString("download"), upload = it.optString("upload"),
                        hasExpiry = it.optBoolean("hasExpiry"),
                        daysLeft = if (it.isNull("daysLeft") || !it.has("daysLeft")) null else it.optInt("daysLeft"),
                        expiry = it.optString("expiry"), warn = it.optBoolean("warn"), bad = it.optBoolean("bad"),
                        updated = it.optString("updated"), servers = it.optString("servers"),
                    )
                },
                settings = Settings(
                    dnsLeak = st.optBoolean("dnsLeak", true), mux = st.optBoolean("mux"), fragment = st.optBoolean("fragment"),
                    sniff = st.optBoolean("sniff", true), ipv6 = st.optBoolean("ipv6"),
                    remoteDns = st.optString("remoteDns"), directDns = st.optString("directDns"),
                ),
                routing = o.optJSONObject("routing")?.let { r ->
                    Routing(
                        mode = r.optString("mode", "smart"),
                        countries = r.optJSONArray("countries")?.let { a -> List(a.length()) { i -> a.optString(i) } } ?: emptyList(),
                        regions = r.optJSONArray("regions").map { Region(it.optString("code"), it.optString("name")) },
                        apps = r.optString("apps", "off"),
                        packages = r.optJSONArray("packages")?.let { a -> List(a.length()) { i -> a.optString(i) } } ?: emptyList(),
                        rulesReady = r.optBoolean("rulesReady"),
                        rulesAge = r.optStr("rulesAge"),
                        downloading = r.optBoolean("downloading"),
                        rules = r.optJSONArray("rules").map {
                            Rule(it.optString("id"), it.optString("match"), it.optString("value"), it.optString("action"), it.optBoolean("enabled", true))
                        },
                        core = r.optString("core", "sing-box"),
                    )
                } ?: Routing(),
                advanced = o.optJSONObject("advanced")?.let { a ->
                    Advanced(
                        dnsStrategy = a.optString("dnsStrategy", "prefer_ipv4"), tunStack = a.optString("tunStack", "mixed"),
                        mtu = a.optInt("mtu", 9000), fakeDns = a.optBoolean("fakeDns"), theme = a.optString("theme", "system"),
                    )
                } ?: Advanced(),
                version = o.optString("version"),
            )
        }
    }
}

private fun JSONObject.toPlace() = Place(optString("country"), optString("ip"), optString("isp"), optStr("flag"), optString("tz"), optString("city"))

internal fun JSONObject.optStr(key: String): String? =
    if (!has(key) || isNull(key)) null else optString(key).takeIf { it.isNotEmpty() }

internal inline fun <T> JSONArray?.map(f: (JSONObject) -> T): List<T> {
    if (this == null) return emptyList()
    return List(length()) { f(getJSONObject(it)) }
}
