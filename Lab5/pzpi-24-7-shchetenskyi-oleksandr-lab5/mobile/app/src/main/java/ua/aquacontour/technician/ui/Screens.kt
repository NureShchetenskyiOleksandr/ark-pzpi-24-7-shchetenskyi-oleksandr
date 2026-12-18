package ua.aquacontour.technician.ui

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ExperimentalGetImage
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.listSaver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.snapshots.SnapshotStateList
import androidx.compose.runtime.toMutableStateList
import androidx.compose.runtime.setValue
import androidx.compose.runtime.collectAsState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import com.google.mlkit.vision.barcode.BarcodeScannerOptions
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import ua.aquacontour.technician.R
import ua.aquacontour.technician.domain.BuildResult
import ua.aquacontour.technician.domain.MeasurementDraft
import ua.aquacontour.technician.domain.Problem
import ua.aquacontour.technician.domain.Quantity
import ua.aquacontour.technician.domain.ReportBuilder
import ua.aquacontour.technician.domain.TimeFormat
import ua.aquacontour.technician.domain.UnitSystem
import java.io.File
import java.time.Instant
import java.util.Locale
import java.util.UUID

// ---------- вхід ----------

@Composable
fun LoginScreen(vm: MainViewModel) {
    val busy by vm.busy.collectAsState()
    var server by remember { mutableStateOf(vm.prefs.serverUrl) }
    var email by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    var selfSigned by remember { mutableStateOf(vm.prefs.allowSelfSigned) }
    var error by remember { mutableStateOf<String?>(null) }
    val networkText = stringResource(R.string.network_error)

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(20.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Text(stringResource(R.string.login_title), style = MaterialTheme.typography.headlineSmall)
        OutlinedTextField(server, { server = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.server_url)) }, singleLine = true)
        OutlinedTextField(email, { email = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.email)) }, singleLine = true,
            keyboardOptions = androidx.compose.foundation.text.KeyboardOptions(keyboardType = KeyboardType.Email))
        OutlinedTextField(password, { password = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.password)) },
            singleLine = true, visualTransformation = PasswordVisualTransformation())
        Row(verticalAlignment = Alignment.CenterVertically) {
            Switch(selfSigned, { selfSigned = it })
            Text(stringResource(R.string.trust_self_signed), Modifier.padding(start = 8.dp), style = MaterialTheme.typography.bodySmall)
        }
        error?.let { Text(it, color = MaterialTheme.colorScheme.error) }
        Button(
            onClick = {
                vm.prefs.serverUrl = server
                vm.prefs.allowSelfSigned = selfSigned
                error = null
                vm.login(email.trim(), password) { detail -> error = if (detail.isEmpty()) networkText else detail }
            },
            enabled = !busy && email.isNotBlank() && password.isNotEmpty(),
        ) { Text(stringResource(R.string.sign_in)) }
    }
}

// ---------- завдання ----------

@Composable
fun TasksScreen(vm: MainViewModel) {
    val open by vm.openTask.collectAsState()
    val tasks by vm.tasks.collectAsState()
    val current = tasks.firstOrNull { it.task.id == open }
    if (current != null) {
        TaskDetailScreen(vm, current)
        return
    }

    val pending by vm.pendingCount.collectAsState()
    val failed by vm.failedReports.collectAsState()
    val selected by vm.selectedObject.collectAsState()
    val busy by vm.busy.collectAsState()
    val locale = LocalContext.current.resources.configuration.locales[0] ?: Locale.getDefault()

    LazyColumn(Modifier.fillMaxSize().padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        item {
            Text(stringResource(R.string.tasks_title), style = MaterialTheme.typography.headlineSmall)
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(stringResource(R.string.pending_sync, pending), Modifier.weight(1f))
                OutlinedButton(onClick = { vm.sync() }, enabled = !busy) { Text(stringResource(R.string.sync_now)) }
            }
            if (selected != null) {
                TextButton(onClick = { vm.clearObjectFilter() }) { Text(stringResource(R.string.clear_filter)) }
            }
        }
        items(failed) { report ->
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(10.dp)) {
                    Text(stringResource(R.string.pending_error, report.error ?: ""), color = MaterialTheme.colorScheme.error)
                    TextButton(onClick = { vm.discardReport(report.clientRequestId) }) { Text(stringResource(R.string.discard)) }
                }
            }
        }
        if (tasks.isEmpty()) item { Text(stringResource(R.string.no_tasks)) }
        items(tasks, key = { it.task.id }) { item ->
            Card(Modifier.fillMaxWidth().clickable { vm.open(item.task.id) }) {
                Column(Modifier.padding(12.dp)) {
                    Text(item.task.title, style = MaterialTheme.typography.titleMedium)
                    Text(item.obj?.name ?: "", style = MaterialTheme.typography.bodyMedium)
                    Text(stringResource(R.string.due, formatDue(item.task.dueDate, item.obj?.timeZone, locale)),
                        style = MaterialTheme.typography.bodySmall)
                }
            }
        }
    }
}

/** Строк завдання - календарна дата; показується у форматі мови застосунку. */
private fun formatDue(date: String, zone: String?, locale: Locale): String = try {
    val parsed = java.time.LocalDate.parse(date)
    java.time.format.DateTimeFormatter.ofLocalizedDate(java.time.format.FormatStyle.MEDIUM).withLocale(locale)
        .withZone(TimeFormat.zone(zone)).format(parsed)
} catch (e: Exception) {
    date
}

private val checksSaver = listSaver<SnapshotStateList<Boolean>, Boolean>(
    save = { it.toList() },
    restore = { it.toMutableStateList() },
)

private val draftsSaver = listSaver<SnapshotStateList<MeasurementDraft>, String>(
    save = { list -> list.flatMap { listOf(it.quantity.name, it.name, it.value, it.customUnit) } },
    restore = { saved ->
        saved.chunked(4).map { MeasurementDraft(Quantity.valueOf(it[0]), it[1], it[2], it[3]) }.toMutableStateList()
    },
)

@Composable
fun TaskDetailScreen(vm: MainViewModel, item: TaskItem) {
    val context = LocalContext.current
    val system = UnitSystem.parse(item.obj?.unitSystem)
    val checklistTexts = listOf(R.string.check_intake, R.string.check_filter, R.string.check_stop, R.string.check_level)
        .map { stringResource(it) }
    // rememberSaveable: камера відкривається окремим застосунком, і система може перестворити
    // екран; введене технік не має втрачати.
    val checks = rememberSaveable(item.task.id, saver = checksSaver) {
        mutableStateListOf(*Array(checklistTexts.size) { false })
    }
    val drafts = rememberSaveable(item.task.id, saver = draftsSaver) { mutableStateListOf(MeasurementDraft()) }
    var notes by rememberSaveable(item.task.id) { mutableStateOf("") }
    var problemText by remember { mutableStateOf<String?>(null) }
    val takenPhotos by vm.takenPhotos.collectAsState()
    val taskPhotos = takenPhotos[item.task.id] ?: 0
    var pendingPath by rememberSaveable { mutableStateOf<String?>(null) }

    val quantityNames = mapOf(
        Quantity.Ph to stringResource(R.string.quantity_ph), Quantity.Temperature to stringResource(R.string.quantity_temperature),
        Quantity.Level to stringResource(R.string.quantity_level), Quantity.Flow to stringResource(R.string.quantity_flow),
        Quantity.Current to stringResource(R.string.quantity_current), Quantity.Custom to stringResource(R.string.quantity_custom),
    )
    val emptyText = stringResource(R.string.problem_empty)
    val numberFmt = stringResource(R.string.problem_number)
    val nameFmt = stringResource(R.string.problem_name)
    val unitFmt = stringResource(R.string.problem_unit)

    val takePicture = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { ok ->
        pendingPath?.let { File(it) }?.let { file -> if (ok) vm.addPhoto(item.task.id, file) else file.delete() }
        pendingPath = null
    }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) launchCamera(context, takePicture) { pendingPath = it.absolutePath }
    }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        TextButton(onClick = { vm.open(null) }) { Text(stringResource(R.string.back)) }
        Text(item.task.title, style = MaterialTheme.typography.headlineSmall)
        Text(item.obj?.name.orEmpty() + (item.obj?.address?.let { " · $it" } ?: ""))
        Text(stringResource(R.string.due_in_zone, item.obj?.name.orEmpty(), item.obj?.timeZone ?: "UTC"), style = MaterialTheme.typography.bodySmall)
        Text(stringResource(R.string.units_system, stringResource(if (system == UnitSystem.Imperial) R.string.units_imperial else R.string.units_metric)),
            style = MaterialTheme.typography.bodySmall)

        Text(stringResource(R.string.checklist_title), style = MaterialTheme.typography.titleMedium)
        checklistTexts.forEachIndexed { index, text ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(checks[index], { checks[index] = it })
                Text(text)
            }
        }

        Text(stringResource(R.string.measurements_title), style = MaterialTheme.typography.titleMedium)
        drafts.forEachIndexed { index, draft ->
            MeasurementRow(draft, system, quantityNames, onChange = { drafts[index] = it }, onRemove = if (drafts.size > 1) ({ drafts.removeAt(index) }) else null)
        }
        OutlinedButton(onClick = { drafts.add(MeasurementDraft()) }) { Text(stringResource(R.string.add_measurement)) }

        OutlinedTextField(notes, { notes = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.notes)) }, minLines = 2)

        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = {
                if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
                    launchCamera(context, takePicture) { pendingPath = it.absolutePath }
                } else permission.launch(Manifest.permission.CAMERA)
            }) { Text(stringResource(R.string.take_photo)) }
            Text(stringResource(R.string.photos_title, taskPhotos))
        }

        problemText?.let { Text(it, color = MaterialTheme.colorScheme.error) }
        Button(onClick = {
            val result = ReportBuilder.build(
                checklist = checklistTexts.zip(checks.toList()),
                measurements = drafts.toList(), notes = notes, system = system,
                quantityName = { quantityNames.getValue(it) },
            )
            when (result) {
                is BuildResult.Ok -> vm.saveReport(item.task.id, result.request)
                is BuildResult.Invalid -> problemText = when (result.problem) {
                    Problem.EmptyReport -> emptyText
                    Problem.BadNumber -> numberFmt.format(result.row + 1)
                    Problem.MissingName -> nameFmt.format(result.row + 1)
                    Problem.MissingUnit -> unitFmt.format(result.row + 1)
                }
            }
        }, modifier = Modifier.fillMaxWidth()) { Text(stringResource(R.string.save_report)) }
    }
}

private fun launchCamera(
    context: android.content.Context,
    launcher: androidx.activity.result.ActivityResultLauncher<android.net.Uri>,
    remember: (File) -> Unit,
) {
    val directory = File(context.filesDir, "photos").apply { mkdirs() }
    val file = File(directory, UUID.randomUUID().toString() + ".jpg")
    remember(file)
    launcher.launch(FileProvider.getUriForFile(context, context.packageName + ".files", file))
}

@Composable
private fun MeasurementRow(
    draft: MeasurementDraft,
    system: UnitSystem,
    names: Map<Quantity, String>,
    onChange: (MeasurementDraft) -> Unit,
    onRemove: (() -> Unit)?,
) {
    var menu by remember { mutableStateOf(false) }
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    OutlinedButton(onClick = { menu = true }) { Text(names.getValue(draft.quantity)) }
                    DropdownMenu(menu, { menu = false }) {
                        Quantity.entries.forEach { q ->
                            DropdownMenuItem(text = { Text(names.getValue(q)) }, onClick = { onChange(draft.copy(quantity = q)); menu = false })
                        }
                    }
                }
                onRemove?.let { TextButton(onClick = it) { Text("✕") } }
            }
            if (draft.quantity == Quantity.Custom) {
                OutlinedTextField(draft.name, { onChange(draft.copy(name = it)) }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.measurement_name)) }, singleLine = true)
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(draft.value, { onChange(draft.copy(value = it)) }, Modifier.weight(1f), label = { Text(stringResource(R.string.measurement_value)) },
                    singleLine = true, keyboardOptions = androidx.compose.foundation.text.KeyboardOptions(keyboardType = KeyboardType.Decimal))
                if (draft.quantity == Quantity.Custom) {
                    OutlinedTextField(draft.customUnit, { onChange(draft.copy(customUnit = it)) }, Modifier.weight(1f), label = { Text(stringResource(R.string.measurement_unit)) }, singleLine = true)
                } else {
                    Text(draft.quantity.unit(system), Modifier.align(Alignment.CenterVertically).weight(0.5f))
                }
            }
        }
    }
}

// ---------- QR-код ----------

@Composable
fun ScanScreen(vm: MainViewModel, onFound: () -> Unit) {
    val context = LocalContext.current
    var granted by remember { mutableStateOf(ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted = it }
    var manual by remember { mutableStateOf("") }
    var handled by remember { mutableStateOf(false) }

    // Прокрутка потрібна, щоб клавіатура не ховала поле ручного введення під зображенням камери.
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(stringResource(R.string.scan_title), style = MaterialTheme.typography.headlineSmall)
        if (granted) {
            Text(stringResource(R.string.scan_hint))
            QrScanner(Modifier.fillMaxWidth().height(220.dp)) { code ->
                if (!handled) {
                    handled = true
                    vm.onQr(code) { found -> if (found) onFound() else handled = false }
                }
            }
        } else {
            Text(stringResource(R.string.camera_permission))
            Button(onClick = { permission.launch(Manifest.permission.CAMERA) }) { Text(stringResource(R.string.grant)) }
        }
        OutlinedTextField(manual, { manual = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.manual_qr)) }, singleLine = true)
        Button(onClick = { vm.onQr(manual) { if (it) onFound() } }, enabled = manual.isNotBlank()) { Text(stringResource(R.string.find)) }
    }
}

@OptIn(ExperimentalGetImage::class)
@Composable
private fun QrScanner(modifier: Modifier, onCode: (String) -> Unit) {
    val lifecycleOwner = LocalLifecycleOwner.current
    AndroidView(modifier = modifier, factory = { context ->
        val previewView = PreviewView(context)
        val providerFuture = ProcessCameraProvider.getInstance(context)
        providerFuture.addListener({
            val provider = providerFuture.get()
            val preview = Preview.Builder().build().also { it.setSurfaceProvider(previewView.surfaceProvider) }
            val scanner = BarcodeScanning.getClient(
                BarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build(),
            )
            val analysis = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST).build()
            analysis.setAnalyzer(ContextCompat.getMainExecutor(context)) { proxy ->
                val media = proxy.image
                if (media == null) {
                    proxy.close()
                } else {
                    scanner.process(InputImage.fromMediaImage(media, proxy.imageInfo.rotationDegrees))
                        .addOnSuccessListener { codes -> codes.firstOrNull()?.rawValue?.let(onCode) }
                        .addOnCompleteListener { proxy.close() }
                }
            }
            provider.unbindAll()
            provider.bindToLifecycle(lifecycleOwner, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
        }, ContextCompat.getMainExecutor(context))
        previewView
    })
}
