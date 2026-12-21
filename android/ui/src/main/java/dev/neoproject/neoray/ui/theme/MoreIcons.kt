package dev.neoproject.neoray.ui.theme

import androidx.compose.ui.graphics.vector.ImageVector

/** Line icons the Windows set has no counterpart for, drawn the same way (24 × 24 strokes). */
object MoreIcons {
    val Grid: ImageVector by lazy { strokeIcon("Grid", "M4 4h6v6H4z M14 4h6v6h-6z M4 14h6v6H4z M14 14h6v6h-6z") }
    val Servers: ImageVector by lazy {
        strokeIcon(
            "Servers",
            "M5 3h14a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z " +
                "M5 14h14a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2z M7 6.5h.01 M7 17.5h.01",
        )
    }
    val Chip: ImageVector by lazy { strokeIcon("Chip", "M7 7h10v10H7z M10 2v3 M14 2v3 M10 19v3 M14 19v3 M2 10h3 M2 14h3 M19 10h3 M19 14h3") }
    val Database: ImageVector by lazy {
        strokeIcon("Database", "M12 8c4.4 0 8-1.3 8-3s-3.6-3-8-3-8 1.3-8 3 3.6 3 8 3z M4 5v14c0 1.7 3.6 3 8 3s8-1.3 8-3V5 M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3")
    }
    val Moon: ImageVector by lazy { strokeIcon("Moon", "M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z") }
    val Ban: ImageVector by lazy { strokeIcon("Ban", "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18z M5.6 5.6l12.8 12.8") }
    val Sort: ImageVector by lazy { strokeIcon("Sort", "M4 6h16 M7 12h10 M10 18h4") }
    val Split: ImageVector by lazy { strokeIcon("Split", "M4 12h6 M10 12l4-6h6 M10 12l4 6h6 M17 3l3 3-3 3 M17 15l3 3-3 3") }
    val Rocket: ImageVector by lazy {
        strokeIcon("Rocket", "M5 15c-1.5 1.3-2 5-2 5s3.7-.5 5-2 M14 4c3-1 6-1 6-1s0 3-1 6l-6 6-5-5 6-6z M9 10H5l3-3h4 M14 15v4l3-3v-4")
    }
    val Info: ImageVector by lazy { strokeIcon("InfoCircle", "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18z M12 11v5 M12 8h.01") }
    val Alert: ImageVector by lazy { strokeIcon("Alert", "M10.3 3.9 2.4 18a2 2 0 0 0 1.7 3h15.8a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z M12 9v4 M12 17h.01") }
}
