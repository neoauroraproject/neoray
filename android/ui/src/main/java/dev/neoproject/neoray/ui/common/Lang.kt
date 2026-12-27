package dev.neoproject.neoray.ui.common

import android.content.Context
import android.util.LruCache
import androidx.compose.material3.LocalTextStyle
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.TextLayoutResult
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.sp
import androidx.compose.material3.Text as M3Text
import java.util.Locale

/**
 * UI language. English text is the key; a language is a table of translations, and anything not in
 * the table stays English. Every screen uses [Text] below instead of Material's, so text from the
 * Kotlin screens and from the C# core (statuses, notices) is translated in one place.
 * The choice is read once when the activity starts; changing it recreates the activity.
 */
object Lang {
    /** Code and the language's own name, in the order the picker shows them. */
    val all = listOf("en" to "English", "fa" to "فارسی", "ru" to "Русский", "zh" to "中文")

    var code: String = "en"
        private set

    private var table: Map<String, String>? = null

    val isRtl: Boolean get() = code == "fa"

    /** For what runs without the activity (widgets, tile, notification): loads the language once. */
    @Synchronized
    fun ensure(context: Context) {
        if (!loaded || saved(context) != asked) init(context)
    }

    private var loaded = false
    private var asked = ""

    private fun saved(context: Context) = context.getSharedPreferences("neoray_ui", Context.MODE_PRIVATE).getString("lang", "en") ?: "en"

    @Synchronized
    fun init(context: Context) {
        asked = saved(context)
        loaded = true
        code = context.getSharedPreferences("neoray_ui", Context.MODE_PRIVATE).getString("lang", "en") ?: "en"
        table = tableFor(code)
        if (table == null) code = "en"
        cache.evictAll()
        patterns = table?.let { patternsOf(it) } ?: emptyList()
        countries = if (table == null) emptyMap() else countriesFor(code)
    }

    fun save(context: Context, newCode: String) {
        context.getSharedPreferences("neoray_ui", Context.MODE_PRIVATE).edit().putString("lang", newCode).apply()
    }

    fun t(english: String): String {
        val tb = table ?: return english
        tb[english]?.let { return it }
        return cache.get(english) ?: sizes(compose(english, tb)).also { cache.put(english, it) }
    }

    private val size = Regex("(?<![\\u2066\\d.,])\\d[\\d.,]* [KMGT]?B(?:/s)?\\b|\\d{1,2} [A-Z][a-z]{2} \\d{4}")

    /** Keeps "12.1 GB" and "16 Jan 2027" in that order inside right-to-left text. */
    private fun sizes(text: String): String = if (isRtl) size.replace(text) { "\u2066${it.value}\u2069" } else text

    /** Texts put together at run time, already looked up: templates are only matched once per text. */
    private val cache = LruCache<String, String>(1024)

    /**
     * A text that isn't in the table as it stands: several lines, parts joined by " · ", or a
     * template with values filled in ("Updated 5 min ago", "12 servers").
     */
    private fun compose(text: String, tb: Map<String, String>): String {
        if ('\n' in text) return text.split('\n').joinToString("\n") { t(it) }
        if (" · " in text) return text.split(" · ").joinToString(" · ") { part ->
            val core = part.trim()
            if (core.isEmpty()) part else part.replace(core, t(core))
        }
        for (p in patterns) {
            val m = p.regex.matchEntire(text) ?: continue
            var out = tb.getValue(p.key)
            m.groupValues.drop(1).forEachIndexed { i, v -> out = out.replace("{${p.args[i]}}", value(v, tb)) }
            return out
        }
        return text
    }

    /** A value inside a template: a known word, a country, or a smaller template such as "5 min ago". */
    private fun value(v: String, tb: Map<String, String>): String =
        tb[v] ?: countries[v] ?: if (v.firstOrNull()?.isDigit() == true) t(v) else v

    private class Pattern(val key: String, val args: List<String>, val regex: Regex)

    /** The table's templates as patterns, the most specific first. */
    private var patterns: List<Pattern> = emptyList()

    private val slot = Regex("\\{(\\d)\\}")

    private fun patternsOf(tb: Map<String, String>): List<Pattern> = tb.keys.filter { slot.containsMatchIn(it) }
        .sortedByDescending { slot.replace(it, "").length }
        .map { key ->
            // A short template that opens with a value ("{0} left") only takes numbers there, so
            // that it can't match somebody's own text.
            val short = key.startsWith("{") && slot.replace(key, "").length < 16
            val rx = StringBuilder()
            var at = 0
            slot.findAll(key).forEach { m ->
                rx.append(Regex.escape(key.substring(at, m.range.first)))
                rx.append(if (at == 0 && m.range.first == 0 && short) "([0-9][0-9.,]*(?: [KMGT]?B)?)" else "(.+?)")
                at = m.range.last + 1
            }
            rx.append(Regex.escape(key.substring(at)))
            Pattern(key, slot.findAll(key).map { it.groupValues[1] }.toList(), Regex(rx.toString()))
        }

    /** Country names in English to the chosen language. */
    private var countries: Map<String, String> = emptyMap()

    /** A country, "City, Country", or a list of countries. */
    fun country(name: String): String {
        val tb = table ?: return name
        return name.split(", ").joinToString(if (code == "fa") "، " else ", ") { tb[it] ?: countries[it] ?: it }
    }

    private fun countriesFor(code: String): Map<String, String> {
        val to = Locale.forLanguageTag(code)
        return Locale.getISOCountries().associate { c -> Locale("", c).let { it.getDisplayCountry(Locale.ENGLISH) to it.getDisplayCountry(to) } }
    }

    /** A translated template with {0}, {1}… filled in. */
    fun f(template: String, vararg args: Any?): String {
        var out = t(template)
        args.forEachIndexed { i, a -> out = out.replace("{$i}", a?.toString() ?: "") }
        return out
    }

    private fun tableFor(code: String): Map<String, String>? = when (code) {
        "fa" -> LangTables.fa
        "ru" -> LangTables.ru
        "zh" -> LangTables.zh
        else -> null
    }
}

/** Material's Text, translated. Persian is joined script: letter spacing is dropped for it. */
@Composable
fun Text(
    text: String,
    modifier: Modifier = Modifier,
    color: Color = Color.Unspecified,
    fontSize: TextUnit = TextUnit.Unspecified,
    fontStyle: FontStyle? = null,
    fontWeight: FontWeight? = null,
    fontFamily: FontFamily? = null,
    letterSpacing: TextUnit = TextUnit.Unspecified,
    textDecoration: TextDecoration? = null,
    textAlign: TextAlign? = null,
    lineHeight: TextUnit = TextUnit.Unspecified,
    overflow: TextOverflow = TextOverflow.Clip,
    softWrap: Boolean = true,
    maxLines: Int = Int.MAX_VALUE,
    minLines: Int = 1,
    onTextLayout: ((TextLayoutResult) -> Unit)? = null,
    style: TextStyle = LocalTextStyle.current,
) {
    val rtl = Lang.isRtl
    M3Text(
        Lang.t(text), modifier, color, fontSize, fontStyle, fontWeight, fontFamily,
        if (rtl) 0.sp else letterSpacing, textDecoration, textAlign, lineHeight, overflow, softWrap, maxLines, minLines,
        onTextLayout, if (rtl) style.copy(letterSpacing = 0.sp) else style,
    )
}

@Composable
fun Text(
    text: AnnotatedString,
    modifier: Modifier = Modifier,
    color: Color = Color.Unspecified,
    fontSize: TextUnit = TextUnit.Unspecified,
    fontWeight: FontWeight? = null,
    textAlign: TextAlign? = null,
    overflow: TextOverflow = TextOverflow.Clip,
    maxLines: Int = Int.MAX_VALUE,
    style: TextStyle = LocalTextStyle.current,
) {
    M3Text(text, modifier, color, fontSize, fontWeight = fontWeight, textAlign = textAlign, overflow = overflow, maxLines = maxLines, style = style)
}
