package dev.neoproject.neoray.ui.common

import android.content.Context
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

    fun init(context: Context) {
        code = context.getSharedPreferences("neoray_ui", Context.MODE_PRIVATE).getString("lang", "en") ?: "en"
        table = tableFor(code)
        if (table == null) code = "en"
    }

    fun save(context: Context, newCode: String) {
        context.getSharedPreferences("neoray_ui", Context.MODE_PRIVATE).edit().putString("lang", newCode).apply()
    }

    fun t(english: String): String {
        val tb = table ?: return english
        tb[english]?.let { return it }
        // "Title\nbody" notices: translate each line.
        if ('\n' in english) return english.split('\n').joinToString("\n") { tb[it] ?: it }
        return english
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
