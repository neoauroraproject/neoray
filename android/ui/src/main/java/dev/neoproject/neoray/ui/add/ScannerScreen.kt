package dev.neoproject.neoray.ui.add

import dev.neoproject.neoray.ui.common.Lang
import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.Camera
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Button
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import dev.neoproject.neoray.ui.common.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import com.google.mlkit.vision.barcode.BarcodeScanner
import com.google.mlkit.vision.barcode.BarcodeScannerOptions
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import dev.neoproject.neoray.ui.theme.NeoIcons
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

private fun qrScanner(): BarcodeScanner =
    BarcodeScanning.getClient(BarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build())

/** Reads the QR codes in a picture (a screenshot from Telegram, say). Null when there is none. */
fun decodeQrFromImage(context: Context, uri: Uri, onResult: (String?) -> Unit) {
    val image = runCatching { InputImage.fromFilePath(context, uri) }.getOrElse { onResult(null); return }
    val scanner = qrScanner()
    scanner.process(image)
        .addOnSuccessListener { codes ->
            onResult(codes.mapNotNull { it.rawValue?.trim() }.filter { it.isNotEmpty() }.joinToString("\n").ifEmpty { null })
        }
        .addOnFailureListener { onResult(null) }
        .addOnCompleteListener { scanner.close() }
}

/** Full-screen camera that closes on the first QR code it reads. */
@Composable
fun ScannerScreen(onResult: (String) -> Unit, onPhoto: () -> Unit, onClose: () -> Unit) {
    val context = LocalContext.current
    var granted by remember {
        mutableStateOf(ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED)
    }
    var asked by remember { mutableStateOf(false) }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted = it; asked = true }
    LaunchedEffect(Unit) { if (!granted) permission.launch(Manifest.permission.CAMERA) }

    Box(Modifier.fillMaxSize().background(Color.Black)) {
        if (granted) CameraPreview(onResult) else if (asked) NoCamera(onRetry = { permission.launch(Manifest.permission.CAMERA) }, onPhoto = onPhoto)
        if (granted) ScanOverlay()

        // Top: close, title.
        Row(
            Modifier.fillMaxWidth().windowInsetsPadding(WindowInsets.statusBars).padding(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            IconButton(onClick = onClose, colors = IconButtonDefaults.iconButtonColors(containerColor = Color.White.copy(alpha = 0.14f), contentColor = Color.White)) {
                Icon(NeoIcons.Close, Lang.t("Close"))
            }
            Spacer(Modifier.width(12.dp))
            Text("Scan a QR code", style = MaterialTheme.typography.titleMedium, color = Color.White)
        }

        // Bottom: hint and the photo picker.
        Column(
            Modifier.align(Alignment.BottomCenter).fillMaxWidth().windowInsetsPadding(WindowInsets.navigationBars).padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Text(
                "Point at a server, subscription or WireGuard QR code. It's added the moment it's read.",
                style = MaterialTheme.typography.bodyMedium, color = Color.White.copy(alpha = 0.8f), textAlign = TextAlign.Center,
            )
            Spacer(Modifier.height(16.dp))
            FilledTonalButton(onClick = onPhoto) {
                Icon(NeoIcons.Upload, null, Modifier.size(18.dp)); Spacer(Modifier.width(8.dp)); Text("Choose a photo")
            }
        }
    }
}

@Composable
private fun NoCamera(onRetry: () -> Unit, onPhoto: () -> Unit) {
    Column(
        Modifier.fillMaxSize().padding(32.dp),
        verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Icon(NeoIcons.Qr, null, Modifier.size(56.dp), tint = Color.White)
        Spacer(Modifier.height(16.dp))
        Text("Neoray needs the camera to read QR codes", style = MaterialTheme.typography.titleMedium, color = Color.White, textAlign = TextAlign.Center)
        Spacer(Modifier.height(8.dp))
        Text("Or pick a screenshot of the code instead.", style = MaterialTheme.typography.bodyMedium, color = Color.White.copy(alpha = 0.7f))
        Spacer(Modifier.height(20.dp))
        Button(onClick = onRetry) { Text("Allow camera") }
    }
}

@Composable
private fun CameraPreview(onResult: (String) -> Unit) {
    val context = LocalContext.current
    val lifecycle = LocalLifecycleOwner.current
    val haptics = LocalHapticFeedback.current
    val done = remember { AtomicBoolean(false) }
    val executor = remember { Executors.newSingleThreadExecutor() }
    val scanner = remember { qrScanner() }
    var camera by remember { mutableStateOf<Camera?>(null) }
    var torch by remember { mutableStateOf(false) }

    DisposableEffect(Unit) {
        onDispose {
            runCatching { ProcessCameraProvider.getInstance(context).get().unbindAll() }
            scanner.close()
            executor.shutdown()
        }
    }

    AndroidView(
        modifier = Modifier.fillMaxSize(),
        factory = { ctx ->
            val view = PreviewView(ctx).apply {
                scaleType = PreviewView.ScaleType.FILL_CENTER
                // A TextureView: a SurfaceView would sit behind the black Compose background.
                implementationMode = PreviewView.ImplementationMode.COMPATIBLE
            }
            val future = ProcessCameraProvider.getInstance(ctx)
            future.addListener({
                val provider = future.get()
                val preview = Preview.Builder().build().also { it.setSurfaceProvider(view.surfaceProvider) }
                val analysis = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST).build()
                analysis.setAnalyzer(executor) { proxy ->
                    val media = proxy.image
                    if (media == null || done.get()) { proxy.close(); return@setAnalyzer }
                    scanner.process(InputImage.fromMediaImage(media, proxy.imageInfo.rotationDegrees))
                        .addOnSuccessListener { codes ->
                            val text = codes.firstNotNullOfOrNull { it.rawValue?.trim()?.takeIf { v -> v.isNotEmpty() } }
                            if (text != null && done.compareAndSet(false, true)) {
                                haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                                onResult(text)
                            }
                        }
                        .addOnCompleteListener { proxy.close() }
                }
                runCatching {
                    provider.unbindAll()
                    camera = provider.bindToLifecycle(lifecycle, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
                }
            }, ContextCompat.getMainExecutor(ctx))
            view
        },
    )

    // Torch, bottom-right above the hint.
    if (camera?.cameraInfo?.hasFlashUnit() == true) Box(Modifier.fillMaxSize()) {
        IconButton(
            onClick = { torch = !torch; camera?.cameraControl?.enableTorch(torch) },
            modifier = Modifier.align(Alignment.TopEnd).windowInsetsPadding(WindowInsets.statusBars).padding(8.dp),
            colors = IconButtonDefaults.iconButtonColors(
                containerColor = if (torch) Color.White else Color.White.copy(alpha = 0.14f),
                contentColor = if (torch) Color.Black else Color.White,
            ),
        ) { Icon(NeoIcons.Bolt, Lang.t("Torch")) }
    }
}

/** Dims everything but a rounded window; corner brackets and a sweeping line inside it. */
@Composable
private fun ScanOverlay() {
    val infinite = rememberInfiniteTransition(label = "scan")
    val sweep by infinite.animateFloat(0f, 1f, infiniteRepeatable(tween(1800, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "line")
    val accent = MaterialTheme.colorScheme.primary
    Canvas(Modifier.fillMaxSize().graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }) {
        val side = size.minDimension * 0.68f
        val left = (size.width - side) / 2
        val top = (size.height - side) / 2 - size.height * 0.04f
        val radius = 32.dp.toPx()
        drawRect(Color.Black.copy(alpha = 0.55f))
        drawRoundRect(Color.Transparent, Offset(left, top), Size(side, side), CornerRadius(radius), blendMode = BlendMode.Clear)

        // Corner brackets.
        val len = side * 0.16f
        val w = 5.dp.toPx()
        val path = Path().apply {
            fun corner(x: Float, y: Float, dx: Float, dy: Float) {
                moveTo(x, y + dy * len); lineTo(x, y + dy * radius)
                quadraticBezierTo(x, y, x + dx * radius, y); lineTo(x + dx * len, y)
            }
            corner(left, top, 1f, 1f)
            corner(left + side, top, -1f, 1f)
            corner(left, top + side, 1f, -1f)
            corner(left + side, top + side, -1f, -1f)
        }
        drawPath(path, Color.White, style = Stroke(w, cap = StrokeCap.Round))

        // The sweeping line, fading at its ends.
        val y = top + side * (0.1f + 0.8f * sweep)
        drawLine(
            Brush.horizontalGradient(listOf(Color.Transparent, accent, Color.White, accent, Color.Transparent), left, left + side),
            Offset(left + 16.dp.toPx(), y), Offset(left + side - 16.dp.toPx(), y), strokeWidth = 3.dp.toPx(), cap = StrokeCap.Round,
        )
        drawRect(
            Brush.verticalGradient(listOf(Color.Transparent, accent.copy(alpha = 0.18f)), startY = y - 60.dp.toPx(), endY = y),
            topLeft = Offset(left + 16.dp.toPx(), y - 60.dp.toPx()), size = Size(side - 32.dp.toPx(), 60.dp.toPx()),
        )
    }
}
