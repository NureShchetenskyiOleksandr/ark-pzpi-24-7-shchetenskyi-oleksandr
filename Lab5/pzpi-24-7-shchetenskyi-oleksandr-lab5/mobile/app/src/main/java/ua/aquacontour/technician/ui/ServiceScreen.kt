package ua.aquacontour.technician.ui

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.collectAsState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch
import ua.aquacontour.technician.R
import ua.aquacontour.technician.ble.BleState
import ua.aquacontour.technician.ble.FoundDevice
import ua.aquacontour.technician.ble.Reason

/** Рядок консолі для показу: секрети (PIN, паролі, ключі) приховуються. */
internal fun maskSecrets(command: String): String {
    val words = command.trim().split(Regex("\\s+"))
    return when (words.firstOrNull()) {
        "unlock", "key", "pin" -> words.take(1).joinToString(" ") + " ******"
        "wifi" -> if (words.size >= 3) words.take(2).joinToString(" ") + " ******" else command
        else -> command
    }
}

private fun blePermissions(): Array<String> =
    if (Build.VERSION.SDK_INT >= 31) arrayOf(Manifest.permission.BLUETOOTH_SCAN, Manifest.permission.BLUETOOTH_CONNECT)
    else arrayOf(Manifest.permission.ACCESS_FINE_LOCATION)

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun ServiceScreen(vm: MainViewModel) {
    val ble = vm.ble
    val state by ble.state.collectAsState()
    val devices by ble.devices.collectAsState()
    val scope = rememberCoroutineScope()
    val log = remember { mutableStateListOf<Pair<String, String>>() }
    var busy by remember { mutableStateOf(false) }
    val noReply = stringResource(R.string.no_reply)

    val permissions = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { result ->
        if (result.values.all { it }) ble.startScan()
    }

    fun run(command: String) {
        if (busy) return
        scope.launch {
            busy = true
            val reply = ble.send(command) ?: noReply
            log.add(maskSecrets(command) to reply)
            busy = false
        }
    }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(stringResource(R.string.service_title), style = MaterialTheme.typography.headlineSmall)

        when (val s = state) {
            is BleState.Connected -> {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(stringResource(R.string.connected_to, s.name), Modifier.weight(1f))
                    OutlinedButton(onClick = { ble.disconnect() }) { Text(stringResource(R.string.disconnect)) }
                }
                ConnectedPanel(::run, busy)
            }
            else -> {
                Text(stringResource(R.string.ble_hint), style = MaterialTheme.typography.bodySmall)
                when (s) {
                    BleState.Scanning -> Text(stringResource(R.string.scanning))
                    BleState.Connecting -> Text(stringResource(R.string.connecting))
                    is BleState.Failed -> Text(
                        stringResource(when (s.reason) {
                            Reason.Unavailable -> R.string.ble_unavailable
                            Reason.ConnectFailed -> R.string.ble_failed_connect
                            Reason.ServiceMissing -> R.string.ble_failed_service
                            Reason.Disconnected -> R.string.ble_failed_disconnected
                        }),
                        color = MaterialTheme.colorScheme.error,
                    )
                    else -> {}
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Button(onClick = { permissions.launch(blePermissions()) }) { Text(stringResource(R.string.scan_devices)) }
                    OutlinedButton(onClick = { ble.stopScan() }) { Text(stringResource(R.string.stop_scan)) }
                }
                if (devices.isNotEmpty()) Text(stringResource(R.string.devices_found), style = MaterialTheme.typography.titleMedium)
                devices.forEach { DeviceRow(it) { ble.connect(it.address, it.name) } }
            }
        }

        if (log.isNotEmpty()) {
            Text(stringResource(R.string.console_title), style = MaterialTheme.typography.titleMedium)
            Card(Modifier.fillMaxWidth()) {
                Column(Modifier.padding(8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    log.takeLast(12).forEach { (command, reply) ->
                        Text("> $command", fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.bodySmall)
                        Text(reply, fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
        }
    }
}

@Composable
private fun DeviceRow(device: FoundDevice, onConnect: () -> Unit) {
    Card(Modifier.fillMaxWidth()) {
        Row(Modifier.padding(10.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(device.name)
                Text("${device.address}  ${device.rssi} dBm", style = MaterialTheme.typography.bodySmall)
            }
            Button(onClick = onConnect) { Text(stringResource(R.string.connect)) }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
private fun ConnectedPanel(run: (String) -> Unit, busy: Boolean) {
    var pin by remember { mutableStateOf("") }
    var ssid by remember { mutableStateOf("") }
    var wifiPassword by remember { mutableStateOf("") }
    var host by remember { mutableStateOf("") }
    var port by remember { mutableStateOf("") }
    var tls by remember { mutableStateOf(false) }
    var key by remember { mutableStateOf("") }
    var limitName by remember { mutableStateOf("minlevel") }
    var limitValue by remember { mutableStateOf("") }
    var menu by remember { mutableStateOf(false) }

    val limits = listOf(
        "minlevel" to R.string.limit_minlevel, "minflow" to R.string.limit_minflow, "maxrun" to R.string.limit_maxrun,
        "hysteresis" to R.string.limit_hysteresis, "dryrun" to R.string.limit_dryrun, "maxcurrent" to R.string.limit_maxcurrent,
    )

    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                OutlinedButton(onClick = { run("status") }, enabled = !busy) { Text(stringResource(R.string.btn_status)) }
                OutlinedButton(onClick = { run("diag") }, enabled = !busy) { Text(stringResource(R.string.btn_diag)) }
                OutlinedButton(onClick = { run("show") }, enabled = !busy) { Text(stringResource(R.string.btn_show)) }
                OutlinedButton(onClick = { run("log") }, enabled = !busy) { Text(stringResource(R.string.btn_log)) }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(pin, { pin = it.filter(Char::isDigit).take(12) }, Modifier.weight(1f),
                    label = { Text(stringResource(R.string.unlock_pin)) }, singleLine = true,
                    visualTransformation = PasswordVisualTransformation(),
                    keyboardOptions = androidx.compose.foundation.text.KeyboardOptions(keyboardType = KeyboardType.NumberPassword))
                Button(onClick = { run("unlock $pin"); pin = "" }, enabled = !busy && pin.length >= 6) { Text(stringResource(R.string.unlock)) }
            }
        }
    }

    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(stringResource(R.string.wifi_title), style = MaterialTheme.typography.titleMedium)
            OutlinedTextField(ssid, { ssid = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.ssid)) }, singleLine = true)
            OutlinedTextField(wifiPassword, { wifiPassword = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.wifi_password)) },
                singleLine = true, visualTransformation = PasswordVisualTransformation())
            Button(onClick = { run(if (wifiPassword.isEmpty()) "wifi $ssid" else "wifi $ssid $wifiPassword"); wifiPassword = "" },
                enabled = !busy && ssid.isNotBlank() && !ssid.contains(' ') && !wifiPassword.contains(' ')) { Text(stringResource(R.string.apply)) }

            Text(stringResource(R.string.server_title), style = MaterialTheme.typography.titleMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(host, { host = it.trim() }, Modifier.weight(2f), label = { Text(stringResource(R.string.host)) }, singleLine = true)
                OutlinedTextField(port, { port = it.filter(Char::isDigit).take(5) }, Modifier.weight(1f), label = { Text(stringResource(R.string.port)) }, singleLine = true,
                    keyboardOptions = androidx.compose.foundation.text.KeyboardOptions(keyboardType = KeyboardType.Number))
                Switch(tls, { tls = it })
                Text(stringResource(R.string.tls))
            }
            Button(onClick = { run("server $host $port" + if (tls) " tls" else "") },
                enabled = !busy && host.isNotBlank() && port.isNotBlank()) { Text(stringResource(R.string.apply)) }
            OutlinedTextField(key, { key = it.trim() }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.device_key)) },
                singleLine = true, visualTransformation = PasswordVisualTransformation())
            Button(onClick = { run("key $key"); key = "" }, enabled = !busy && key.isNotBlank()) { Text(stringResource(R.string.apply)) }
        }
    }

    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(stringResource(R.string.limits_title), style = MaterialTheme.typography.titleMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    OutlinedButton(onClick = { menu = true }) { Text(stringResource(limits.first { it.first == limitName }.second)) }
                    DropdownMenu(menu, { menu = false }) {
                        limits.forEach { (name, label) ->
                            DropdownMenuItem(text = { Text(stringResource(label)) }, onClick = { limitName = name; menu = false })
                        }
                    }
                }
                OutlinedTextField(limitValue, { limitValue = it }, Modifier.weight(1f), label = { Text(stringResource(R.string.limit_value)) }, singleLine = true,
                    keyboardOptions = androidx.compose.foundation.text.KeyboardOptions(keyboardType = KeyboardType.Decimal))
            }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                Button(onClick = { run("limit $limitName ${limitValue.replace(',', '.')}") }, enabled = !busy && limitValue.isNotBlank()) { Text(stringResource(R.string.apply)) }
                OutlinedButton(onClick = { run("limit server") }, enabled = !busy) { Text(stringResource(R.string.limit_server)) }
                OutlinedButton(onClick = { run("calibrate") }, enabled = !busy) { Text(stringResource(R.string.btn_calibrate)) }
            }
        }
    }

    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(stringResource(R.string.power_title), style = MaterialTheme.typography.titleMedium)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                listOf("normal", "eco", "sleep").forEach { mode ->
                    OutlinedButton(onClick = { run("power $mode") }, enabled = !busy) { Text(mode) }
                }
                OutlinedButton(onClick = { run("clear-fault") }, enabled = !busy) { Text(stringResource(R.string.btn_clear_fault)) }
                OutlinedButton(onClick = { run("stop") }, enabled = !busy) { Text(stringResource(R.string.btn_stop_pump)) }
                OutlinedButton(onClick = { run("reboot") }, enabled = !busy) { Text(stringResource(R.string.btn_reboot)) }
            }
        }
    }
}
