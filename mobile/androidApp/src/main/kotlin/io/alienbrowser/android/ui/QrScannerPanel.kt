package io.alienbrowser.android.ui

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.annotation.OptIn
import androidx.camera.core.CameraSelector
import androidx.camera.core.ExperimentalGetImage
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

@OptIn(ExperimentalGetImage::class)
@Composable
fun QrScannerPanel(
    onQrScanned: (String) -> Unit,
    onClose: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current
    var hasCameraPermission by remember {
        mutableStateOf(
            ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) ==
                PackageManager.PERMISSION_GRANTED
        )
    }

    val launcher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
        onResult = { granted -> hasCameraPermission = granted },
    )

    Column(
        modifier = modifier
            .fillMaxWidth()
            .background(Tactical.PanelBg)
            .border(1.dp, Tactical.AmberBorder, Tactical.Sharp)
            .padding(10.dp),
    ) {
        if (!hasCameraPermission) {
            Text("CAMERA PERMISSION REQUIRED FOR QR SCAN", style = Tactical.MonoHeader)
            Spacer(Modifier.height(6.dp))
            Text(
                "Scanning runs 100% on-device via ML Kit — no images ever leave your phone.",
                style = Tactical.MonoSmall,
            )
            Spacer(Modifier.height(10.dp))
            Box(
                modifier = Modifier
                    .background(Tactical.GreenDark)
                    .border(1.dp, Tactical.GreenBorder, Tactical.Sharp)
                    .clickable { launcher.launch(Manifest.permission.CAMERA) }
                    .padding(horizontal = 14.dp, vertical = 10.dp),
            ) {
                Text("ALLOW CAMERA", style = Tactical.MonoHeader.copy(color = Tactical.Green))
            }
            return
        }

        val executor = remember { Executors.newSingleThreadExecutor() }
        val handled = remember { AtomicBoolean(false) }

        DisposableEffect(Unit) {
            onDispose { executor.shutdown() }
        }

        Box(
            modifier = Modifier
                .fillMaxWidth()
                .height(260.dp)
                .border(1.dp, Tactical.AmberBorder, Tactical.Sharp),
        ) {
            AndroidView(
                modifier = Modifier.fillMaxSize(),
                factory = { ctx ->
                    val previewView = PreviewView(ctx)
                    val cameraProviderFuture = ProcessCameraProvider.getInstance(ctx)
                    cameraProviderFuture.addListener({
                        val provider = cameraProviderFuture.get()
                        val preview = Preview.Builder().build().also {
                            it.surfaceProvider = previewView.surfaceProvider
                        }
                        val scanner = BarcodeScanning.getClient()
                        val analysis = ImageAnalysis.Builder()
                            .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                            .build()
                        analysis.setAnalyzer(executor) { imageProxy ->
                            val mediaImage = imageProxy.image
                            if (mediaImage != null && !handled.get()) {
                                val input = InputImage.fromMediaImage(
                                    mediaImage,
                                    imageProxy.imageInfo.rotationDegrees,
                                )
                                scanner.process(input)
                                    .addOnSuccessListener { barcodes ->
                                        for (bc in barcodes) {
                                            if (bc.format == Barcode.FORMAT_QR_CODE) {
                                                val raw = bc.rawValue.orEmpty()
                                                if (raw.startsWith("alien://pair?", ignoreCase = true) &&
                                                    handled.compareAndSet(false, true)
                                                ) {
                                                    onQrScanned(raw)
                                                }
                                            }
                                        }
                                    }
                                    .addOnCompleteListener { imageProxy.close() }
                            } else {
                                imageProxy.close()
                            }
                        }
                        try {
                            provider.unbindAll()
                            provider.bindToLifecycle(
                                lifecycleOwner,
                                CameraSelector.DEFAULT_BACK_CAMERA,
                                preview,
                                analysis,
                            )
                        } catch (_: Throwable) {
                        }
                    }, ContextCompat.getMainExecutor(ctx))
                    previewView
                },
            )

            Box(
                modifier = Modifier
                    .align(Alignment.TopEnd)
                    .padding(8.dp)
                    .background(Tactical.Obsidian.copy(alpha = 0.85f))
                    .border(1.dp, Tactical.SteelBorder, Tactical.Sharp)
                    .clickable { onClose() }
                    .padding(horizontal = 10.dp, vertical = 6.dp),
            ) {
                Text("CLOSE CAM", style = Tactical.MonoSmall.copy(color = Tactical.Amber))
            }
        }
        Spacer(Modifier.height(6.dp))
        Text("Point at the QR code inside Desktop PAIR MOBILE or `AlienBrowser --server`.", style = Tactical.MonoSmall)
    }
}
